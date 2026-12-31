using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using UnityEngine;

/// <summary>
/// One line of a plot over a recording. Times are seconds from the recording's start; a NaN value
/// breaks the line.
/// </summary>
public sealed class ReviewSeries
{
    /// <summary>
    /// Longest time a value holds without a new one (in seconds).
    /// </summary>
    public const float MaxGap = 1;

    public string Name;

    /// <summary>
    /// The line's color slot in its plot; a line without data leaves its slot unused.
    /// </summary>
    public int Slot;

    public readonly List<float> Times = new List<float>();
    public readonly List<float> Values = new List<float>();

    public void Add(double time, double value)
    {
        this.Times.Add((float)time);
        this.Values.Add((float)value);
    }

    /// <summary>
    /// The newest value at a time, or NaN when there is none within MaxGap.
    /// </summary>
    public float At(float time)
    {
        int index = this.Times.BinarySearch(time);
        if (index < 0)
        {
            index = ~index - 1;
        }
        return index >= 0 && time - this.Times[index] <= ReviewSeries.MaxGap ? this.Values[index] : float.NaN;
    }
}

/// <summary>
/// A plot of up to three lines in one unit.
/// </summary>
public sealed class ReviewPlot
{
    public string Title;
    public string Unit;

    /// <summary>
    /// Decimals shown in values.
    /// </summary>
    public int Digits = 2;

    /// <summary>
    /// The value axis, or null to fit the data.
    /// </summary>
    public (float Low, float High)? Range;

    public readonly List<ReviewSeries> Series = new List<ReviewSeries>();
}

/// <summary>
/// A span of the recording in one localization state.
/// </summary>
public struct ReviewState
{
    public float From;
    public float To;
    public string Text;

    /// <summary>
    /// The car had a map but not its place on it.
    /// </summary>
    public bool IsLost;
}

/// <summary>
/// One topic of a recording: its message count, rate, and messages over time.
/// </summary>
public sealed class ReviewTopic
{
    public string Name;
    public string Type;
    public int Count;
    public double Rate;

    /// <summary>
    /// Messages per time bin, relative to the fullest bin (0 to 1).
    /// </summary>
    public float[] Density;
}

/// <summary>
/// Something that happened in a mission.
/// </summary>
public struct MissionEvent
{
    public float Time;
    public string Text;

    /// <summary>
    /// The waypoint driven to, counted from 1; 0 when the event names none.
    /// </summary>
    public int Waypoint;
}

/// <summary>
/// The mission driven in a recording, from the car's events.jsonl.
/// </summary>
public sealed class ReviewMission
{
    public const string FileName = "events.jsonl";

    /// <summary>
    /// The mission's waypoints (map frame, meters).
    /// </summary>
    public readonly List<(double X, double Y)> Waypoints = new List<(double X, double Y)>();

    public readonly List<MissionEvent> Events = new List<MissionEvent>();

    /// <summary>
    /// Waypoints reached at least once in this recording, counted from 1.
    /// </summary>
    public readonly SortedSet<int> Reached = new SortedSet<int>();

    /// <summary>
    /// Pauses and searches for the car's place, each from its start to the event that ended it.
    /// </summary>
    public int Stops;
    public double StoppedSeconds;

