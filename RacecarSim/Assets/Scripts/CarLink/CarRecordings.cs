using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// The car's recordings over its HTTP API (link interface 1.1): starts and stops one, lists the
/// finished ones, and downloads their data packages. The recording in progress comes from the map
/// run's state, which it polls anyway.
/// </summary>
public sealed class CarRecordings
{
    #region Constants
    /// <summary>
    /// Folder under the car's downloads that holds the packages.
    /// </summary>
    public const string Folder = "Recordings";

    /// <summary>
    /// Seconds between requests while the car builds a package.
    /// </summary>
    public const double BuildInterval = 2;

    /// <summary>
    /// Longest wait for a package without progress on the car (in seconds).
    /// </summary>
    public const double BuildTimeout = 120;

    /// <summary>
    /// Seconds before a failed download resumes.
    /// </summary>
    public const double RetryInterval = 5;

    public const int MaxAttempts = 3;

    /// <summary>
    /// Longest wait for the car's state to show a recording it said it started or stopped.
    /// </summary>
    public const double StateTimeout = 5;
    #endregion

    #region Public Interface
    /// <summary>
    /// Finished recordings, newest first; empty before the first answer.
    /// </summary>
    public IReadOnlyList<RecordingEntry> Entries { get { return this.entries; } }

    /// <summary>
    /// Goes up when the car's list of recordings changes; 0 before the first answer.
    /// </summary>
    public int Version { get; private set; }

    /// <summary>
    /// The recording in progress on the car, or null.
    /// </summary>
    public CarRecordingStatus Current { get { return this.run.State?.Recording; } }

    public bool IsStarting { get; private set; }

    public bool IsStopping { get; private set; }

    /// <summary>
    /// Why the last command or download failed, or null.
    /// </summary>
    public string Message { get; private set; }

    /// <summary>
    /// The recording being downloaded, or null.
    /// </summary>
    public string DownloadName { get; private set; }

    /// <summary>
    /// True while the car builds the package.
    /// </summary>
    public bool IsPreparing { get; private set; }

    /// <summary>
    /// Share of the package built or, once it is, downloaded (0 to 1).
    /// </summary>
    public float Progress { get { return this.IsPreparing ? this.buildProgress : this.progress; } }

    public bool CanStart
    {
        get { return this.run.IsReachable && !this.run.IsHeld && this.run.State != null && this.Current == null && !this.IsStarting && !this.IsStopping; }
    }

    public bool CanStop { get { return this.run.IsReachable && !this.run.IsHeld && this.Current != null && !this.IsStarting && !this.IsStopping; } }

    /// <param name="api">The car's API; the caller disposes it after Cancel.</param>
    /// <param name="run">The map run that polls the car's state.</param>
    /// <param name="carFolder">Folder for this car's downloads.</param>
    public CarRecordings(CarApiClient api, CarMapRun run, string carFolder)
    {
        this.api = api;
        this.run = run;
        this.folder = Path.Combine(carFolder, CarRecordings.Folder);
    }

    public void Start()
    {
        if (this.CanStart)
        {
            this.IsStarting = true;
            this.Message = null;
            this.stateDeadline = double.NaN;
            this.command = this.api.StartRecordingAsync(null, this.cancellation.Token);
        }
    }

    public void Stop()
    {
        if (this.CanStop)
        {
            this.IsStopping = true;
            this.Message = null;
            this.stateDeadline = double.NaN;
            this.command = this.api.StopRecordingAsync(this.cancellation.Token);
        }
    }

    /// <summary>
    /// Downloads a recording's package, one at a time; the car builds it first when it must.
    /// </summary>
    public void Download(string name)
    {
        if (this.DownloadName != null || !CarApiClient.IsValidRecordingName(name))
        {
            return;
        }
        this.DownloadName = name;
        this.Message = null;
        this.IsPreparing = false;
        this.buildProgress = 0;
        this.attempts = 0;
        this.buildDeadline = double.NaN;
        this.downloadCancellation = CancellationTokenSource.CreateLinkedTokenSource(this.cancellation.Token);
        if (this.run.IsHeld)
        {
            // Begins with the first Tick after the check
            this.retryAt = 0;
            return;
        }
        this.BeginDownload();
    }

