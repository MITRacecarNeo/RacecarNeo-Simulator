using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// What a map run is waiting for.
/// </summary>
public enum CarMapRunStep
{
    Idle,
    Starting,
    Saving,
    Stopping,

    /// <summary>
    /// Fetching the saved map's files from the car.
    /// </summary>
    Downloading
}

/// <summary>
/// Mapping controls for a connected car through its HTTP API: polls the map service state, sends
/// start, save, and stop, waits for each job to finish, and downloads a saved map's files into a
/// folder per map.
/// </summary>
/// <remarks>
/// The car owns the run: a run started on the car (its page or command line) is shown and never
/// stopped or saved from here, and a dropped link leaves the run going. Save and Stop act only on
/// the run this object started. Call Tick every frame; nothing blocks.
/// </remarks>
public sealed class CarMapRun
{
    #region Constants
    /// <summary>
    /// Time between state requests (in seconds).
    /// </summary>
    public const double PollInterval = 1;

    /// <summary>
    /// Longest wait for the car to finish a map command (in seconds).
    /// </summary>
    public const double JobTimeout = 120;

    /// <summary>
    /// Wait before a failed download resumes (in seconds).
    /// </summary>
    public const double RetryInterval = 5;

    /// <summary>
    /// Wait before asking again for a recording the car is still finishing (in seconds).
    /// </summary>
    public const double PendingInterval = 2;

    /// <summary>
    /// Download attempts before giving up; each resumes the partial files of the last.
    /// </summary>
    public const int MaxAttempts = 3;

    /// <summary>
    /// Longest wait for a run's recording without progress on the car (in seconds).
    /// </summary>
    public const double RecordingTimeout = 120;

    /// <summary>
    /// Shown when a map name has characters the car refuses.
    /// </summary>
    public const string NameHint = "Use letters, digits, - and _ in the name.";

    /// <summary>
    /// Shown while the car refuses requests because its Sim Link is off.
    /// </summary>
    public const string LinkOff = "Sim Link is off on the car";

    /// <summary>
    /// Shown when the car's software has no map commands (its API answers a start with 404).
    /// </summary>
    public const string StartUnavailable = "This car cannot start mapping from the simulator yet";

    /// <summary>
    /// Shown when a stop got no answer: it may not have reached the car.
    /// </summary>
    public const string StopUnanswered = "No answer from the car. It may still be mapping. Select Stop again.";

    private const string noAnswer = "The car's map service did not answer";
    #endregion

    #region Public Interface
    /// <summary>
    /// The newest map service state, or null before the first answer.
    /// </summary>
    public ApiState State { get; private set; }

    /// <summary>
    /// False while state requests fail; State then holds the last answer.
    /// </summary>
    public bool IsReachable { get; private set; }

    /// <summary>
    /// True while the car answers that its Sim Link is off.
    /// </summary>
    public bool IsLinkOff { get; private set; }

    /// <summary>
    /// The map this object started, or null.
    /// </summary>
    public string OwnedMap { get; private set; }

    public CarMapRunStep Step { get; private set; }

    /// <summary>
    /// The outcome of the last command when it needs saying (a failure), else null.
    /// </summary>
    public string Message { get; private set; }

    /// <summary>
    /// Share of the current download done (0 to 1).
    /// </summary>
    public float DownloadProgress { get { return this.progress; } }

    /// <summary>
    /// True while a failed download waits to resume.
    /// </summary>
    public bool IsRetrying { get { return !double.IsNaN(this.retryAt); } }

    /// <summary>
    /// True while the car is still building the recording's package.
    /// </summary>
    public bool IsRecordingPending { get; private set; }

    /// <summary>
    /// Share of the recording's package the car has built (0 to 1), or null before it builds.
    /// </summary>
    public float? PackageProgress { get; private set; }

    /// <summary>
    /// True after a state request without any answer, until ConfirmCar: another car may be at the
    /// address by the time one answers.
    /// </summary>
    public bool HasLostContact { get; private set; }

    /// <summary>
    /// True while the session checks which car answers; no command is possible.
    /// </summary>
    public bool IsHeld { get; set; }

    /// <summary>
    /// The map whose files were downloaded last, or null; null again once the car is on another map.
    /// </summary>
    public string DownloadedMap { get; private set; }

    /// <summary>
    /// The data package of the recording made during DownloadedMap's run, or null when the car made
    /// none or it is not downloaded yet.
    /// </summary>
    public string DownloadedRecording { get; private set; }

