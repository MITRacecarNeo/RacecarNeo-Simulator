using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// The recording viewer (recording-screen in MainMenu.uxml): a car recording's path on its map,
/// plots, topics, and mission, all at one time that plays or is picked on the slider, a plot, a
/// topic, or a mission event.
/// </summary>
public class RecordingScreen
{
    #region Constants
    private const string selectedTab = "mn-tab--selected";
    private const string selectedSegment = "mn-segment--selected";

    private static readonly float[] rates = { 1, 2, 4, 8 };

    /// <summary>
    /// Smallest top of the path's speed scale (in m/s), so standing still is not colored as driving.
    /// </summary>
    private const float minFastest = 0.5f;
    #endregion

    #region Public Interface
    /// <summary>
    /// Shown time in seconds from the recording's start.
    /// </summary>
    public float ShownTime { get; private set; }

    public bool IsPlaying { get; private set; }

    /// <summary>
    /// The recording shown, or null while closed.
    /// </summary>
    public RecordingReview Review { get; private set; }

    /// <param name="screen">The recording-screen element.</param>
    public RecordingScreen(VisualElement screen)
    {
        this.root = screen;
        this.map = screen.Q<CarMinimap>("rv-map");
        this.slider = screen.Q<Slider>("rv-time");
        this.play = screen.Q<Button>("rv-play");
        this.clock = screen.Q<Label>("rv-clock");
        this.body = screen.Q<ScrollView>("rv-body");
        this.body.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        this.play.clicked += this.TogglePlay;
        this.slider.RegisterValueChangedCallback(evt => this.Seek(evt.newValue));
        VisualElement speeds = screen.Q("rv-rates");
        foreach (float each in RecordingScreen.rates)
        {
            Button segment = new Button(() => this.SetRate(each)) { text = each.ToString("0", CultureInfo.InvariantCulture) + "x", userData = each };
            segment.AddToClassList("mn-segment");
            speeds.Add(segment);
        }
        VisualElement ramp = screen.Q("rv-ramp");
        foreach (Color32 color in CarMinimap.SpeedRamp)
        {
            VisualElement step = new VisualElement();
            step.AddToClassList("rv-ramp-step");
            step.style.backgroundColor = (Color)color;
            ramp.Add(step);
        }
    }

    /// <summary>
    /// Shows a recording from its start, paused.
    /// </summary>
    public void Show(RecordingReview shown)
    {
        this.Review = shown;
        this.SetPlaying(false);
        this.ShownTime = 0;
        this.root.Q<Label>("rv-title").text = shown.Manifest.RecordingName;
        this.BuildFacts();
        this.BuildMap();
        this.slider.lowValue = 0;
        this.slider.highValue = shown.Duration;
        this.BuildTabs();
        this.SetRate(1);
        this.Seek(0);
    }

    /// <summary>
    /// Frees the shown recording.
    /// </summary>
    public void Close()
    {
        this.SetPlaying(false);
        this.Review = null;
        this.follow.Clear();
        this.root.Q("rv-tabs").Clear();
        this.body.Clear();
        this.map.SetRecording(new CarPose[0], new float[0], 1, new MapMark[0]);
        this.map.ClearMap();
        this.map.Release();
    }

    /// <summary>
    /// Moves a playing recording on by real time (in seconds); it pauses at its end.
    /// </summary>
    public void Update(float elapsed)
    {
        if (!this.IsPlaying)
        {
            return;
        }
        this.MoveTo(this.ShownTime + elapsed * this.rate);
        if (this.ShownTime >= this.Review.Duration)
        {
            this.SetPlaying(false);
        }
    }

    /// <summary>
    /// Shows a time.
    /// </summary>
    public void Seek(float time)
    {
        if (this.Review == null)
        {
            return;
        }
        this.MoveTo(time);
        // The map limits how often a moving car redraws it; a picked time must always show
        this.map.MarkDirtyRepaint();
    }

    public void TogglePlay()
    {
        if (!this.IsPlaying && this.ShownTime >= this.Review.Duration)
        {
            this.Seek(0);
        }
        this.SetPlaying(!this.IsPlaying);
    }

    /// <summary>
    /// Plays at a multiple of real time.
    /// </summary>
    public void SetRate(float times)
    {
        this.rate = times;
        foreach (Button segment in this.root.Q("rv-rates").Children().OfType<Button>())
        {
            segment.EnableInClassList(RecordingScreen.selectedSegment, (float)segment.userData == times);
        }
    }
    #endregion

    private readonly VisualElement root;
    private readonly CarMinimap map;
    private readonly Slider slider;
    private readonly Button play;
    private readonly Label clock;
    private readonly ScrollView body;