    /// <summary>
    /// Reads events.jsonl; a line that does not read is skipped.
    /// </summary>
    /// <param name="start">The recording's start (in seconds since the epoch).</param>
    /// <returns>Null when the file holds no events.</returns>
    public static ReviewMission Parse(string text, double start)
    {
        ReviewMission mission = new ReviewMission();
        double? stopped = null;
        foreach (string line in text.Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                continue;
            }
            try
            {
                CarLinkValue value = CarLinkJson.Parse(line);
                string kind = CarLinkFields.String(value, "event");
                double time = CarLinkFields.Double(value, "t") - start;
                int waypoint = CarLinkFields.OptionalInt(value, "waypoint") ?? 0;
                if (!value.At("mission.waypoints").IsNull)
                {
                    mission.Waypoints.Clear();
                    foreach (CarLinkValue each in value.At("mission.waypoints").Items)
                    {
                        mission.Waypoints.Add((CarLinkFields.Double(each, "x"), CarLinkFields.Double(each, "y")));
                    }
                }
                if (kind == "reached" && waypoint > 0)
                {
                    mission.Reached.Add(waypoint);
                }
                if (kind == "paused" || kind == "relocalizing")
                {
                    mission.Stops += stopped == null ? 1 : 0;
                    stopped = stopped ?? time;
                }
                else if (stopped != null && (kind == "resumed" || kind == "localized" || kind == "arrived"))
                {
                    mission.StoppedSeconds += time - stopped.Value;
                    stopped = null;
                }
                string shown = ReviewMission.Describe(kind, CarLinkFields.OptionalString(value, "reason"));
                if (shown != null)
                {
                    mission.Events.Add(new MissionEvent { Time = (float)time, Text = shown, Waypoint = waypoint });
                }
            }
            catch (CarLinkFormatException)
            {
            }
        }
        return mission.Events.Count > 0 ? mission : null;
    }

    /// <summary>
    /// An event as shown, or null for the planner's routine steps.
    /// </summary>
    private static string Describe(string kind, string reason)
    {
        switch (kind)
        {
            case "recording":
            case "sent":
            case "planned":
                return null;
            case "relocalizing":
                return "Localization lost";
            case "localized":
                return "Localized";
            case "arrived":
                return "Finished";
        }
        string text = kind.Replace('_', ' ');
        text = text.Length > 0 ? char.ToUpperInvariant(text[0]) + text.Substring(1) : text;
        return string.IsNullOrEmpty(reason) ? text : $"{text}: {reason}";
    }
}

/// <summary>
/// A data package prepared for viewing: the map, the driven path, plots, topics, and mission on one
/// time axis starting at 0.
/// </summary>
public sealed class RecordingReview
{
    #region Constants
    public const int DensityBins = 200;

    /// <summary>
    /// Speed from map poses is measured over this long (in seconds).
    /// </summary>
    private const double speedWindow = 0.4;

    /// <summary>
    /// A step between two poses faster than this is a corrected position, not driving (in m/s).
    /// </summary>
    private const double maxSpeed = 5;

    /// <summary>
    /// Free space around the path when the recording has no map (in meters).
    /// </summary>
    private const double margin = 0.5;

    private const float blankResolution = 0.05f;

    /// <summary>
    /// Longest side of the blank map, in cells; a longer path gets larger cells.
    /// </summary>
    private const int blankMaxCells = 1000;

    private const double degrees = 180 / Math.PI;

    /// <summary>
    /// How long tilt follows the gyro before the direction of gravity corrects it (in seconds).
    /// </summary>
    private const double tiltFilterTime = 1;

    private static readonly string[] topics =
    {
        CarRecording.PoseTopic,
        CarRecording.StatusTopic,
        CarRecording.OdometryTopic,
        CarRecording.IntegratedOdometryTopic,
        CarRecording.DriveTopic,
        CarRecording.EncoderTopic,
        CarRecording.VoltageTopic,
        CarRecording.CurrentTopic,
        CarRecording.ImuTopic,
        CarRecording.RawImuTopic,
        CarRecording.MapTopic,
        CarRecording.TransformTopic,
        CarRecording.StaticTransformTopic,
    };
    #endregion

    #region Public Interface
    public PackageManifest Manifest;

    /// <summary>
    /// Time of the first message (in seconds since the epoch) and the time to the last.
    /// </summary>
    public double Start;
    public float Duration;

    /// <summary>
    /// Distance driven (in meters), or null when the recording does not say.
    /// </summary>
    public double? Distance;

    /// <summary>
    /// The map; a blank one around the path when the recording has none; null without either.
    /// </summary>
    public OccupancyGridMsg Map;

    /// <summary>
    /// The car's poses on Map, and its speed along each (in m/s, NaN where the position was
    /// corrected).
    /// </summary>
    public List<Timed<CarPose>> Path = new List<Timed<CarPose>>();
    public List<float> PathSpeeds = new List<float>();

    public readonly List<ReviewPlot> Plots = new List<ReviewPlot>();
    public readonly List<ReviewState> States = new List<ReviewState>();
    public readonly List<ReviewTopic> Topics = new List<ReviewTopic>();

    /// <summary>
    /// The mission, or null when the recording has none.
    /// </summary>
    public ReviewMission Mission;

