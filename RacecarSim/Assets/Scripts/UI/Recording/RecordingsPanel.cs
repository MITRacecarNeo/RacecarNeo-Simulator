using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine.UIElements;

/// <summary>
/// The car world's recordings panel: the recording in progress on the car with Start and Stop, and
/// the finished ones to download and open. Hidden for a car without recordings on its API.
/// </summary>
public sealed class RecordingsPanel
{
    #region Public Interface
    /// <summary>
    /// True while the pointer is over the panel, so the scroll wheel moves its list only.
    /// </summary>
    public bool IsPointerOver { get; private set; }

    /// <param name="root">The panel element (cl-recordings).</param>
    /// <param name="open">Opens a downloaded package, by path.</param>
    public RecordingsPanel(VisualElement root, Action<string> open)
    {
        this.root = root;
        this.open = open;
        this.status = root.Q<Label>("cl-rec-status");
        this.message = root.Q<Label>("cl-rec-message");
        this.startButton = root.Q<Button>("cl-rec-start");
        this.stopButton = root.Q<Button>("cl-rec-stop");
        this.list = root.Q<ScrollView>("cl-rec-list");
        this.list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        this.list.verticalScrollerVisibility = ScrollerVisibility.Hidden;
        this.startButton.clicked += () => this.Command(recordings => recordings.Start());
        this.stopButton.clicked += () => this.Command(recordings => recordings.Stop());
        root.RegisterCallback<PointerEnterEvent>(evt => this.IsPointerOver = true);
        root.RegisterCallback<PointerLeaveEvent>(evt => this.IsPointerOver = false);
        root.style.display = DisplayStyle.None;
    }

    /// <summary>
    /// Shows the car's recordings as they are now; null hides the panel.
    /// </summary>
    public void Refresh(CarRecordings shown)
    {
        this.root.style.display = shown == null ? DisplayStyle.None : DisplayStyle.Flex;
        if (shown == null)
        {
            this.recordings = null;
            this.IsPointerOver = false;
            return;
        }
        if (shown != this.recordings || shown.Version != this.shownVersion)
        {
            this.recordings = shown;
            this.shownVersion = shown.Version;
            this.BuildRows();
        }
        this.status.text = RecordingsPanel.StatusText(shown);
        this.message.text = shown.Message ?? string.Empty;
        this.message.style.display = shown.Message == null ? DisplayStyle.None : DisplayStyle.Flex;
        this.startButton.SetEnabled(shown.CanStart);
        this.stopButton.SetEnabled(shown.CanStop);
        foreach (Row row in this.rows)
        {
            bool isActive = shown.DownloadName == row.Entry.Name;
            row.Detail.text = isActive ? RecordingsPanel.DownloadText(shown) : RecordingsPanel.DetailText(row.Entry);
            row.Action.text = isActive ? "Cancel" : shown.IsDownloaded(row.Entry.Name) ? "Open" : "Download";
            row.Action.SetEnabled(isActive || shown.DownloadName == null || shown.IsDownloaded(row.Entry.Name));
        }
    }

    /// <summary>
    /// The line for the recording in progress: its time and size.
    /// </summary>
    public static string StatusText(CarRecordings recordings)
    {
        if (recordings.IsStarting)
        {
            return "Starting";
        }
        if (recordings.IsStopping)
        {
            return "Stopping";
        }
        CarRecordingStatus current = recordings.Current;
        if (current == null)
        {
            return "Not recording";
        }
        List<string> parts = new List<string> { "Recording" };
        if (current.Elapsed.HasValue)
        {
            parts.Add(RecordingsPanel.TimeText(current.Elapsed.Value));
        }
        if (current.SizeBytes.HasValue)
        {
            parts.Add(RecordingsPanel.SizeText(current.SizeBytes.Value));
        }
        return string.Join("  ", parts);
    }

    /// <summary>
    /// A recording's name without the date and time the car puts in front, which the line under it
    /// shows; the whole name when nothing else is left or the start is unknown.
    /// </summary>
    public static string NameText(RecordingEntry entry)
    {
        Match dated = RecordingsPanel.datedName.Match(entry.Name);
        return dated.Success && !string.IsNullOrEmpty(entry.Start) ? dated.Groups[1].Value : entry.Name;
    }