    /// <summary>
    /// Folder holding one map's downloads: the car's folder plus the map name.
    /// </summary>
    public string MapFolder(string map)
    {
        return Path.Combine(this.carFolder, map);
    }

    public bool IsMapping { get { return this.State != null && this.State.Mode == "mapping"; } }

    /// <summary>
    /// True while the car maps the run this object started.
    /// </summary>
    public bool IsOwnRun { get { return this.IsMapping && this.OwnedMap != null && this.State.Map == this.OwnedMap; } }

    public bool CanStart
    {
        get
        {
            return this.IsReachable && !this.IsHeld && this.State != null && !this.State.IsWaiting && !this.IsMapping
                && !this.State.JobRunning && this.Step == CarMapRunStep.Idle;
        }
    }

    public bool CanSave
    {
        get
        {
            return this.IsReachable && !this.IsHeld && this.IsMapping && (this.IsOwnRun || (this.canControlAnyRun && CarApiClient.IsValidName(this.State.Map)))
                && !this.State.JobRunning && this.Step == CarMapRunStep.Idle;
        }
    }

    /// <summary>
    /// A stop discards what was not saved, so a run started on the car stops from here only once
    /// its map was saved from here.
    /// </summary>
    public bool CanStop { get { return this.CanSave && (this.IsOwnRun || this.DownloadedMap == this.State.Map); } }

    /// <param name="api">The car's API; the caller disposes it after Cancel.</param>
    /// <param name="carFolder">Folder for this car's downloads, one subfolder per map.</param>
    /// <param name="canControlAnyRun">True for a car that lets the sim save and stop a run started on the car.</param>
    public CarMapRun(CarApiClient api, string carFolder, bool canControlAnyRun = false)
    {
        this.api = api;
        this.carFolder = carFolder;
        this.canControlAnyRun = canControlAnyRun;
    }

    /// <summary>
    /// Starts a mapping run on a new map; the car records the drive until the run stops.
    /// </summary>
    public void StartMapping(string name)
    {
        name = name?.Trim();
        if (!CarApiClient.IsValidName(name))
        {
            this.Message = CarMapRun.NameHint;
            return;
        }
        if (!this.CanStart)
        {
            return;
        }
        this.OwnedMap = name;
        this.Send(CarMapRunStep.Starting, new CarAction { Action = "start", Name = name, Record = "session" });
    }

    /// <summary>
    /// Saves the run's map on the car, then downloads its files.
    /// </summary>
    public void Save()
    {
        if (this.CanSave)
        {
            this.Send(CarMapRunStep.Saving, new CarAction { Action = "save", Name = this.State.Map });
        }
    }

    /// <summary>
    /// Ends the run on the car. The recording ends with it and is downloaded when the map was saved.
    /// </summary>
    public void Stop()
    {
        if (this.CanStop)
        {
            this.Send(CarMapRunStep.Stopping, new CarAction { Action = "stop", Name = this.State.Map });
        }
    }

    /// <summary>
    /// Tells that the car that answers now is the one this run belongs to.
    /// </summary>
    public void ConfirmCar()
    {
        this.HasLostContact = false;
        this.IsHeld = false;
    }

    /// <summary>
    /// Advances requests and downloads.
    /// </summary>
    /// <param name="now">Link time (RosBridgeClient.Now).</param>
    public void Tick(double now)
    {
        this.TickAction(now);
        this.TickPoll(now);
        this.TickDownload(now);
    }

    /// <summary>
    /// Abandons requests in flight; a partial download stays for the next attempt.
    /// </summary>
    public void Cancel()
    {
        this.cancellation.Cancel();
    }

    /// <summary>
    /// A default map name from a local time, for example map_20261023_1430.
    /// </summary>
    public static string DefaultName(DateTime time)
    {
        return "map_" + time.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A folder name for a car: its hostname with anything but letters, digits, '.', '-' and '_'
    /// replaced by '_'.
    /// </summary>
    public static string CarFolderName(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return "car";
        }
        StringBuilder builder = new StringBuilder(host.Length);
        foreach (char c in host.Trim())
        {
            bool keep = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_';
            builder.Append(keep ? c : '_');
        }
        string name = builder.ToString().Trim('.');
        return name.Length == 0 ? "car" : name;
    }