    /// <summary>
    /// True when the recording ended without being closed.
    /// </summary>
    public bool IsTruncated;

    /// <exception cref="CarLinkFormatException">The recording is damaged or empty.</exception>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public static RecordingReview Read(CarDataPackage package, IProgress<double> progress = null, CancellationToken cancellation = default)
    {
        CarRecording recording = package.Read(RecordingReview.topics, progress, cancellation);
        string events = package.Manifest.BagPath + "/" + ReviewMission.FileName;
        return RecordingReview.From(package.Manifest, recording, package.ReadMap() ?? recording.Map, package.Exists(events) ? package.ReadText(events) : null);
    }

    /// <param name="events">The text of events.jsonl, or null.</param>
    public static RecordingReview From(PackageManifest manifest, CarRecording recording, OccupancyGridMsg map, string events)
    {
        double start = double.PositiveInfinity;
        double end = double.NegativeInfinity;
        foreach (RecordedTopic topic in recording.Topics.Values)
        {
            foreach (double time in topic.Times)
            {
                start = Math.Min(start, time);
                end = Math.Max(end, time);
            }
        }
        if (end < start)
        {
            throw new CarLinkFormatException("the recording is empty");
        }
        RecordingReview review = new RecordingReview
        {
            Manifest = manifest,
            Start = start,
            Duration = (float)Math.Max(end - start, 0.001),
            Map = map,
            IsTruncated = recording.IsTruncated,
            Mission = events != null ? ReviewMission.Parse(events, start) : null,
        };
        List<Timed<CarPose>> odometry = RecordingReview.OdometryPath(recording);
        review.Path = recording.MapPoses();
        if (map == null)
        {
            // Without a map, odometry alone still draws the shape driven
            review.Path = review.Path.Count > 0 ? review.Path : odometry;
            review.Map = RecordingReview.Blank(review.Path);
        }
        review.PathSpeeds = RecordingReview.Speeds(review.Path);
        // The path on the map leaves out wheel slip
        List<Timed<CarPose>> measured = review.Path.Count > 0 ? review.Path : odometry;
        review.Distance = measured.Count > 0 ? RecordingReview.Length(measured) : (double?)null;
        review.AddTopics(recording);
        review.AddStates(recording);
        review.AddPlots(recording);
        return review;
    }

    /// <summary>
    /// The car's pose on the map at a time from the start; null before the first pose. Between two
    /// poses it moves evenly, except across a correction or a gap.
    /// </summary>
    public CarPose? PoseAt(float time)
    {
        int at = CarRecording.IndexAt(this.Path, this.Start + time);
        if (at < 0)
        {
            return null;
        }
        Timed<CarPose> from = this.Path[at];
        if (at + 1 == this.Path.Count)
        {
            return from.Value;
        }
        Timed<CarPose> to = this.Path[at + 1];
        double span = to.Time - from.Time;
        if (span <= 0 || span > ReviewSeries.MaxGap || RecordingReview.IsCorrection(from, to))
        {
            return from.Value;
        }
        double part = (this.Start + time - from.Time) / span;
        return new CarPose(
            from.Value.X + part * (to.Value.X - from.Value.X),
            from.Value.Y + part * (to.Value.Y - from.Value.Y),
            CarFrames.WrapAngle(from.Value.Yaw + part * CarFrames.WrapAngle(to.Value.Yaw - from.Value.Yaw)));
    }

    /// <summary>
    /// The state at a time, or null.
    /// </summary>
    public ReviewState? StateAt(float time)
    {
        foreach (ReviewState state in this.States)
        {
            if (time >= state.From && time <= state.To)
            {
                return state;
            }
        }
        return null;
    }

    /// <summary>
    /// A time as m:ss.t.
    /// </summary>
    public static string FormatTime(double seconds)
    {
        long tenths = (long)Math.Round(Math.Abs(seconds) * 10);
        string sign = seconds < 0 && tenths > 0 ? "-" : string.Empty;
        return string.Format(CultureInfo.InvariantCulture, "{0}{1}:{2:00}.{3}", sign, tenths / 600, tenths / 10 % 60, tenths % 10);
    }