    /// <summary>
    /// Ends the download; what arrived stays for the next attempt.
    /// </summary>
    public void CancelDownload()
    {
        this.downloadCancellation?.Cancel();
        this.EndDownload();
    }

    public bool IsDownloaded(string name)
    {
        return this.downloaded.Contains(name);
    }

    /// <summary>
    /// Where a recording's package is or will be.
    /// </summary>
    public string PathOf(string name)
    {
        return Path.Combine(this.folder, name + ".zip");
    }

    /// <summary>
    /// Advances requests and downloads.
    /// </summary>
    /// <param name="now">Link time (RosBridgeClient.Now).</param>
    public void Tick(double now)
    {
        if (this.cancellation.IsCancellationRequested)
        {
            return;
        }
        this.TickCommand(now);
        this.TickList();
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
    /// A short reason for a refused start or stop, for the panel.
    /// </summary>
    public static string Describe(Exception exception, bool isStart)
    {
        switch ((exception as CarApiException)?.Reason)
        {
            case "recording":
                return "The car is already recording";
            case "in_use":
                return "Stop this recording on the car";
            case "storage":
                return "The car's storage is full";
            case "link_off":
                return CarMapRun.LinkOff;
        }
        return isStart ? "The car could not start recording" : "The car could not stop recording";
    }
    #endregion

    private readonly CarApiClient api;
    private readonly CarMapRun run;
    private readonly string folder;
    private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
    private readonly HashSet<string> downloaded = new HashSet<string>();
    private List<RecordingEntry> entries = new List<RecordingEntry>();
    private Task<string> command;
    private double stateDeadline = double.NaN;
    private Task<List<RecordingEntry>> listTask;
    private bool needsList = true;
    private string seenRecording;
    private Task downloadTask;
    private CancellationTokenSource downloadCancellation;
    private int attempts;
    private double retryAt = double.NaN;
    private double buildDeadline = double.NaN;
    private float buildProgress;
    private float progress;

    private void TickCommand(double now)
    {
        if (this.command != null && this.command.IsCompleted)
        {
            if (this.command.Status == TaskStatus.RanToCompletion)
            {
                // The state polled before the answer is old; hold the buttons until it catches up
                this.stateDeadline = now + CarRecordings.StateTimeout;
            }
            else
            {
                Exception error = this.command.Exception?.InnerException;
                Debug.LogWarning($"Car link: recording command failed: {error?.Message}");
                this.Message = CarRecordings.Describe(error, this.IsStarting);
                this.IsStarting = false;
                this.IsStopping = false;
            }
            this.command = null;
        }
        if (this.command == null && (this.IsStarting || this.IsStopping) && (now >= this.stateDeadline || (this.Current != null) == this.IsStarting))
        {
            this.IsStarting = false;
            this.IsStopping = false;
        }
        string recording = this.Current?.Name;
        if (this.seenRecording != null && recording != this.seenRecording)
        {
            this.needsList = true;
        }
        this.seenRecording = recording;
    }

    private void TickList()
    {
        if (this.listTask != null && this.listTask.IsCompleted)
        {
            if (this.listTask.Status == TaskStatus.RanToCompletion)
            {
                List<RecordingEntry> listed = this.listTask.Result.FindAll(entry => CarApiClient.IsValidRecordingName(entry.Name));
                // A repeat during a build changes only the package's progress; the rows on screen stay
                bool isSame = this.Version > 0 && listed.Select(entry => entry.Name).SequenceEqual(this.entries.Select(entry => entry.Name));
                this.entries = listed;
                this.downloaded.Clear();
                foreach (RecordingEntry entry in this.entries)
                {
                    if (File.Exists(this.PathOf(entry.Name)))
                    {
                        this.downloaded.Add(entry.Name);
                    }
                }
                if (!isSame)
                {
                    this.Version++;
                }
            }
            else
            {
                Debug.LogWarning($"Car link: recordings not listed: {this.listTask.Exception?.InnerException?.Message}");
            }
            this.listTask = null;
        }
        if (!this.run.IsReachable)
        {
            // The list may have changed by the time the car answers again
            this.needsList = true;
        }
        else if (this.needsList && this.listTask == null)
        {
            this.needsList = false;
            this.listTask = this.api.GetRecordingsAsync(this.cancellation.Token);
        }
    }

    private void BeginDownload()
    {
        this.retryAt = double.NaN;
        this.progress = 0;
        this.attempts++;
        Directory.CreateDirectory(this.folder);
        this.downloadTask = this.api.DownloadRecordingAsync(this.DownloadName, this.PathOf(this.DownloadName), new DownloadProgress(this), this.downloadCancellation.Token);
    }

    private void EndDownload()
    {
        this.DownloadName = null;
        this.IsPreparing = false;
        this.downloadTask = null;
        this.retryAt = double.NaN;
        this.downloadCancellation = null;
    }

    private void TickDownload(double now)
    {
        if (this.DownloadName == null)
        {
            return;
        }
        if (now >= this.retryAt)
        {
            this.BeginDownload();
        }
        if (this.downloadTask == null || !this.downloadTask.IsCompleted)
        {
            this.IsPreparing &= this.progress <= 0;
            return;
        }
        if (this.downloadTask.Status == TaskStatus.RanToCompletion)
        {
            this.downloaded.Add(this.DownloadName);
            this.EndDownload();
            return;
        }
        CarApiException error = this.downloadTask.Exception?.InnerException as CarApiException;
        this.downloadTask = null;
        if (error?.Reason == "building" || error?.Reason == "recording")
        {
            this.WaitForBuild(now);
            return;
        }
        this.IsPreparing = false;
        Debug.LogWarning($"Car link: download of {this.DownloadName} failed (attempt {this.attempts}): {error?.Message}");
        bool isFinal = error?.Reason == "not_found" || error?.Reason == "storage" || error?.Reason == "failed" || error?.Reason == "invalid";
        if (this.attempts < CarRecordings.MaxAttempts && !isFinal)
        {
            this.retryAt = now + CarRecordings.RetryInterval;
            return;
        }
        this.Message = error?.Reason == "storage" ? "The car's storage is full"
            : error?.Failure == CarApiFailure.Checksum ? "The downloaded recording is damaged. Download it again."
            : "The car could not send the recording";
        this.EndDownload();
    }

    /// <summary>
    /// Asks again later while the car's build moves on; a wait is not a failed attempt.
    /// </summary>
    private void WaitForBuild(double now)
    {
        RecordingEntry entry = this.entries.Find(each => each.Name == this.DownloadName);
        float built = (float)(entry?.PackageProgress ?? 0);
        if (!this.IsPreparing || built > this.buildProgress || double.IsNaN(this.buildDeadline))
        {
            this.buildDeadline = now + CarRecordings.BuildTimeout;
        }
        this.IsPreparing = true;
        this.buildProgress = built;
        this.attempts = 0;
        if (now >= this.buildDeadline)
        {
            this.Message = "The car could not prepare the recording";
            this.EndDownload();
            return;
        }
        this.needsList = true;
        this.retryAt = now + CarRecordings.BuildInterval;
    }

    /// <summary>
    /// Takes the download's progress on the thread that reports it.
    /// </summary>
    private sealed class DownloadProgress : IProgress<double>
    {
        private readonly CarRecordings owner;

        public DownloadProgress(CarRecordings owner)
        {
            this.owner = owner;
        }

        public void Report(double value)
        {
            this.owner.progress = (float)value;
        }
    }
}
