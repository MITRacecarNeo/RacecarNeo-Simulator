using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;

/// <summary>
/// The car's recordings against a loopback API: start, stop, the list, and downloads that wait for
/// the car's build, resume, stop on Cancel, and name what went wrong.
/// </summary>
public class CarRecordingsTests
{
    private CarLinkLoopbackServer server;
    private CarApiClient api;
    private CarMapRun run;
    private CarRecordings recordings;
    private string folder;
    private Stopwatch clock;
    private double skipped;

    // The car, written by the test and read by the server's thread
    private string current;
    private string refusal;
    private int refusalStatus;
    private int builds;
    private double built;
    private string packageRefusal;
    private int packageStatus;
    private int packageRequests;
    private volatile string[] names;
    private byte[] package;

    [SetUp]
    public void SetUp()
    {
        this.current = null;
        this.refusal = null;
        this.builds = 0;
        this.built = 0;
        this.packageRefusal = null;
        this.packageRequests = 0;
        this.names = new[] { "20261228_lap", "20261227_old" };
        this.package = Enumerable.Range(0, 200000).Select(i => (byte)(i * 7 % 253)).ToArray();
        this.server = new CarLinkLoopbackServer();
        this.server.Http = this.Handle;
        this.api = new CarApiClient("127.0.0.1", this.server.Port);
        this.folder = Path.Combine(Path.GetTempPath(), "racecarsim-recordings-" + Guid.NewGuid().ToString("N"));
        this.run = new CarMapRun(this.api, this.folder, true);
        this.recordings = new CarRecordings(this.api, this.run, this.folder);
        this.clock = Stopwatch.StartNew();
        this.skipped = 0;
    }

    [TearDown]
    public void TearDown()
    {
        this.recordings.Cancel();
        this.run.Cancel();
        this.api.Dispose();
        this.server.Dispose();
        if (Directory.Exists(this.folder))
        {
            Directory.Delete(this.folder, true);
        }
    }

    private static CarLinkLoopbackServer.Response Refuse(int status, string reason)
    {
        return CarLinkLoopbackServer.Response.Json($"{{\"ok\": false, \"reason\": \"{reason}\", \"message\": \"refused\"}}", status, "Refused");
    }

    private CarLinkLoopbackServer.Response Handle(CarLinkLoopbackServer.Request request)
    {
        switch (request.Path)
        {
            case "/api/v1/state":
                string recording = this.current == null ? "null" : $"{{\"name\": \"{this.current}\", \"by\": \"page\", \"elapsed_s\": 65.2, \"size_bytes\": 2500000, \"topics\": null}}";
                return CarLinkLoopbackServer.Response.Json($"{{\"mode\": \"off\", \"job\": {{\"running\": false}}, \"recording\": {recording}}}");
            case "/api/v1/recording":
                if (this.refusal != null)
                {
                    return CarRecordingsTests.Refuse(this.refusalStatus, this.refusal);
                }
                bool isStart = CarLinkJson.Parse(request.Body)["action"].AsString() == "start";
                if (!isStart)
                {
                    this.names = new[] { this.current }.Concat(this.names).ToArray();
                }
                this.current = isStart ? "20261228_new" : null;
                return CarLinkLoopbackServer.Response.Json("{\"ok\": true, \"name\": \"20261228_new\"}");
            case "/api/v1/recordings":
                string rows = string.Join(", ", this.names.Select(name => $"{{\"name\": \"{name}\", \"package\": {{\"state\": \"building\", \"progress\": {this.built.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}}}"));
                return CarLinkLoopbackServer.Response.Json($"{{\"recordings\": [{rows}]}}");
        }
        if (request.Path.EndsWith("/package"))
        {
            Interlocked.Increment(ref this.packageRequests);
            if (this.packageRefusal != null)
            {
                return CarRecordingsTests.Refuse(this.packageStatus, this.packageRefusal);
            }
            return this.builds-- > 0 ? CarRecordingsTests.Refuse(409, "building") : new CarLinkLoopbackServer.Response { Body = this.package };
        }
        return null;
    }