    /// <summary>
    /// True when the car cannot have driven from one pose to the next.
    /// </summary>
    public static bool IsCorrection(Timed<CarPose> from, Timed<CarPose> to)
    {
        double step = from.Value.DistanceTo(to.Value);
        return step > 0.1 && step > RecordingReview.maxSpeed * (to.Time - from.Time);
    }
    #endregion

    /// <summary>
    /// The odometry poses of the first topic whose position changes. A car can publish /odom with
    /// only its forward speed set; the speeds are then added up from the origin, turning with the
    /// IMU when odometry has no yaw rate.
    /// </summary>
    private static List<Timed<CarPose>> OdometryPath(CarRecording recording)
    {
        foreach (List<Timed<OdometryMsg>> source in new[] { recording.Odometry, recording.IntegratedOdometry })
        {
            if (source.Exists(each => each.Value.X != source[0].Value.X || each.Value.Y != source[0].Value.Y))
            {
                return source.ConvertAll(each => new Timed<CarPose>(each.Time, new CarPose(each.Value.X, each.Value.Y, each.Value.Yaw)));
            }
        }

        List<Timed<OdometryMsg>> speeds = recording.Odometry.Count > 0 ? recording.Odometry : recording.IntegratedOdometry;
        List<Timed<ImuMsg>> imu = recording.Imu.Count > 0 ? recording.Imu : recording.RawImu;
        bool turnsWithImu = !RecordingReview.HasYawRate(speeds);
        List<Timed<CarPose>> path = new List<Timed<CarPose>>();
        double x = 0;
        double y = 0;
        double yaw = 0;
        for (int i = 0; i < speeds.Count; i++)
        {
            double step = i > 0 ? speeds[i].Time - speeds[i - 1].Time : 0;
            if (step > 0 && step <= ReviewSeries.MaxGap)
            {
                OdometryMsg from = speeds[i - 1].Value;
                double yawRate = from.AngularZ;
                if (turnsWithImu)
                {
                    int turn = CarRecording.IndexAt(imu, speeds[i - 1].Time);
                    yawRate = turn >= 0 ? imu[turn].Value.AngularVelocity.z : 0;
                }
                double heading = yaw + yawRate * step / 2;
                x += (from.LinearX * Math.Cos(heading) - from.LinearY * Math.Sin(heading)) * step;
                y += (from.LinearX * Math.Sin(heading) + from.LinearY * Math.Cos(heading)) * step;
                yaw = CarFrames.WrapAngle(yaw + yawRate * step);
            }
            path.Add(new Timed<CarPose>(speeds[i].Time, new CarPose(x, y, yaw)));
        }
        return path;
    }

    private static bool HasYawRate(List<Timed<OdometryMsg>> odometry)
    {
        return odometry.Exists(each => each.Value.AngularZ != 0);
    }

    /// <summary>
    /// The car's lean (in radians) from the IMU's orientation; for an IMU without one, from its gyro,
    /// corrected by the direction of its acceleration. Driving also accelerates the car, so the
    /// acceleration alone would show a lean at every start and stop.
    /// </summary>
    private static List<Timed<(double Pitch, double Roll)>> Tilt(List<Timed<ImuMsg>> imu)
    {
        List<Timed<(double Pitch, double Roll)>> tilt = new List<Timed<(double Pitch, double Roll)>>();
        if (imu.Exists(each => each.Value.Pitch.HasValue))
        {
            foreach (Timed<ImuMsg> each in imu)
            {
                tilt.Add(new Timed<(double Pitch, double Roll)>(each.Time, (each.Value.Pitch ?? double.NaN, each.Value.Roll ?? double.NaN)));
            }
            return tilt;
        }

        foreach (Timed<ImuMsg> each in imu)
        {
            Vector3 up = each.Value.LinearAcceleration;
            if (up == Vector3.zero)
            {
                continue;
            }
            double pitch = Math.Atan2(-up.x, Math.Sqrt(up.y * up.y + up.z * up.z));
            double roll = Math.Atan2(up.y, up.z);
            double step = tilt.Count > 0 ? each.Time - tilt[tilt.Count - 1].Time : double.PositiveInfinity;
            if (step <= ReviewSeries.MaxGap)
            {
                (double Pitch, double Roll) last = tilt[tilt.Count - 1].Value;
                double kept = RecordingReview.tiltFilterTime / (RecordingReview.tiltFilterTime + Math.Max(step, 0));
                pitch = kept * (last.Pitch + each.Value.AngularVelocity.y * step) + (1 - kept) * pitch;
                roll = kept * (last.Roll + each.Value.AngularVelocity.x * step) + (1 - kept) * roll;
            }
            tilt.Add(new Timed<(double Pitch, double Roll)>(each.Time, (pitch, roll)));
        }
        return tilt;
    }

