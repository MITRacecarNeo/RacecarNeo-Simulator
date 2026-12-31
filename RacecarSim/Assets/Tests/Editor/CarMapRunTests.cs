using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using NUnit.Framework;

/// <summary>
/// Mapping controls against a loopback map service: start, save, and stop from the sim; downloads
/// that match the car's files; a run started on the car shown but not controlled; the API dropping
/// mid-run; the session recorder's rows.
/// </summary>
public class CarMapRunTests
{
    /// <summary>
    /// A map service as the car's API answers it: one job at a time, each finishing after a delay.
    /// </summary>
    private sealed class FakeMapService
    {
        public string Mode = "off";
        public string Map;
        public bool JobRunning;
        public string JobAction;
        public string JobClient;
        public string JobResult;
        public string FailNextResult;
        public bool IsDown;
        public bool IsBusy;

        /// <summary>
        /// True for a car with job ids, failure messages, and refusal reasons (interface 1.1).
        /// </summary>
        public bool HasJobIds;
        public string FailNextMessage;

        /// <summary>
        /// The reason of the next refused command (409), or null.
        /// </summary>
        public string RefuseNext;
        public bool IsLinkOff;

        /// <summary>
        /// False for a car whose software has no map commands yet.
        /// </summary>
        public bool HasActions = true;
        public int FailFileRequests;

        /// <summary>
        /// Requests for the recording's package answered 409 while the car builds it.
        /// </summary>
        public int PackageBuildRequests;

        /// <summary>
        /// Share of the package built, listed with the recordings; null for a car that lists none.
        /// </summary>
        public double? BuiltShare;

        /// <summary>
        /// Commands whose replies stop partway.
        /// </summary>
        public int StallActions;

        /// <summary>
        /// True when a command with a stalled reply runs anyway.
        /// </summary>
        public bool RunsStalledActions;

        /// <summary>
        /// The map entry's recording, served once the run stops; null for a car that made none.
        /// </summary>
        public string Recording = "20261209_091027_room";
        public byte[] Package = CarMapRunTests.Bytes("PK", 150000);
        public readonly List<string> Actions = new List<string>();
        public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();

        private readonly Stopwatch clock = Stopwatch.StartNew();
        private double jobEndsAt;
        private string pendingAction;
        private string pendingName;
        private int jobCount;
        private string jobMessage;