    /// <summary>
    /// What the open tab updates when the time changes.
    /// </summary>
    private readonly List<Action<float>> follow = new List<Action<float>>();
    private float rate = 1;

    private void SetPlaying(bool isPlaying)
    {
        this.IsPlaying = isPlaying;
        this.play.text = isPlaying ? "Pause" : "Play";
        this.map.MarkDirtyRepaint();
    }

    private void MoveTo(float time)
    {
        this.ShownTime = Mathf.Clamp(time, 0, this.Review.Duration);
        this.slider.SetValueWithoutNotify(this.ShownTime);
        this.clock.text = $"{RecordingReview.FormatTime(this.ShownTime)} / {RecordingReview.FormatTime(this.Review.Duration)}";
        // Before the first pose the car waits where it was first seen
        CarPose? pose = this.Review.PoseAt(this.ShownTime) ?? (this.Review.Path.Count > 0 ? this.Review.Path[0].Value : (CarPose?)null);
        if (pose.HasValue)
        {
            this.map.SetCar(pose.Value, this.Review.StateAt(this.ShownTime)?.IsLost == true, false);
        }
        foreach (Action<float> each in this.follow)
        {
            each(this.ShownTime);
        }
    }

    private void BuildFacts()
    {
        VisualElement facts = this.root.Q("rv-facts");
        facts.Clear();
        PackageManifest manifest = this.Review.Manifest;
        DateTime recorded = DateTimeOffset.FromUnixTimeMilliseconds((long)(this.Review.Start * 1000)).LocalDateTime;
        RecordingScreen.AddFact(facts, "Recorded", recorded.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        RecordingScreen.AddFact(facts, "Duration", RecordingReview.FormatTime(this.Review.Duration) + (this.Review.IsTruncated ? " (cut short)" : string.Empty));
        RecordingScreen.AddFact(facts, "Distance", this.Review.Distance.HasValue ? this.Review.Distance.Value.ToString("0.0", CultureInfo.InvariantCulture) + " m" : null);
        RecordingScreen.AddFact(facts, "Car", manifest.CarHostname);
        RecordingScreen.AddFact(facts, "Driver", manifest.DriverVersion);
        RecordingScreen.AddFact(facts, "Firmware", manifest.FirmwareVersion);
        RecordingScreen.AddFact(facts, "Surface", CarLinkFields.OptionalString(manifest.Source, "surface"));
        RecordingScreen.AddFact(facts, "Notes", CarLinkFields.OptionalString(manifest.Source, "notes"));
    }

    /// <summary>
    /// Adds a named value to a row; nothing without a value.
    /// </summary>
    private static void AddFact(VisualElement facts, string name, string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }
        VisualElement fact = new VisualElement();
        fact.AddToClassList("rv-fact");
        fact.Add(TimePlot.Text(name, "rcn-caption", "rcn-muted"));
        fact.Add(TimePlot.Text(value, "rcn-label"));
        facts.Add(fact);
    }

    private void BuildMap()
    {
        RecordingReview shown = this.Review;
        this.root.Q("rv-map-card").style.display = shown.Map != null ? DisplayStyle.Flex : DisplayStyle.None;
        this.map.SetMap(shown.Map);
        float fastest = RecordingScreen.minFastest;
        foreach (float speed in shown.PathSpeeds)
        {
            fastest = float.IsNaN(speed) ? fastest : Mathf.Max(fastest, Mathf.Abs(speed));
        }
        List<MapMark> marks = new List<MapMark>();
        for (int i = 0; shown.Mission != null && i < shown.Mission.Waypoints.Count; i++)
        {
            (double x, double y) = shown.Mission.Waypoints[i];
            marks.Add(new MapMark(x, y, (i + 1).ToString(CultureInfo.InvariantCulture)));
        }
        if (shown.Path.Count > 0)
        {
            CarPose start = shown.Path[0].Value;
            CarPose end = shown.Path[shown.Path.Count - 1].Value;
            marks.Add(new MapMark(end.X, end.Y, "E"));
            marks.Add(new MapMark(start.X, start.Y, "S"));
        }
        this.map.SetRecording(shown.Path.Select(pose => pose.Value).ToArray(), shown.PathSpeeds, fastest, marks);
        this.root.Q("rv-legend").style.display = shown.Path.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        this.root.Q<Label>("rv-fastest").text = fastest.ToString("0.0", CultureInfo.InvariantCulture) + " m/s";
    }