    private static double Length(List<Timed<CarPose>> path)
    {
        double length = 0;
        for (int i = 1; i < path.Count; i++)
        {
            length += RecordingReview.IsCorrection(path[i - 1], path[i]) ? 0 : path[i - 1].Value.DistanceTo(path[i].Value);
        }
        return length;
    }

    /// <summary>
    /// Speed along the car's heading at each pose, over speedWindow around it.
    /// </summary>
    private static List<float> Speeds(List<Timed<CarPose>> path)
    {
        List<float> speeds = new List<float>(path.Count);
        int from = 0;
        int to = 0;
        int lastCorrection = -1;
        for (int i = 0; i < path.Count; i++)
        {
            while (path[i].Time - path[from].Time > RecordingReview.speedWindow / 2)
            {
                from++;
            }
            to = Math.Max(to, i);
            while (to + 1 < path.Count && path[to + 1].Time - path[i].Time <= RecordingReview.speedWindow / 2)
            {
                to++;
                if (RecordingReview.IsCorrection(path[to - 1], path[to]))
                {
                    lastCorrection = to;
                }
            }
            double span = path[to].Time - path[from].Time;
            if (span <= 0 || lastCorrection > from)
            {
                speeds.Add(float.NaN);
                continue;
            }
            CarPose a = path[from].Value;
            CarPose b = path[to].Value;
            double yaw = path[i].Value.Yaw;
            speeds.Add((float)(((b.X - a.X) * Math.Cos(yaw) + (b.Y - a.Y) * Math.Sin(yaw)) / span));
        }
        return speeds;
    }

    /// <summary>
    /// A map of free cells around a path, or null without one.
    /// </summary>
    private static OccupancyGridMsg Blank(List<Timed<CarPose>> path)
    {
        if (path.Count == 0)
        {
            return null;
        }
        double left = double.PositiveInfinity;
        double bottom = double.PositiveInfinity;
        double right = double.NegativeInfinity;
        double top = double.NegativeInfinity;
        foreach (Timed<CarPose> pose in path)
        {
            left = Math.Min(left, pose.Value.X);
            right = Math.Max(right, pose.Value.X);
            bottom = Math.Min(bottom, pose.Value.Y);
            top = Math.Max(top, pose.Value.Y);
        }
        double width = right - left + 2 * RecordingReview.margin;
        double height = top - bottom + 2 * RecordingReview.margin;
        float resolution = Math.Max(RecordingReview.blankResolution, (float)(Math.Max(width, height) / RecordingReview.blankMaxCells));
        int columns = Math.Max(1, (int)Math.Ceiling(width / resolution));
        int rows = Math.Max(1, (int)Math.Ceiling(height / resolution));
        return new OccupancyGridMsg
        {
            FrameId = CarRecording.OdometryFrame,
            Resolution = resolution,
            Width = columns,
            Height = rows,
            OriginX = left - RecordingReview.margin,
            OriginY = bottom - RecordingReview.margin,
            Data = new sbyte[columns * rows],
        };
    }

    private void AddTopics(CarRecording recording)
    {
        foreach (RecordedTopic topic in recording.Topics.Values)
        {
            float[] density = new float[RecordingReview.DensityBins];
            float most = 0;
            foreach (double time in topic.Times)
            {
                int bin = Math.Min((int)((time - this.Start) / this.Duration * density.Length), density.Length - 1);
                most = Math.Max(most, ++density[bin]);
            }
            for (int i = 0; i < density.Length; i++)
            {
                density[i] /= most;
            }
            this.Topics.Add(new ReviewTopic { Name = topic.Name, Type = topic.Type, Count = topic.Times.Count, Rate = topic.Times.Count / (double)this.Duration, Density = density });
        }
    }