    private void TickUntil(Func<bool> condition, string what, bool isSkippingWaits = false)
    {
        Stopwatch wait = Stopwatch.StartNew();
        while (!condition())
        {
            if (wait.Elapsed.TotalSeconds > 8)
            {
                Assert.Fail($"timed out waiting for {what}; message {this.recordings.Message}, downloading {this.recordings.DownloadName}");
            }
            if (isSkippingWaits)
            {
                this.skipped += 0.5;
            }
            double now = this.clock.Elapsed.TotalSeconds + this.skipped;
            this.run.Tick(now);
            this.recordings.Tick(now);
            Thread.Sleep(10);
        }
    }

    [Test]
    public void StartStop_ShowsTheStateAndListsTheResult()
    {
        Assert.IsFalse(this.recordings.CanStart, "before the car answers");
        this.TickUntil(() => this.recordings.CanStart && this.recordings.Entries.Count == 2, "the first state and list");
        Assert.AreEqual("Not recording", RecordingsPanel.StatusText(this.recordings));
        this.recordings.Start();
        Assert.AreEqual("Starting", RecordingsPanel.StatusText(this.recordings));
        Assert.IsFalse(this.recordings.CanStart);
        this.TickUntil(() => !this.recordings.IsStarting, "the start");
        Assert.IsFalse(this.recordings.CanStart, "no second start before the state shows the first");
        Assert.IsTrue(this.recordings.CanStop);
        Assert.AreEqual("Recording  1:05  2.5 MB", RecordingsPanel.StatusText(this.recordings));

        this.recordings.Stop();
        this.TickUntil(() => this.recordings.CanStart, "the stop");
        this.TickUntil(() => this.recordings.Entries.Count == 3, "the new list");
        Assert.AreEqual("20261228_new", this.recordings.Entries[0].Name);
    }

    [Test]
    public void RecordingEndedOnTheCar_RefreshesTheList()
    {
        this.current = "20261228_page";
        this.TickUntil(() => this.recordings.CanStop && this.recordings.Entries.Count == 2, "the recording on the car");
        this.names = new[] { "20261228_page", "20261228_lap", "20261227_old" };
        this.current = null;
        this.TickUntil(() => this.recordings.Entries.Count == 3, "the new list");
    }

    [TestCase(409, "recording", "The car is already recording")]
    [TestCase(507, "storage", "The car's storage is full")]
    [TestCase(409, "in_use", "Stop this recording on the car")]
    [TestCase(500, "failed", "The car could not start recording")]
    public void RefusedStart_NamesTheReason(int status, string reason, string expected)
    {
        this.TickUntil(() => this.recordings.CanStart, "the first state");
        this.refusalStatus = status;
        this.refusal = reason;
        this.recordings.Start();
        this.TickUntil(() => !this.recordings.IsStarting, "the refusal");
        Assert.AreEqual(expected, this.recordings.Message);
        Assert.IsTrue(this.recordings.CanStart);
    }

    [Test]
    public void Download_WaitsForTheBuildThenMatches()
    {
        this.TickUntil(() => this.recordings.Entries.Count == 2, "the list");
        this.builds = CarRecordings.MaxAttempts + 3;
        this.built = 0.25;
        this.recordings.Download("20261228_lap");
        this.recordings.Download("20261227_old");
        Assert.AreEqual("20261228_lap", this.recordings.DownloadName, "one at a time");
        this.TickUntil(() => this.recordings.IsPreparing && this.recordings.Progress > 0, "the build", true);
        Assert.AreEqual(0.25f, this.recordings.Progress);
        this.TickUntil(() => this.recordings.DownloadName == null, "the download", true);
        Assert.AreEqual(1, this.recordings.Version, "the same rows through the build and the download");
        Assert.IsNull(this.recordings.Message);
        Assert.IsTrue(this.recordings.IsDownloaded("20261228_lap"));
        Assert.IsFalse(this.recordings.IsDownloaded("20261227_old"));
        CollectionAssert.AreEqual(this.package, File.ReadAllBytes(this.recordings.PathOf("20261228_lap")));

        CarRecordings later = new CarRecordings(this.api, this.run, this.folder);
        this.recordings = later;
        this.TickUntil(() => later.Entries.Count == 2, "the list in a later session");
        Assert.IsTrue(later.IsDownloaded("20261228_lap"));
    }