    /// <summary>
    /// The line under a finished recording: when it started, its length, and its size.
    /// </summary>
    public static string DetailText(RecordingEntry entry)
    {
        List<string> parts = new List<string>();
        if (DateTimeOffset.TryParse(entry.Start, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset start))
        {
            parts.Add(start.ToString("MMM d HH:mm", CultureInfo.InvariantCulture));
        }
        if (entry.Duration.HasValue)
        {
            parts.Add(RecordingsPanel.TimeText(entry.Duration.Value));
        }
        if (entry.SizeBytes.HasValue)
        {
            parts.Add(RecordingsPanel.SizeText(entry.SizeBytes.Value));
        }
        return string.Join("  ", parts);
    }

    public static string TimeText(double seconds)
    {
        int whole = (int)Math.Max(0, seconds);
        return whole >= 3600
            ? $"{whole / 3600}:{whole / 60 % 60:00}:{whole % 60:00}"
            : $"{whole / 60}:{whole % 60:00}";
    }

    public static string SizeText(double bytes)
    {
        double megabytes = bytes / 1e6;
        return megabytes >= 1000
            ? (megabytes / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " GB"
            : megabytes.ToString(megabytes < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " MB";
    }
    #endregion

    private struct Row
    {
        public RecordingEntry Entry;
        public Label Detail;
        public Button Action;
    }

    private static readonly Regex datedName = new Regex(@"^\d{8}_\d{6}_(.+)$");

    private readonly VisualElement root;
    private readonly Action<string> open;
    private readonly Label status;
    private readonly Label message;
    private readonly Button startButton;
    private readonly Button stopButton;
    private readonly ScrollView list;
    private readonly List<Row> rows = new List<Row>();
    private CarRecordings recordings;
    private int shownVersion;

    private static string DownloadText(CarRecordings recordings)
    {
        string step = recordings.IsPreparing ? "Preparing on the car" : "Downloading";
        return $"{step} {(recordings.Progress * 100).ToString("0", CultureInfo.InvariantCulture)}%";
    }

    private void Command(Action<CarRecordings> command)
    {
        if (this.recordings != null)
        {
            command(this.recordings);
            this.Refresh(this.recordings);
        }
    }

    private void BuildRows()
    {
        this.list.Clear();
        this.rows.Clear();
        if (this.recordings.Entries.Count == 0)
        {
            Label empty = new Label("No recordings on the car");
            empty.AddToClassList("rcn-caption");
            empty.AddToClassList("rcn-muted");
            this.list.Add(empty);
        }
        foreach (RecordingEntry entry in this.recordings.Entries)
        {
            string name = entry.Name;
            VisualElement line = new VisualElement();
            line.AddToClassList("cl-rec-row");
            VisualElement text = new VisualElement();
            text.AddToClassList("cl-rec-text");
            // The car's text is shown as it is, without rich text tags
            Label title = new Label(RecordingsPanel.NameText(entry)) { enableRichText = false };
            title.AddToClassList("rcn-body");
            title.AddToClassList("cl-rec-name");
            Label detail = new Label();
            detail.AddToClassList("rcn-caption");
            detail.AddToClassList("rcn-muted");
            text.Add(title);
            text.Add(detail);
            Button action = new Button(() => this.Command(shown => this.Act(shown, name)));
            action.AddToClassList("rcn-button");
            action.AddToClassList("rcn-button--secondary");
            action.AddToClassList("cl-rec-action");
            line.Add(text);
            line.Add(action);
            this.list.Add(line);
            this.rows.Add(new Row { Entry = entry, Detail = detail, Action = action });
        }
    }

    private void Act(CarRecordings shown, string name)
    {
        if (shown.DownloadName == name)
        {
            shown.CancelDownload();
        }
        else if (shown.IsDownloaded(name))
        {
            this.open(shown.PathOf(name));
        }
        else
        {
            shown.Download(name);
        }
    }
}