    private void BuildTabs()
    {
        VisualElement tabs = this.root.Q("rv-tabs");
        tabs.Clear();
        this.AddTab(tabs, "Plots", this.BuildPlots);
        this.AddTab(tabs, "Topics", this.BuildTopics);
        if (this.Review.Mission != null)
        {
            this.AddTab(tabs, "Mission", this.BuildMission);
        }
        this.OpenTab(tabs.Q<Button>(), this.BuildPlots);
    }

    private void AddTab(VisualElement tabs, string name, Action build)
    {
        Button tab = new Button { text = name };
        tab.clicked += () => this.OpenTab(tab, build);
        tab.AddToClassList("mn-tab");
        tabs.Add(tab);
    }

    private void OpenTab(Button tab, Action build)
    {
        foreach (VisualElement each in tab.parent.Children())
        {
            each.EnableInClassList(RecordingScreen.selectedTab, each == tab);
        }
        this.follow.Clear();
        this.body.Clear();
        this.body.scrollOffset = Vector2.zero;
        build();
        foreach (Action<float> each in this.follow)
        {
            each(this.ShownTime);
        }
    }

    private void BuildPlots()
    {
        float duration = this.Review.Duration;
        if (this.Review.States.Count > 0)
        {
            VisualElement head = new VisualElement();
            head.AddToClassList("rv-plot-head");
            head.Add(TimePlot.Text("Mode", "rcn-label", "rv-plot-title"));
            Label now = TimePlot.Text(string.Empty, "rcn-caption", "rcn-muted");
            head.Add(now);
            this.body.Add(head);
            TimeStrip states = new TimeStrip(this.Review.States, duration);
            states.Picked += this.Seek;
            this.body.Add(states);
            this.follow.Add(states.Show);
            this.follow.Add(time => now.text = this.Review.StateAt(time)?.Text ?? "-");
        }
        foreach (ReviewPlot each in this.Review.Plots)
        {
            TimePlot plot = new TimePlot(each, duration);
            plot.Picked += this.Seek;
            this.body.Add(plot);
            this.follow.Add(plot.Show);
        }
    }

    private void BuildTopics()
    {
        foreach (ReviewTopic topic in this.Review.Topics)
        {
            VisualElement row = new VisualElement();
            row.AddToClassList("rv-topic");
            VisualElement head = new VisualElement();
            head.AddToClassList("rv-plot-head");
            head.Add(TimePlot.Text(topic.Name, "rcn-label", "rv-plot-title"));
            head.Add(TimePlot.Text(topic.Type, "rcn-caption", "rcn-muted", "rv-topic-type"));
            head.Add(TimePlot.Text(topic.Count.ToString(CultureInfo.InvariantCulture), "rcn-caption", "rcn-numeric", "rv-topic-count"));
            head.Add(TimePlot.Text(topic.Rate.ToString("0.0", CultureInfo.InvariantCulture) + " Hz", "rcn-caption", "rcn-numeric", "rv-topic-count"));
            row.Add(head);
            TimeStrip strip = new TimeStrip(topic.Density, this.Review.Duration);
            strip.Picked += this.Seek;
            row.Add(strip);
            this.body.Add(row);
            this.follow.Add(strip.Show);
        }
    }

    private void BuildMission()
    {
        ReviewMission mission = this.Review.Mission;
        VisualElement facts = new VisualElement();
        facts.AddToClassList("rv-facts");
        this.body.Add(facts);
        string reached = mission.Reached.Count.ToString(CultureInfo.InvariantCulture);
        RecordingScreen.AddFact(facts, "Waypoints reached", mission.Waypoints.Count > 0 ? $"{reached} of {mission.Waypoints.Count}" : reached);
        RecordingScreen.AddFact(facts, "Not reached", string.Join(", ", Enumerable.Range(1, mission.Waypoints.Count).Where(each => !mission.Reached.Contains(each))));
        RecordingScreen.AddFact(facts, "Stops", mission.Stops == 0 ? "0" : $"{mission.Stops} ({mission.StoppedSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s)");

        foreach (MissionEvent each in mission.Events)
        {
            MissionEvent shown = each;
            Button row = new Button(() => this.Seek(shown.Time));
            row.AddToClassList("rv-event");
            row.Add(TimePlot.Text(RecordingReview.FormatTime(shown.Time), "rcn-caption", "rcn-numeric", "rcn-muted", "rv-event-time"));
            row.Add(TimePlot.Text(shown.Text, "rcn-label", "rv-event-text"));
            row.Add(TimePlot.Text(shown.Waypoint > 0 ? $"Waypoint {shown.Waypoint}" : string.Empty, "rcn-caption", "rcn-muted"));
            this.body.Add(row);
        }
    }
}