    [Test]
    public void Download_StuckBuildGivesUp()
    {
        this.TickUntil(() => this.recordings.Entries.Count == 2, "the list");
        this.builds = int.MaxValue;
        double started = this.clock.Elapsed.TotalSeconds;
        this.recordings.Download("20261228_lap");
        this.TickUntil(() => this.recordings.DownloadName == null, "giving up", true);
        Assert.Greater(this.clock.Elapsed.TotalSeconds + this.skipped - started, CarRecordings.BuildTimeout);
        Assert.AreEqual("The car could not prepare the recording", this.recordings.Message);
    }

    [TestCase(404, "not_found", 1, "The car could not send the recording")]
    [TestCase(507, "storage", 1, "The car's storage is full")]
    [TestCase(503, "link_off", CarRecordings.MaxAttempts, "The car could not send the recording")]
    public void Download_FailureIsNamed(int status, string reason, int requests, string expected)
    {
        this.TickUntil(() => this.recordings.Entries.Count == 2, "the list");
        this.packageStatus = status;
        this.packageRefusal = reason;
        this.recordings.Download("20261228_lap");
        this.TickUntil(() => this.recordings.DownloadName == null, "giving up", true);
        Assert.AreEqual(expected, this.recordings.Message);
        Assert.AreEqual(requests, this.packageRequests);
        Assert.IsFalse(this.recordings.IsDownloaded("20261228_lap"));
    }

    [Test]
    public void Download_CancelFreesTheNext()
    {
        this.TickUntil(() => this.recordings.Entries.Count == 2, "the list");
        this.builds = 2;
        this.recordings.Download("20261228_lap");
        this.TickUntil(() => this.recordings.IsPreparing, "the build");
        this.recordings.CancelDownload();
        Assert.IsNull(this.recordings.DownloadName);
        Assert.IsNull(this.recordings.Message);
        this.recordings.Download("20261227_old");
        this.TickUntil(() => this.recordings.IsDownloaded("20261227_old"), "the next download", true);
        Assert.IsFalse(File.Exists(this.recordings.PathOf("20261228_lap")));
    }

    [Test]
    public void UnsafeNames_AreNotListed()
    {
        this.names = new[] { "../../secret", "20261228_lap" };
        this.TickUntil(() => this.recordings.Entries.Count > 0, "the list");
        CollectionAssert.AreEqual(new[] { "20261228_lap" }, this.recordings.Entries.Select(entry => entry.Name));
        this.recordings.Download("../../secret");
        Assert.IsNull(this.recordings.DownloadName);
    }

    [Test]
    public void Texts_FormatTimeSizeAndDetail()
    {
        Assert.AreEqual("0:05", RecordingsPanel.TimeText(5.9));
        Assert.AreEqual("1:01:05", RecordingsPanel.TimeText(3665));
        Assert.AreEqual("0.4 MB", RecordingsPanel.SizeText(4.2e5));
        Assert.AreEqual("41 MB", RecordingsPanel.SizeText(4.12e7));
        Assert.AreEqual("2.5 GB", RecordingsPanel.SizeText(2.5e9));
        Assert.AreEqual("Dec 28 02:52  1:53  41 MB", RecordingsPanel.DetailText(new RecordingEntry
        {
            Name = "a", Start = "2026-12-28T02:52:18-08:00", Duration = 113.2, SizeBytes = 4.12e7,
        }));
        const string start = "2026-12-28T02:52:18-08:00";
        Assert.AreEqual("slip_test", RecordingsPanel.NameText(new RecordingEntry { Name = "20261228_025218_slip_test", Start = start }));
        Assert.AreEqual("20261228_025218_slip_test", RecordingsPanel.NameText(new RecordingEntry { Name = "20261228_025218_slip_test" }));
        Assert.AreEqual("20261228_025218", RecordingsPanel.NameText(new RecordingEntry { Name = "20261228_025218", Start = start }));
        Assert.AreEqual(string.Empty, RecordingsPanel.DetailText(new RecordingEntry { Name = "a", Start = "unknown" }));
    }
}