        public CarLinkLoopbackServer.Response Handle(CarLinkLoopbackServer.Request request)
        {
            lock (this)
            {
                if (this.IsDown)
                {
                    return CarLinkLoopbackServer.Response.Json("{\"ok\": false, \"message\": \"down\"}", 503, "Service Unavailable");
                }
                if (this.IsLinkOff)
                {
                    return CarLinkLoopbackServer.Response.Json("{\"ok\": false, \"reason\": \"link_off\", \"message\": \"Sim Link is off\"}", 503, "Service Unavailable");
                }
                this.Finish();
                if (request.Path == "/api/v1/state")
                {
                    string map = this.Map == null ? "null" : $"\"{this.Map}\"";
                    string client = this.JobClient == null ? "null" : $"\"{this.JobClient}\"";
                    string result = this.JobResult == null ? "null" : $"\"{this.JobResult}\"";
                    string action = this.JobAction == null ? "null" : $"\"{this.JobAction}\"";
                    string pose = this.Mode == "off" ? "null" : "[0.0, 0.0, 0.0]";
                    return CarLinkLoopbackServer.Response.Json(
                        $"{{\"mode\": \"{this.Mode}\", \"map\": {map}, \"localized\": true, \"pose\": {pose}, "
                        + $"\"job\": {{\"running\": {(this.JobRunning ? "true" : "false")}, \"action\": {action}, \"client\": {client}, \"started\": 1.0, \"result\": {result}{this.JobIdFields()}}}, "
                        + "\"twin\": false, \"link_clients\": 1}");
                }
                if (this.HasActions && request.Path == "/api/v1/action" && request.Method == "POST")
                {
                    this.Actions.Add(request.Body);
                    bool isStalled = this.StallActions-- > 0;
                    if (isStalled && !this.RunsStalledActions)
                    {
                        return CarMapRunTests.Stalled();
                    }
                    if (this.JobRunning || this.IsBusy)
                    {
                        return CarLinkLoopbackServer.Response.Json("{\"ok\": false, \"message\": \"busy\"}", 409, "Conflict");
                    }
                    if (this.RefuseNext != null)
                    {
                        string reason = this.RefuseNext;
                        this.RefuseNext = null;
                        return CarLinkLoopbackServer.Response.Json($"{{\"ok\": false, \"reason\": \"{reason}\", \"message\": \"refused\"}}", 409, "Conflict");
                    }
                    this.jobCount++;
                    this.jobMessage = null;
                    CarLinkValue body = CarLinkJson.Parse(request.Body);
                    this.JobRunning = true;
                    this.JobAction = body["action"].AsString();
                    this.JobClient = body["client"].AsString();
                    this.JobResult = null;
                    this.pendingAction = this.JobAction;
                    this.pendingName = body["name"].IsNull ? null : body["name"].AsString();
                    this.jobEndsAt = this.clock.Elapsed.TotalSeconds + 0.3;
                    return isStalled ? CarMapRunTests.Stalled() : CarLinkLoopbackServer.Response.Json($"{{\"ok\": true, \"job\": \"job-{this.jobCount}\"}}");
                }
                if (request.Path == "/api/v1/maps/" + this.Map)
                {
                    return CarLinkLoopbackServer.Response.Json($"{{\"name\": \"{this.Map}\", \"saved\": true, \"session\": false, \"recording\": {(this.Recording == null ? "null" : $"\"{this.Recording}\"")}, \"meta\": {{}}}}");
                }
                if (this.Recording != null && request.Path == $"/api/v1/recordings/{this.Recording}/package")
                {
                    string reason = this.BuiltShare.HasValue ? "\"reason\": \"building\", " : string.Empty;
                    return this.Mode == "mapping" || this.PackageBuildRequests-- > 0
                        ? CarLinkLoopbackServer.Response.Json($"{{\"ok\": false, {reason}\"message\": \"still recording\"}}", 409, "Conflict")
                        : this.Serve(request, this.Package);
                }
                if (this.BuiltShare.HasValue && request.Path == "/api/v1/recordings")
                {
                    return CarLinkLoopbackServer.Response.Json(
                        $"{{\"recordings\": [{{\"name\": \"{this.Recording}\", \"package\": {{\"state\": \"building\", \"progress\": {this.BuiltShare.Value.ToString(CultureInfo.InvariantCulture)}}}}}]}}");
                }
                string prefix = $"/api/v1/maps/{this.Map}/files/";
                if (request.Path.StartsWith(prefix) && this.Files.TryGetValue(request.Path.Substring(prefix.Length), out byte[] file))
                {
                    return this.Serve(request, file);
                }
                return null;
            }
        }

        /// <summary>
        /// Starts a run as the car's own page would.
        /// </summary>
        public void StartFromPage(string name)
        {
            lock (this)
            {
                this.Mode = "mapping";
                this.Map = name;
                this.JobAction = "start";
                this.JobClient = "mapview";
                this.JobResult = "ok";
            }
        }

        /// <summary>
        /// Finishes the job in progress, then another client's command before the next request.
        /// </summary>
        public void RunOtherJob()
        {
            lock (this)
            {
                this.jobEndsAt = 0;
                this.Finish();
                this.jobCount++;
                this.JobRunning = false;
                this.JobClient = "other";
                this.JobResult = "failed";
                this.jobMessage = "someone else's";
            }
        }

        private string JobIdFields()
        {
            return this.HasJobIds ? $", \"id\": \"job-{this.jobCount}\", \"message\": {(this.jobMessage == null ? "null" : $"\"{this.jobMessage}\"")}" : string.Empty;
        }

        private CarLinkLoopbackServer.Response Serve(CarLinkLoopbackServer.Request request, byte[] file)
        {
            CarLinkLoopbackServer.Response response = new CarLinkLoopbackServer.Response { Body = file };
            using (SHA256 sha = SHA256.Create())
            {
                response.Headers["X-Content-SHA256"] = string.Concat(sha.ComputeHash(file).Select(b => b.ToString("x2")));
            }
            response.Headers["Accept-Ranges"] = "bytes";
            if (request.Headers.TryGetValue("Range", out string range))
            {
                int start = int.Parse(range.Substring("bytes=".Length).TrimEnd('-'));
                response.Status = 206;
                response.Reason = "Partial Content";
                response.Body = file.Skip(start).ToArray();
                response.Headers["Content-Range"] = $"bytes {start}-{file.Length - 1}/{file.Length}";
            }
            else if (this.FailFileRequests > 0)
            {
                this.FailFileRequests--;
                return CarLinkLoopbackServer.Response.Json("{\"ok\": false, \"message\": \"archive not ready\"}", 500, "Internal Server Error");
            }
            return response;
        }

        private void Finish()
        {
            if (!this.JobRunning || this.clock.Elapsed.TotalSeconds < this.jobEndsAt)
            {
                return;
            }
            this.JobRunning = false;
            if (this.FailNextResult != null)
            {
                this.JobResult = this.FailNextResult;
                this.jobMessage = this.FailNextMessage;
                this.FailNextResult = null;
                return;
            }
            this.JobResult = "ok";
            switch (this.pendingAction)
            {
                case "start":
                    this.Mode = "mapping";
                    this.Map = this.pendingName;
                    this.Files.Clear();
                    break;
                case "save":
                    this.Files[this.Map + ".pgm"] = CarMapRunTests.Bytes("P5\n4 4\n255\n", 40000);
                    this.Files[this.Map + ".yaml"] = Encoding.ASCII.GetBytes($"image: {this.Map}.pgm\nresolution: 0.05\n");
                    this.Files["meta.yaml"] = Encoding.ASCII.GetBytes($"name: {this.Map}\n");
                    break;
                case "stop":
                    this.Mode = "off";
                    break;
            }
        }
    }

    private CarLinkLoopbackServer server;
    private FakeMapService service;
    private CarApiClient api;
    private CarMapRun run;
    private string folder;
    private Stopwatch clock;
    private double skipped;

    [SetUp]
    public void SetUp()
    {
        this.server = new CarLinkLoopbackServer();
        this.service = new FakeMapService();
        this.server.Http = this.service.Handle;
        this.api = new CarApiClient("127.0.0.1", this.server.Port);
        this.folder = Path.Combine(Path.GetTempPath(), "racecarsim-maprun-" + Guid.NewGuid().ToString("N"));
        this.run = new CarMapRun(this.api, this.folder);
        this.clock = Stopwatch.StartNew();
        this.skipped = 0;
    }

    [TearDown]
    public void TearDown()
    {
        this.run.Cancel();
        this.api.Dispose();
        this.server.Dispose();
        if (Directory.Exists(this.folder))
        {
            Directory.Delete(this.folder, true);
        }
    }

    private double Now { get { return this.clock.Elapsed.TotalSeconds + this.skipped; } }

    /// <summary>
    /// Ticks the run until a condition holds, as frames would.
    /// </summary>
    private void TickUntil(Func<bool> condition, string what, double seconds = 5)
    {
        Stopwatch wait = Stopwatch.StartNew();
        while (!condition())
        {
            if (wait.Elapsed.TotalSeconds > seconds)
            {
                Assert.Fail($"timed out waiting for {what}; step {this.run.Step}, retrying {this.run.IsRetrying}, message {this.run.Message}, file failures left {this.service.FailFileRequests}");
            }
            this.run.Tick(this.Now);
            Thread.Sleep(10);
        }
    }

    private static CarLinkLoopbackServer.Response Stalled()
    {
        CarLinkLoopbackServer.Response response = CarLinkLoopbackServer.Response.Json("{\"ok\": true}");
        response.StallAfter = 4;
        return response;
    }

    private static byte[] Bytes(string start, int length)
    {
        byte[] data = new byte[length];
        Encoding.ASCII.GetBytes(start).CopyTo(data, 0);
        for (int i = start.Length; i < length; i++)
        {
            data[i] = (byte)(i * 31 % 251);
        }
        return data;
    }

    [Test]
    public void StartSaveStop_DownloadsMatchTheCarsFiles()
    {
        this.TickUntil(() => this.run.CanStart, "the first state");
        Assert.AreEqual("Not mapping", CarWorld.RunText(this.run));

        this.run.StartMapping("room_1");
        Assert.AreEqual(CarMapRunStep.Starting, this.run.Step);
        Assert.AreEqual("Starting", CarWorld.RunText(this.run));
        this.TickUntil(() => this.run.IsOwnRun && this.run.Step == CarMapRunStep.Idle, "the run");
        CarLinkValue start = CarLinkJson.Parse(this.service.Actions[0]);
        Assert.AreEqual("start", start["action"].AsString());
        Assert.AreEqual("room_1", start["name"].AsString());
        Assert.AreEqual("session", start["record"].AsString());
        Assert.AreEqual(CarApiClient.ClientName, start["client"].AsString());
        Assert.IsTrue(start["confirm"].AsBool());
        Assert.IsFalse(this.run.CanStart);
        Assert.IsTrue(this.run.CanSave);
        Assert.AreEqual("Mapping room_1", CarWorld.RunText(this.run));

        this.run.Save();
        this.TickUntil(() => this.run.DownloadedMap == "room_1" && this.run.Step == CarMapRunStep.Idle, "the download");
        string mapFolder = this.run.MapFolder("room_1");
        foreach (string file in new[] { "room_1.pgm", "room_1.yaml", "meta.yaml" })
        {
            CollectionAssert.AreEqual(this.service.Files[file], File.ReadAllBytes(Path.Combine(mapFolder, file)), file);
        }
        Assert.AreEqual(1, this.run.DownloadProgress, 1e-6);
        Assert.AreEqual("Mapping room_1, saved", CarWorld.RunText(this.run));

        this.run.Stop();
        Assert.IsNull(this.run.DownloadedRecording, "the recording is not finished before the stop");
        this.TickUntil(() => !this.run.IsMapping && this.run.Step == CarMapRunStep.Idle, "the stop");
        Assert.IsNull(this.run.OwnedMap);
        Assert.AreEqual(Path.Combine(mapFolder, "20261209_091027_room.zip"), this.run.DownloadedRecording);
        CollectionAssert.AreEqual(this.service.Package, File.ReadAllBytes(this.run.DownloadedRecording));
        Assert.AreEqual("Saved room_1", CarWorld.RunText(this.run));
        CollectionAssert.AreEqual(new[] { "start", "save", "stop" }, this.service.Actions.Select(a => CarLinkJson.Parse(a)["action"].AsString()));
    }

    [Test]
    public void Recording_MissingOrFailing_KeepsTheMap()
    {
        this.service.Recording = null;
        this.TickUntil(() => this.run.CanStart, "the first state");
        this.run.StartMapping("room_a");
        this.TickUntil(() => this.run.CanSave, "the run");
        this.run.Save();
        this.TickUntil(() => this.run.DownloadedMap == "room_a", "the download");
        this.run.Stop();
        this.TickUntil(() => !this.run.IsMapping && this.run.Step == CarMapRunStep.Idle, "the stop");
        Assert.IsNull(this.run.DownloadedRecording);
        Assert.IsNull(this.run.Message);

        this.service.Recording = "gone";
        this.run.StartMapping("room_b");
        this.TickUntil(() => this.run.CanSave, "the second run");
        this.run.Save();
        this.TickUntil(() => this.run.DownloadedMap == "room_b", "the second download");
        lock (this.service)
        {
            this.service.FailFileRequests = CarMapRun.MaxAttempts;
        }
        this.run.Stop();
        this.TickUntil(() =>
        {
            if (this.run.IsRetrying)
            {
                this.skipped += CarMapRun.RetryInterval;
            }
            return this.run.Message != null;
        }, "giving up");
        Assert.AreEqual("Map saved. The car could not send its recording.", CarWorld.RunText(this.run));
        Assert.AreEqual("room_b", this.run.DownloadedMap);
        Assert.IsNull(this.run.DownloadedRecording);
        Assert.IsTrue(this.run.CanStart);
    }

    [Test]
    public void Recording_WaitsWhileTheCarBuildsIt()
    {
        this.StartSaveStop("room_c", CarMapRun.MaxAttempts + 5);
        this.TickUntil(() => this.run.IsRetrying, "the first refusal");
        Assert.IsTrue(this.run.IsRecordingPending);
        Assert.AreEqual("Waiting for the car's recording", CarWorld.RunText(this.run));
        this.TickSkippingRetries(() => this.run.Step == CarMapRunStep.Idle, "the recording");
        CollectionAssert.AreEqual(this.service.Package, File.ReadAllBytes(this.run.DownloadedRecording));
        Assert.IsNull(this.run.Message);
        Assert.IsFalse(this.run.IsRecordingPending);
    }

    [Test]
    public void Recording_NeverBuilt_GivesUp()
    {
        this.StartSaveStop("room_d", int.MaxValue);
        double stopped = this.Now;
        this.TickSkippingRetries(() => this.run.Message != null, "giving up");
        Assert.Greater(this.Now - stopped, CarMapRun.RecordingTimeout);
        Assert.AreEqual("Map saved. The car could not send its recording.", CarWorld.RunText(this.run));
        Assert.AreEqual("room_d", this.run.DownloadedMap);
        Assert.IsTrue(this.run.CanStart);
    }

    [Test]
    public void Recording_ShowsBuildProgress_AndWaitsWhileItGrows()
    {
        this.service.BuiltShare = 0.2;
        this.StartSaveStop("room_h", int.MaxValue);
        double stopped = this.Now;
        this.TickUntil(() => this.run.PackageProgress > 0, "the progress");
        Assert.AreEqual("Preparing on the car 20%", CarWorld.RunText(this.run));
        foreach (double share in new[] { 0.5, 0.8 })
        {
            this.service.BuiltShare = share;
            this.skipped += CarMapRun.RecordingTimeout * 0.75;
            this.TickUntil(() => Math.Abs((this.run.PackageProgress ?? 0) - share) < 0.001, "more progress");
        }
        Assert.Greater(this.Now - stopped, CarMapRun.RecordingTimeout);
        Assert.IsNull(this.run.Message, "still waiting");
        this.service.PackageBuildRequests = 0;
        this.TickSkippingRetries(() => this.run.Step == CarMapRunStep.Idle, "the recording");
        CollectionAssert.AreEqual(this.service.Package, File.ReadAllBytes(this.run.DownloadedRecording));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void UnansweredStop_SaysSoAndRecovers(bool hasReachedTheCar)
    {
        this.TickUntil(() => this.run.CanStart, "the first state");
        this.run.StartMapping("room_i");
        this.TickUntil(() => this.run.CanSave, "the run");
        this.run.Save();
        this.TickUntil(() => this.run.DownloadedMap == "room_i" && this.run.CanStop, "the download");
        this.service.RunsStalledActions = hasReachedTheCar;
        this.service.StallActions = 1;
        this.run.Stop();
        if (!hasReachedTheCar)
        {
            this.TickUntil(() => this.run.Message != null, "the missing answer", CarApiClient.RequestTimeout + 3);
            Assert.AreEqual(CarMapRun.StopUnanswered, CarWorld.RunText(this.run));
            this.TickUntil(() => this.run.CanStop, "the button");
            Assert.AreEqual(CarMapRun.StopUnanswered, CarWorld.RunText(this.run), "shown until the next command");
            this.run.Stop();
        }
        this.TickUntil(() => this.run.DownloadedRecording != null && this.run.Step == CarMapRunStep.Idle, "the recording", CarApiClient.RequestTimeout + 5);
        Assert.IsNull(this.run.Message);
        Assert.IsNull(this.run.OwnedMap);
        Assert.AreEqual("Saved room_i", CarWorld.RunText(this.run));
    }

    [Test]
    public void LostContact_HoldsUntilTheCarIsConfirmed()
    {
        this.TickUntil(() => this.run.CanStart, "the first state");
        this.server.Dispose();
        this.TickUntil(() => this.run.HasLostContact, "the lost contact", CarApiClient.RequestTimeout + 3);

        this.run.Cancel();
        this.server = new CarLinkLoopbackServer { Http = this.service.Handle };
        this.api.Dispose();
        this.api = new CarApiClient("127.0.0.1", this.server.Port);
        this.run = new CarMapRun(this.api, this.folder);
        this.TickUntil(() => this.run.CanStart, "a free car");
        this.run.IsHeld = true;
        Assert.IsFalse(this.run.CanStart);
        this.run.ConfirmCar();
        Assert.IsTrue(this.run.CanStart);
        Assert.IsFalse(this.run.HasLostContact);
    }

    [Test]
    public void DownloadedMap_ForgottenOnTheNextMap()
    {
        this.StartSaveStop("room_e", 0);
        this.TickUntil(() => this.run.DownloadedRecording != null, "the recording");
        this.run.StartMapping("room_f");
        this.TickUntil(() => this.run.CanSave, "the second run");
        Assert.IsNull(this.run.DownloadedMap, "a run started here");
        Assert.IsNull(this.run.DownloadedRecording);
        this.run.Stop();
        this.TickUntil(() => !this.run.IsMapping && this.run.Step == CarMapRunStep.Idle, "the stop");
        Assert.IsNull(this.run.DownloadedMap, "the unsaved run is the newest");
        Assert.AreEqual("Not mapping", CarWorld.RunText(this.run));

        this.StartSaveStop("room_g", 0);
        this.TickUntil(() => this.run.DownloadedRecording != null, "the next recording");
        this.service.StartFromPage("lab");
        this.TickUntil(() => this.run.IsMapping, "the run on the car");
        Assert.IsNull(this.run.DownloadedMap, "a run started on the car");
    }

    /// <summary>
    /// Maps, saves, and stops one run; its recording is refused as unfinished a number of times.
    /// </summary>
    private void StartSaveStop(string map, int buildRequests)
    {
        this.TickUntil(() => this.run.CanStart, "a free car");
        this.run.StartMapping(map);
        this.TickUntil(() => this.run.CanSave, "the run");
        this.run.Save();
        this.TickUntil(() => this.run.DownloadedMap == map, "the download");
        lock (this.service)
        {
            this.service.PackageBuildRequests = buildRequests;
        }
        this.run.Stop();
    }

    private void TickSkippingRetries(Func<bool> condition, string what)
    {
        this.TickUntil(() =>
        {
            if (this.run.IsRetrying)
            {
                this.skipped += CarMapRun.RetryInterval;
            }
            return condition();
        }, what, 15);
    }

    [Test]
    public void RunStartedOnTheCar_IsShownNotControlled()
    {
        this.service.StartFromPage("lab");
        this.TickUntil(() => this.run.State != null, "the first state");
        Assert.IsTrue(this.run.IsMapping);
        Assert.IsFalse(this.run.IsOwnRun);
        Assert.IsFalse(this.run.CanStart);
        Assert.IsFalse(this.run.CanSave);
        Assert.IsFalse(this.run.CanStop);
        Assert.AreEqual("Mapping lab, started on the car", CarWorld.RunText(this.run));

        this.run.Save();
        this.run.Stop();
        this.run.StartMapping("mine");
        this.run.Tick(this.Now);
        CollectionAssert.IsEmpty(this.service.Actions, "nothing sent");
    }

    [Test]
    public void RunStartedOnTheCar_SavedThenStopped()
    {
        this.UseRunControl();
        this.service.StartFromPage("lab");
        this.TickUntil(() => this.run.CanSave, "the run on the car");
        Assert.IsFalse(this.run.IsOwnRun);
        Assert.IsFalse(this.run.CanStop, "a stop would discard the map");
        this.run.Stop();
        Assert.AreEqual(CarMapRunStep.Idle, this.run.Step);

        this.run.Save();
        this.TickUntil(() => this.run.DownloadedMap == "lab" && this.run.Step == CarMapRunStep.Idle, "the download");
        Assert.AreEqual("Mapping lab, started on the car, saved", CarWorld.RunText(this.run));
        Assert.IsTrue(this.run.CanStop);
        this.run.Stop();
        this.TickUntil(() => this.run.DownloadedRecording != null, "the recording");
        Assert.AreEqual("Saved lab", CarWorld.RunText(this.run));
        CollectionAssert.AreEqual(new[] { "save", "stop" }, this.service.Actions.Select(a => CarLinkJson.Parse(a)["action"].AsString()));
    }

    [Test]
    public void FailedStart_SaysWhyInTheCarsWords()
    {
        this.UseRunControl();
        this.TickUntil(() => this.run.CanStart, "the first state");
        this.service.FailNextMessage = "The lidar sends no data";
        this.service.FailNextResult = "failed";
        this.run.StartMapping("room_1");
        this.TickUntil(() => this.run.Step == CarMapRunStep.Idle, "the failure");
        Assert.AreEqual("The car could not start mapping. The lidar sends no data", CarWorld.RunText(this.run));
        Assert.IsNull(this.run.OwnedMap);
    }

    [Test]
    public void AnotherClientsJob_DoesNotFailOurs()
    {
        this.UseRunControl();
        this.TickUntil(() => this.run.CanStart, "the first state");
        this.run.StartMapping("room_1");
        this.TickUntil(() => this.run.CanSave, "the run");
        this.run.Save();
        this.TickUntil(() => this.service.JobRunning, "the save on the car");
        this.service.RunOtherJob();
        this.TickUntil(() => this.run.DownloadedMap == "room_1", "the download");
        Assert.IsNull(this.run.Message);
    }

    [TestCase("exists", "Map name already used on the car")]
    [TestCase("driving", "The car is driving. Stop it to start mapping.")]
    [TestCase("in_use", "The car is already mapping or localizing")]
    [TestCase("busy", "The car is running another map command")]
    [TestCase("new_reason", "The car is running another map command")]
    public void RefusedStart_NamesTheReason(string reason, string expected)
    {
        this.UseRunControl();
        this.TickUntil(() => this.run.CanStart, "the first state");
        this.service.RefuseNext = reason;
        this.run.StartMapping("room_1");
        this.TickUntil(() => this.run.Step == CarMapRunStep.Idle, "the refusal");
        Assert.AreEqual(expected, CarWorld.RunText(this.run));
        Assert.IsNull(this.run.OwnedMap);
    }

    [Test]
    public void SimLinkOff_IsNamedUntilItIsOn()
    {
        this.service.IsLinkOff = true;
        this.TickUntil(() => this.run.IsLinkOff, "the refusal");
        Assert.AreEqual("Sim Link is off on the car", CarWorld.RunText(this.run));
        Assert.IsFalse(this.run.CanStart);
        this.service.IsLinkOff = false;
        this.TickUntil(() => this.run.CanStart, "the return");
        Assert.AreEqual("Not mapping", CarWorld.RunText(this.run));
    }

    /// <summary>
    /// A car with link interface 1.1, where the sim may save and stop a run started on the car.
    /// </summary>
    private void UseRunControl()
    {
        this.service.HasJobIds = true;
        this.run.Cancel();
        this.run = new CarMapRun(this.api, this.folder, true);
    }

    [Test]
    public void BusyAndBadName_ReportedWithoutARun()
    {
        this.TickUntil(() => this.run.CanStart, "the first state");
        this.run.StartMapping("my room");
        Assert.AreEqual(CarMapRun.NameHint, this.run.Message);
        CollectionAssert.IsEmpty(this.service.Actions);

        lock (this.service)
        {
            this.service.IsBusy = true;
        }
        // The panel last saw an idle service; the car answers 409
        this.run.StartMapping("room_2");
        this.TickUntil(() => this.run.Step == CarMapRunStep.Idle, "the refusal");
        Assert.AreEqual("The car is running another map command", this.run.Message);
        Assert.IsNull(this.run.OwnedMap);
    }

    [Test]
    public void StartWithoutMapCommands_SaysTheCarCannot()
    {
        this.service.HasActions = false;
        this.TickUntil(() => this.run.CanStart, "the first state");
        this.run.StartMapping("room_4");
        this.TickUntil(() => this.run.Step == CarMapRunStep.Idle, "the refusal");
        Assert.AreEqual("This car cannot start mapping from the simulator yet", CarWorld.RunText(this.run));
        Assert.IsNull(this.run.OwnedMap);
        Assert.IsTrue(this.run.CanStart);
    }

    [Test]
    public void FailedSave_ReportedAndRunKept()
    {
        this.TickUntil(() => this.run.CanStart, "the first state");
        this.run.StartMapping("room_3");
        this.TickUntil(() => this.run.CanSave, "the run");
        this.service.FailNextResult = "failed: disk full";
        this.run.Save();
        this.TickUntil(() => this.run.Step == CarMapRunStep.Idle && this.run.Message != null, "the failure");
        Assert.AreEqual("The car could not save the map.", CarWorld.RunText(this.run));
        Assert.IsTrue(this.run.IsOwnRun);
        Assert.IsNull(this.run.DownloadedMap);
    }

    [Test]
    public void ApiDropsMidRun_RunContinuesAndControlsReturn()
    {
        this.TickUntil(() => this.run.CanStart, "the first state");
        this.run.StartMapping("room_4");
        this.TickUntil(() => this.run.CanSave, "the run");

        lock (this.service)
        {
            this.service.IsDown = true;
        }
        this.TickUntil(() => !this.run.IsReachable, "the drop");
        Assert.IsTrue(this.run.IsOwnRun, "run kept");
        Assert.IsFalse(this.run.CanSave);
        Assert.AreEqual("No map service found on car link", CarWorld.RunText(this.run));

        lock (this.service)
        {
            this.service.IsDown = false;
        }
        this.TickUntil(() => this.run.IsReachable, "the return");
        Assert.IsTrue(this.run.CanSave);
        this.run.Save();
        this.TickUntil(() => this.run.DownloadedMap == "room_4", "the download");
    }

    [Test]
    public void FailedDownload_RetriesThenGivesUp()
    {
        this.TickUntil(() => this.run.CanStart, "the first state");
        this.run.StartMapping("room_5");
        this.TickUntil(() => this.run.CanSave, "the run");

        lock (this.service)
        {
            this.service.FailFileRequests = 1;
        }
        this.run.Save();
        this.TickUntil(() => this.run.IsRetrying, "the failed request");
        Assert.AreEqual("Download interrupted; retrying", CarWorld.RunText(this.run));
        this.skipped += CarMapRun.RetryInterval;
        this.TickUntil(() => this.run.DownloadedMap == "room_5", "the retried download");
        Assert.IsNull(this.run.Message);

        lock (this.service)
        {
            this.service.FailFileRequests = CarMapRun.MaxAttempts;
        }
        this.run.Save();
        // An attempt can fail in the frame it starts, so skip each wait as soon as one is seen
        this.TickUntil(() =>
        {
            if (this.run.IsRetrying)
            {
                this.skipped += CarMapRun.RetryInterval;
            }
            return this.run.Message != null;
        }, "giving up");
        Assert.AreEqual("The car could not send the map files (500). Save again to retry.", this.run.Message);
        Assert.AreEqual(CarMapRunStep.Idle, this.run.Step);
    }

    [Test]
    public void Names_DefaultsFoldersAndResults()
    {
        Assert.AreEqual("map_20261023_1430", CarMapRun.DefaultName(new DateTime(2026, 10, 23, 14, 30, 59)));
        Assert.IsTrue(CarApiClient.IsValidName(CarMapRun.DefaultName(DateTime.Now)));
        Assert.IsFalse(CarApiClient.IsValidName("-room"));
        Assert.IsFalse(CarApiClient.IsValidName("room\n"));
        Assert.IsTrue(CarApiClient.IsValidRecordingName("20261209_091027_run.v2"));
        Assert.IsFalse(CarApiClient.IsValidRecordingName(".."));
        Assert.IsFalse(CarApiClient.IsValidRecordingName("a/b"));
        Assert.IsFalse(CarApiClient.IsValidRecordingName("run\n"));
        Assert.AreEqual("racecar-neo.local", CarMapRun.CarFolderName("racecar-neo.local"));
        Assert.AreEqual("10.42.0.1", CarMapRun.CarFolderName("10.42.0.1"));
        Assert.AreEqual("a_b_c", CarMapRun.CarFolderName("a/b\\c"));
        Assert.AreEqual("car", CarMapRun.CarFolderName(".."));
        Assert.AreEqual("car", CarMapRun.CarFolderName(null));
        Assert.IsFalse(CarMapRun.IsFailedResult(null));
        Assert.IsFalse(CarMapRun.IsFailedResult("ok"));
        Assert.IsFalse(CarMapRun.IsFailedResult("saved to room"));
        Assert.IsTrue(CarMapRun.IsFailedResult("failed: not mapping"));
        Assert.IsTrue(CarMapRun.IsFailedResult("error: timeout"));
        Assert.AreEqual("-", CarWorld.RunText(null));
    }

    [Test]
    public void Recorder_WritesRowsAtItsInterval()
    {
        using (SessionRecorder recorder = new SessionRecorder())
        {
            recorder.Begin(this.folder);
            TrajectorySample sample = new TrajectorySample
            {
                CarTime = 1234.5,
                Pose = new CarPose(1.25, -0.5, 0.75),
                PoseSource = CarPoseSource.Map,
                Speed = 0.42,
                CommandSpeed = 0.2,
                CommandSteer = -0.1,
                DriveSource = MuxSource.Gamepad,
                Localized = true,
            };
            recorder.Record(10.0, sample);
            recorder.Record(10.05, sample);
            sample.CarTime = double.NaN;
            sample.Speed = double.NaN;
            sample.Localized = null;
            recorder.Record(10.1, sample);
            Assert.AreEqual(2, recorder.RowCount);
            recorder.End();

            string[] lines = File.ReadAllLines(recorder.Path);
            Assert.AreEqual(SessionRecorder.Header, lines[0]);
            Assert.AreEqual("1234.500,1.2500,-0.5000,0.7500,map,0.420,0.200,-0.1000,gamepad,1", lines[1]);
            Assert.AreEqual(",1.2500,-0.5000,0.7500,map,,0.200,-0.1000,gamepad,", lines[2]);
        }
    }
}