    private void AddStates(CarRecording recording)
    {
        for (int i = 0; i < recording.Status.Count; i++)
        {
            AutonomyStatus status = recording.Status[i].Value;
            string mode = string.IsNullOrEmpty(status.Mode) ? "Unknown" : char.ToUpperInvariant(status.Mode[0]) + status.Mode.Substring(1);
            bool isLost = status.Mode == "localization" && status.Localized == false;
            string text = isLost ? "Not localized" : mode;
            float from = Math.Max((float)(recording.Status[i].Time - this.Start), 0);
            float to = i + 1 < recording.Status.Count ? (float)(recording.Status[i + 1].Time - this.Start) : this.Duration;
            if (this.States.Count > 0 && this.States[this.States.Count - 1].Text == text)
            {
                ReviewState last = this.States[this.States.Count - 1];
                last.To = to;
                this.States[this.States.Count - 1] = last;
                continue;
            }
            this.States.Add(new ReviewState { From = from, To = to, Text = text, IsLost = isLost });
        }
    }

    private void AddPlots(CarRecording recording)
    {
        ReviewSeries map = new ReviewSeries { Name = "Localization" };
        if (recording.MapPoses().Count > 0)
        {
            for (int i = 0; i < this.Path.Count; i++)
            {
                map.Add(this.Path[i].Time - this.Start, this.PathSpeeds[i]);
            }
        }
        List<Timed<ImuMsg>> imu = recording.Imu.Count > 0 ? recording.Imu : recording.RawImu;
        List<Timed<(double Pitch, double Roll)>> tilt = RecordingReview.Tilt(imu);
        List<Timed<OdometryMsg>> odometry = recording.Odometry.Count > 0 ? recording.Odometry : recording.IntegratedOdometry;

        this.AddPlot("Speed", "m/s", 2, null,
            this.Line("Encoder", recording.EncoderSpeed, value => value),
            this.Line("Odometry", odometry, value => value.LinearX),
            map);
        this.AddPlot("Drive command", "-1 to 1", 2, (-1, 1),
            this.Line("Speed", recording.Drive, value => value.Speed),
            this.Line("Steering (left +)", recording.Drive, value => value.SteeringAngle));
        this.AddPlot("Yaw rate", "deg/s", 0, null,
            this.Line("IMU", imu, value => value.AngularVelocity.z * RecordingReview.degrees),
            this.Line("Odometry", RecordingReview.HasYawRate(odometry) ? odometry : new List<Timed<OdometryMsg>>(), value => value.AngularZ * RecordingReview.degrees));
        this.AddPlot("Tilt", "deg", 1, null,
            this.Line("Pitch", tilt, value => value.Pitch * RecordingReview.degrees),
            this.Line("Roll", tilt, value => value.Roll * RecordingReview.degrees));
        this.AddPlot("Acceleration", "m/s^2", 1, null,
            this.Line("Forward", imu, value => value.LinearAcceleration.x),
            this.Line("Left", imu, value => value.LinearAcceleration.y));
        this.AddPlot("Battery voltage", "V", 2, null, this.Line("Voltage", recording.BatteryVoltage, value => value));
        this.AddPlot("Battery current", "A", 1, null, this.Line("Current", recording.BatteryCurrent, value => value));
    }

    private ReviewSeries Line<T>(string name, List<Timed<T>> samples, Func<T, double> value)
    {
        ReviewSeries series = new ReviewSeries { Name = name };
        foreach (Timed<T> sample in samples)
        {
            series.Add(sample.Time - this.Start, value(sample.Value));
        }
        return series;
    }

    /// <summary>
    /// Adds a plot of the lines with a value; nothing when none has.
    /// </summary>
    private void AddPlot(string title, string unit, int digits, (float, float)? range, params ReviewSeries[] lines)
    {
        ReviewPlot plot = new ReviewPlot { Title = title, Unit = unit, Digits = digits, Range = range };
        for (int i = 0; i < lines.Length; i++)
        {
            ReviewSeries line = lines[i];
            line.Slot = i;
            if (line.Values.Exists(value => !float.IsNaN(value)))
            {
                plot.Series.Add(line);
            }
        }
        if (plot.Series.Count > 0)
        {
            this.Plots.Add(plot);
        }
    }
}