    /// <summary>
    /// True when the car reports a finished job as failed.
    /// </summary>
    public static bool IsFailedResult(string result)
    {
        return result != null
            && (result.StartsWith("fail", StringComparison.OrdinalIgnoreCase) || result.StartsWith("error", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A short reason for a failed command or download, for the panel.
    /// </summary>
    public static string Describe(Exception exception)
    {
        if (!(exception is CarApiException failure))
        {
            return CarMapRun.noAnswer;
        }
        switch (failure.Reason)
        {
            case "exists":
                return "Map name already used on the car";
            case "in_use":
                return "The car is already mapping or localizing";
            case "driving":
                return "The car is driving. Stop it to start mapping.";
            case "not_mapping":
                return "The car is not mapping";
            case "storage":
                return "The car's storage is full";
            case "link_off":
                return CarMapRun.LinkOff;
        }
        switch (failure.Failure)
        {
            case CarApiFailure.Busy:
                return "The car is running another map command";
            case CarApiFailure.Http:
                return $"The car refused the command ({failure.StatusCode})";
            case CarApiFailure.Checksum:
                return "A downloaded file did not match the car's copy";
            case CarApiFailure.Format:
                return "Simulator could not read car's reply";
            case CarApiFailure.BadName:
                return CarMapRun.NameHint;
            default:
                return CarMapRun.noAnswer;
        }
    }
    #endregion

    private readonly CarApiClient api;
    private readonly string carFolder;
    private readonly bool canControlAnyRun;
    private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
    private Task<string> actionTask;
    private string commandMap;
    private string jobId;
    private bool isAwaitingJob;
    private double jobAcceptedAt;
    private double unansweredStopAt = double.NaN;
    private Task<ApiState> pollTask;
    private double pollSentAt;
    private double nextPoll;
    private Task<string> downloadTask;
    private string downloadMap;
    private bool isRecordingDownload;
    private int downloadAttempts;
    private double recordingDeadline;
    private double retryAt = double.NaN;
    private float progress;
    private float? builtProgress;

    private void Send(CarMapRunStep step, CarAction action)
    {
        this.Step = step;
        this.Message = null;
        this.commandMap = action.Name;
        this.unansweredStopAt = double.NaN;
        this.actionTask = this.api.SendActionAsync(action, this.cancellation.Token);
    }

    private void TickAction(double now)
    {
        if (this.actionTask != null && this.actionTask.IsCompleted)
        {
            if (this.actionTask.Status == TaskStatus.RanToCompletion)
            {
                Debug.Log($"Car link: {this.Step} accepted by the car (job {this.actionTask.Result})");
                this.jobId = this.actionTask.Result;
                this.isAwaitingJob = true;
                this.jobAcceptedAt = now;
                this.nextPoll = now;
            }
            else
            {
                Exception error = this.actionTask.Exception?.InnerException;
                Debug.LogWarning($"Car link: map command failed: {error?.Message}");
                this.Message = CarMapRun.Describe(error);
                if (this.Step == CarMapRunStep.Starting)
                {
                    if (error is CarApiException failure && failure.StatusCode == (int)HttpStatusCode.NotFound)
                    {
                        this.Message = CarMapRun.StartUnavailable;
                    }
                    this.OwnedMap = null;
                }
                else if (this.Step == CarMapRunStep.Stopping && this.Message == CarMapRun.noAnswer)
                {
                    this.Message = CarMapRun.StopUnanswered;
                    this.unansweredStopAt = now;
                }
                this.Step = CarMapRunStep.Idle;
            }
            this.actionTask = null;
        }
        if (this.isAwaitingJob && now - this.jobAcceptedAt > CarMapRun.JobTimeout)
        {
            this.isAwaitingJob = false;
            this.Message = "The car did not finish the command.";
            this.Step = CarMapRunStep.Idle;
        }
    }

    private void TickPoll(double now)
    {
        if (this.pollTask != null)
        {
            if (!this.pollTask.IsCompleted)
            {
                return;
            }
            if (this.pollTask.Status == TaskStatus.RanToCompletion)
            {
                this.State = this.pollTask.Result;
                if (!this.IsReachable)
                {
                    Debug.Log($"Car link: map service answering (mode {this.State.Mode ?? "unknown"}, map {this.State.Map ?? "none"})");
                }
                this.IsReachable = true;
                this.IsLinkOff = false;
                if (this.DownloadedMap != null && this.State.Map != null && this.State.Map != this.DownloadedMap
                    && (this.State.Mode == "mapping" || this.State.Mode == "localization"))
                {
                    this.ForgetDownload();
                }
                // Only a request sent after the car accepted the command sees that command's job. A
                // different id is a newer job: ours is over, with an outcome that is no longer known
                bool isOtherJob = this.jobId != null && this.State.JobId != null && this.State.JobId != this.jobId;
                if (this.isAwaitingJob && this.pollSentAt >= this.jobAcceptedAt && (isOtherJob || !this.State.JobRunning))
                {
                    this.isAwaitingJob = false;
                    this.FinishJob(isOtherJob ? null : this.State.JobResult, isOtherJob ? null : this.State.JobMessage, now);
                }
                if (this.pollSentAt >= this.unansweredStopAt && !this.State.JobRunning && !(this.IsMapping && this.State.Map == this.commandMap))
                {
                    // The stop did reach the car, or the run ended there
                    this.unansweredStopAt = double.NaN;
                    this.Message = null;
                    this.Step = CarMapRunStep.Stopping;
                    this.FinishJob(null, null, now);
                }
            }
            else
            {
                if (this.IsReachable)
                {
                    Debug.LogWarning($"Car link: map service not answering: {this.pollTask.Exception?.InnerException?.Message}");
                }
                this.IsReachable = false;
                CarApiException error = this.pollTask.Exception?.InnerException as CarApiException;
                this.IsLinkOff = error?.Reason == "link_off";
                this.HasLostContact |= error == null || error.StatusCode == 0;
            }
            this.pollTask = null;
        }
        if (now >= this.nextPoll && !this.cancellation.IsCancellationRequested)
        {
            this.nextPoll = now + CarMapRun.PollInterval;
            this.pollSentAt = now;
            this.pollTask = this.api.GetStateAsync(this.cancellation.Token);
        }
    }

    private void FinishJob(string result, string reason, double now)
    {
        CarMapRunStep step = this.Step;
        Debug.Log($"Car link: {step} finished on the car ({result ?? "no result"}); car mode {this.State.Mode ?? "unknown"}, map {this.State.Map ?? "none"}, ours {this.OwnedMap ?? "none"}");
        this.Step = CarMapRunStep.Idle;
        if (CarMapRun.IsFailedResult(result))
        {
            Debug.LogWarning($"Car link: map command ended with '{result}' ({reason ?? "no reason"})");
            this.Message = step == CarMapRunStep.Starting ? "The car could not start mapping."
                : step == CarMapRunStep.Saving ? "The car could not save the map."
                : "The car could not stop mapping.";
            if (!string.IsNullOrWhiteSpace(reason))
            {
                this.Message += " " + reason.Trim();
            }
            if (step == CarMapRunStep.Starting)
            {
                this.OwnedMap = null;
            }
            return;
        }
        if (step == CarMapRunStep.Saving)
        {
            this.BeginDownload(this.commandMap, false, now);
        }
        else if (step == CarMapRunStep.Stopping)
        {
            string map = this.commandMap;
            this.OwnedMap = null;
            if (this.DownloadedMap == map)
            {
                this.BeginDownload(map, true, now);
            }
        }
        else if (step == CarMapRunStep.Starting)
        {
            // An earlier run's files do not describe this one, even under the same name
            this.ForgetDownload();
        }
    }

    private void ForgetDownload()
    {
        this.DownloadedMap = null;
        this.DownloadedRecording = null;
    }

    private void BeginDownload(string map, bool isRecording, double now)
    {
        this.recordingDeadline = now + CarMapRun.RecordingTimeout;
        this.downloadMap = map;
        this.isRecordingDownload = isRecording;
        this.downloadAttempts = 0;
        this.PackageProgress = null;
        this.StartDownload();
    }

    private void StartDownload()
    {
        this.builtProgress = null;
        this.Step = CarMapRunStep.Downloading;
        this.progress = 0;
        this.retryAt = double.NaN;
        this.downloadAttempts++;
        string folder = this.MapFolder(this.downloadMap);
        this.downloadTask = this.isRecordingDownload
            ? this.DownloadRecordingAsync(this.downloadMap, folder, this.cancellation.Token)
            : this.DownloadMapAsync(this.downloadMap, folder, this.cancellation.Token);
    }

    private void TickDownload(double now)
    {
        if (!double.IsNaN(this.retryAt) && now >= this.retryAt)
        {
            this.StartDownload();
        }
        if (this.downloadTask == null || !this.downloadTask.IsCompleted)
        {
            return;
        }
        if (this.downloadTask.Status == TaskStatus.RanToCompletion)
        {
            if (!this.isRecordingDownload)
            {
                this.DownloadedMap = this.downloadMap;
            }
            // The car may have moved to another map during a recording's download
            this.DownloadedRecording = this.DownloadedMap == this.downloadMap ? this.downloadTask.Result : null;
            this.IsRecordingPending = false;
            this.Step = CarMapRunStep.Idle;
        }
        else
        {
            Exception error = this.downloadTask.Exception?.InnerException;
            bool wasPending = this.IsRecordingPending;
            this.IsRecordingPending = this.isRecordingDownload && now < this.recordingDeadline
                && error is CarApiException refusal && refusal.Failure == CarApiFailure.Busy
                && (refusal.Reason == null || refusal.Reason == "building" || refusal.Reason == "recording");
            if (this.IsRecordingPending)
            {
                // A wait, not a failed attempt; it lasts as long as the package grows
                this.downloadAttempts = 0;
                if (this.builtProgress > (this.PackageProgress ?? 0))
                {
                    this.recordingDeadline = now + CarMapRun.RecordingTimeout;
                }
                this.PackageProgress = this.builtProgress;
            }
            if (!wasPending || !this.IsRecordingPending)
            {
                Debug.LogWarning($"Car link: download of {this.downloadMap} failed (attempt {this.downloadAttempts}): {error?.Message}");
            }
            if (this.downloadAttempts < CarMapRun.MaxAttempts && !this.cancellation.IsCancellationRequested)
            {
                this.retryAt = now + (this.IsRecordingPending ? CarMapRun.PendingInterval : CarMapRun.RetryInterval);
            }
            else if (this.isRecordingDownload)
            {
                this.Message = "Map saved. The car could not send its recording.";
                this.Step = CarMapRunStep.Idle;
            }
            else
            {
                string reason = error is CarApiException failure && failure.Failure == CarApiFailure.Http
                    ? $"The car could not send the map files ({failure.StatusCode})"
                    : CarMapRun.Describe(error);
                this.Message = reason.TrimEnd('.') + ". Save again to retry.";
                this.Step = CarMapRunStep.Idle;
            }
        }
        this.downloadTask = null;
    }

    /// <summary>
    /// Downloads the map image, its YAML, and meta.yaml. Returns null: the run's recording is not
    /// finished until the run stops.
    /// </summary>
    private async Task<string> DownloadMapAsync(string map, string folder, CancellationToken token)
    {
        string[] files = { map + ".pgm", map + ".yaml", "meta.yaml" };
        Directory.CreateDirectory(folder);
        for (int i = 0; i < files.Length; i++)
        {
            await this.api.DownloadFileAsync(map, files[i], Path.Combine(folder, files[i]), new FileProgress(this, i, files.Length), token)
                .ConfigureAwait(false);
            this.progress = (float)(i + 1) / files.Length;
        }
        return null;
    }

    /// <summary>
    /// Downloads the recording the car's map entry names; returns its path, or null when the entry
    /// names none.
    /// </summary>
    private async Task<string> DownloadRecordingAsync(string map, string folder, CancellationToken token)
    {
        MapEntry entry = await this.api.GetMapAsync(map, token).ConfigureAwait(false);
        if (entry.Recording == null)
        {
            return null;
        }
        Directory.CreateDirectory(folder);
        // Named after the recording, so a partial file never resumes into another recording
        string path = Path.Combine(folder, CarMapRun.CarFolderName(entry.Recording) + ".zip");
        try
        {
            await this.api.DownloadRecordingAsync(entry.Recording, path, new FileProgress(this, 0, 1), token).ConfigureAwait(false);
        }
        catch (CarApiException refusal) when (refusal.Reason == "building")
        {
            this.builtProgress = await this.BuiltShareAsync(entry.Recording, token).ConfigureAwait(false);
            throw;
        }
        return path;
    }

    /// <summary>
    /// How much of a recording's package the car has built, or null when its list does not say.
    /// </summary>
    private async Task<float?> BuiltShareAsync(string recording, CancellationToken token)
    {
        try
        {
            List<RecordingEntry> entries = await this.api.GetRecordingsAsync(token).ConfigureAwait(false);
            return (float?)entries.Find(each => each.Name == recording)?.PackageProgress;
        }
        catch (CarApiException)
        {
            return null;
        }
    }

    /// <summary>
    /// Maps one file's progress onto the whole download, on the thread that reports it.
    /// </summary>
    private sealed class FileProgress : IProgress<double>
    {
        private readonly CarMapRun owner;
        private readonly int index;
        private readonly int count;

        public FileProgress(CarMapRun owner, int index, int count)
        {
            this.owner = owner;
            this.index = index;
            this.count = count;
        }

        public void Report(double value)
        {
            this.owner.progress = (float)((this.index + value) / this.count);
        }
    }
}
