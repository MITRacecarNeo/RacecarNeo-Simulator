using System;
using System.Collections.Generic;

/// <summary>
/// Where the followed car's pose comes from.
/// </summary>
public enum CarPoseSource
{
    None,

    /// <summary>
    /// The car's integrated odometry: in its own frame before a map exists, else carried on from
    /// the last good map pose.
    /// </summary>
    Odometry,

    /// <summary>
    /// The car's localization on its map (map frame).
    /// </summary>
    Map,

    /// <summary>
    /// The last good map pose, standing still.
    /// </summary>
    Held
}

/// <summary>
/// Why the shown pose may be wrong.
/// </summary>
public enum CarPoseDoubt
{
    None,

    /// <summary>
    /// The car reports it is not localized.
    /// </summary>
    NotLocalized,

    /// <summary>
    /// The car's pose moved farther than the car can drive.
    /// </summary>
    Jump,

    /// <summary>
    /// The car has a map but its pose stopped arriving.
    /// </summary>
    NoMapPose,

    /// <summary>
    /// The car reports that its lidar fits the map poorly at its pose.
    /// </summary>
    ScanMismatch,

    /// <summary>
    /// The car's newest pose is old: its messages arrive late or stopped.
    /// </summary>
    Late
}

/// <summary>
/// A planar car pose (base_link) in meters and radians, counterclockwise.
/// </summary>
public struct CarPose
{
    public double X;
    public double Y;
    public double Yaw;

    public CarPose(double x, double y, double yaw)
    {
        this.X = x;
        this.Y = y;
        this.Yaw = yaw;
    }

    public double DistanceTo(CarPose other)
    {
        double dx = other.X - this.X;
        double dy = other.Y - this.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// This pose moved by the motion between two poses of another frame.
    /// </summary>
    public CarPose MovedBy(CarPose from, CarPose to)
    {
        double turn = this.Yaw - from.Yaw;
        double cos = Math.Cos(turn);
        double sin = Math.Sin(turn);
        double dx = to.X - from.X;
        double dy = to.Y - from.Y;
        return new CarPose(this.X + dx * cos - dy * sin, this.Y + dx * sin + dy * cos, CarFrames.WrapAngle(to.Yaw + turn));
    }
}

/// <summary>
/// A map pose that was not shown, against the pose it was compared with.
/// </summary>
public struct PoseRejection
{
    public double Time;
    public double Distance;
    public double DistanceLimit;

    /// <summary>
    /// Heading change and its limit (in radians).
    /// </summary>
    public double Turn;
    public double TurnLimit;

    /// <summary>
    /// Time since the last accepted pose (in seconds).
    /// </summary>
    public double Elapsed;
}

/// <summary>
/// Turns the car's pose messages into a smooth pose for the followed sim car: the map pose while
/// the car is localized and it is fresh, else odometry; interpolated between samples one sample
/// interval behind, so the shown pose passes through every accepted pose.
/// </summary>
/// <remarks>
/// Odometry has its own origin, so once a map pose was shown, odometry only moves the car on from
/// the last good map pose. A map pose the car could not have driven to, and that odometry does not
/// explain, is not shown until the car's poses agree with each other for ConfirmTime, which is
/// also how the car returns after it was carried elsewhere. When messages arrive late, the newest
/// pose is shown as Late. Wheel slip moves odometry too: when the lidar stopped fitting the map
/// first, the car goes on from the last pose where it fit, and stands there if the odometry moved
/// less than HoldDistance since, which may all be slip. After a longer way most of it was driven,
/// and standing would put the car farther off than the slip did.
/// </remarks>
public class CarPoseTracker
{
    #region Constants
    /// <summary>
    /// A source with no sample for this long (in seconds) is not used.
    /// </summary>
    public const double StaleAfter = 0.5;

    /// <summary>
    /// Late ends once the newest pose is this recent (in seconds).
    /// </summary>
    public const double LateEnd = 0.3;

    /// <summary>
    /// Map poses stopped, and are not late, when the odometry is this much newer (in seconds); both
    /// come over one connection.
    /// </summary>
    public const double MapGap = 0.3;

    /// <summary>
    /// Longest render delay (in seconds), for slow or bursty sources.
    /// </summary>
    public const double MaxDelay = 0.25;

    /// <summary>
    /// Render delay beyond 1.5 sample intervals and the longest recent arrival lag (in seconds).
    /// </summary>
    public const double DelayMargin = 0.02;

    /// <summary>
    /// Fastest growth of the render delay (seconds per second): too short a delay holds the car
    /// still until the next sample, so it grows fast, showing the car up to 5% slow meanwhile.
    /// </summary>
    public const double DelayGrowth = 0.05;

    /// <summary>
    /// Fastest shrink of the render delay (seconds per second): the car shows up to 1% fast.
    /// </summary>
    public const double DelayShrink = 0.01;

    /// <summary>
    /// Samples kept per source.
    /// </summary>
    public const int Capacity = 16;

    /// <summary>
    /// Time accepted poses and odometry are kept (in seconds), for returning to an earlier pose.
    /// </summary>
    public const double HistoryLength = 15;

    /// <summary>
    /// MaxSpeed before the car reports its own (in m/s).
    /// </summary>
    public const double DefaultMaxSpeed = 4;

    /// <summary>
    /// Fastest turn (in radians per second).
    /// </summary>
    public const double MaxTurnRate = 4;

    /// <summary>
    /// Correction accepted in one step beyond what the car can drive (in meters) and turn (in
    /// radians, 20 degrees).
    /// </summary>
    public const double JumpDistance = 0.3;
    public const double JumpTurn = 0.35;

    /// <summary>
    /// Time the car's poses must agree with each other before the car is shown there (in seconds).
    /// </summary>
    public const double ConfirmTime = 1;

    /// <summary>
    /// Most two agreeing poses may differ beyond the car's motion (in meters and radians).
    /// </summary>
    public const double ConfirmDistance = 0.1;
    public const double ConfirmTurn = 0.17;

    /// <summary>
    /// The car notices a wrong pose up to this long after it went wrong (in seconds).
    /// </summary>
    public const double LookBack = 2;

    /// <summary>
    /// Odometry motion since the lidar stopped fitting (in meters) up to which it may all be slip.
    /// </summary>
    public const double HoldDistance = 1;

    /// <summary>
    /// The car's own scan fit under LowFit for LowFitRun reports is a mismatch, over GoodFit ends it
    /// (the car's limits). One low report can be a bump that tilts the lidar.
    /// </summary>
    public const double LowFit = 0.5;
    public const double GoodFit = 0.65;
    public const int LowFitRun = 2;

    /// <summary>
    /// Fewest agreeing poses that confirm a new place.
    /// </summary>
    private const int minConfirmPoses = 5;
    #endregion

    #region Public Interface
    /// <summary>
    /// True while the car reports a map (mapping or localization mode).
    /// </summary>
    public bool IsMapAvailable
    {
        get
        {
            return this.isMapAvailable;
        }
        set
        {
            if (this.isMapAvailable && !value && this.history.Count > 0 && !this.isLost)
            {
                // The map stays on screen after the car's map service stops
                this.Lose(CarPoseDoubt.None, this.history[this.history.Count - 1].time);
            }
            this.isMapAvailable = value;
        }
    }

    /// <summary>
    /// The car's top speed (in m/s), raised by ReportSpeed.
    /// </summary>
    public double MaxSpeed { get; set; } = CarPoseTracker.DefaultMaxSpeed;

    /// <summary>
    /// The source of the last sampled pose.
    /// </summary>
    public CarPoseSource Source { get; private set; }

    /// <summary>
    /// The last sampled pose.
    /// </summary>
    public CarPose Shown { get { return this.last; } }

    /// <summary>
    /// True when the last sample came from an old pose: messages arrive late or stopped.
    /// </summary>
    public bool IsStale { get; private set; }

    /// <summary>
    /// Age of the newest pose at the last sample (in seconds), or NaN before any.
    /// </summary>
    public double Age { get; private set; } = double.NaN;

    /// <summary>
    /// Why the shown pose may be wrong, or None.
    /// </summary>
    public CarPoseDoubt Doubt
    {
        get
        {
            if (this.isLost && this.lostReason != CarPoseDoubt.None)
            {
                return this.lostReason;
            }
            if (this.IsAwaitingMap)
            {
                return CarPoseDoubt.NoMapPose;
            }
            if (this.IsStale)
            {
                return CarPoseDoubt.Late;
            }
            return this.fitLowRun >= CarPoseTracker.LowFitRun ? CarPoseDoubt.ScanMismatch : CarPoseDoubt.None;
        }
    }

    /// <summary>
    /// True while the car's map pose is not shown although one was before.
    /// </summary>
    public bool IsLost { get { return this.isLost || this.IsAwaitingMap; } }

    /// <summary>
    /// Counts the times the car was shown again away from where it stood.
    /// </summary>
    public int Relocations { get; private set; }

    /// <summary>
    /// Time of the newest map pose received, or NaN.
    /// </summary>
    public double NewestMapTime { get { return this.map.Count > 0 ? this.map[this.map.Count - 1].time : double.NaN; } }

    /// <summary>
    /// Called for every map pose of a localized car that is not shown.
    /// </summary>
    public Action<PoseRejection> OnRejected { get; set; }

    /// <param name="time">Time of the pose (in seconds, the caller's clock).</param>
    /// <param name="arrivedAt">When it arrived, same clock; the gap sets the render delay. NaN when
    /// the time is the arrival.</param>
    public void AddMapPose(double time, double x, double y, double yaw, double arrivedAt = double.NaN)
    {
        CarPose pose = new CarPose(x, y, yaw);
        if (!CarPoseTracker.Add(this.map, this.mapLags, time, pose, arrivedAt))
        {
            return;
        }
        if (this.isLost)
        {
            this.Recover(time, pose);
        }
        else if (!this.isLocalized)
        {
            this.Lose(CarPoseDoubt.NotLocalized, time);
        }
        else if (this.history.Count > 0 && !this.IsReachable(time, pose))
        {
            this.Lose(CarPoseDoubt.Jump, time);
            this.candidates.Add((time, pose));
        }
        else
        {
            this.Accept(time, pose);
        }
    }

    /// <param name="time">Time of the pose (in seconds, the caller's clock).</param>
    /// <param name="arrivedAt">When it arrived, same clock; NaN when the time is the arrival.</param>
    public void AddOdometry(double time, double x, double y, double yaw, double arrivedAt = double.NaN)
    {
        CarPose pose = new CarPose(x, y, yaw);
        if (CarPoseTracker.Add(this.odometry, this.odometryLags, time, pose, arrivedAt))
        {
            CarPoseTracker.Remember(this.odometryHistory, time, pose);
        }
    }

    /// <summary>
    /// Takes a measured speed (in m/s); the car can be faster than the top speed it reports.
    /// </summary>
    public void ReportSpeed(double speed)
    {
        if (Math.Abs(speed) > this.MaxSpeed)
        {
            this.MaxSpeed = Math.Max(this.MaxSpeed, Math.Min(Math.Abs(speed), CarPoseTracker.DefaultMaxSpeed));
        }
    }

    /// <summary>
    /// Sets whether the car reports that it is localized on its map.
    /// </summary>
    public void SetLocalized(bool value, double time)
    {
        if (value == this.isLocalized)
        {
            return;
        }
        this.isLocalized = value;
        this.candidates.Clear();
        if (!value && this.map.Count > 0)
        {
            this.Lose(CarPoseDoubt.NotLocalized, this.SentAt(time));
        }
    }

    /// <summary>
    /// Sets the car's own measure of how well its lidar fits the map (0 to 1), or null.
    /// </summary>
    public void SetScanFit(double? fit, double time)
    {
        if (!fit.HasValue || fit.Value >= CarPoseTracker.GoodFit)
        {
            this.fitLowRun = 0;
        }
        else if (fit.Value < CarPoseTracker.LowFit)
        {
            if (this.fitLowRun == 0)
            {
                this.fitLowSince = this.SentAt(time) - CarPoseTracker.LookBack;
            }
            this.fitLowRun++;
        }
        else if (this.fitLowRun < CarPoseTracker.LowFitRun)
        {
            this.fitLowRun = 0;
        }
    }

    /// <summary>
    /// Forgets the map poses for a new map, whose frame differs. The car stands where it was
    /// until the first pose on the new map.
    /// </summary>
    public void ResetMap()
    {
        this.isAwaitingMap = this.hasLast && (this.history.Count > 0 || this.isLost || this.isAwaitingMap);
        this.map.Clear();
        this.mapLags.Clear();
        this.accepted.Clear();
        this.acceptedLags.Clear();
        this.history.Clear();
        this.candidates.Clear();
        this.isLost = false;
        this.fitLowRun = 0;
    }

    /// <summary>
    /// The pose to show at a time. False before any pose arrived.
    /// </summary>
    /// <param name="now">The current time (in seconds, the same clock as the samples).</param>
    public bool TrySample(double now, out CarPose pose)
    {
        if (this.IsMapAvailable && !this.isLost && this.history.Count > 0 && !CarPoseTracker.IsFresh(this.accepted, now)
            && CarPoseTracker.IsFresh(this.odometry, now)
            && CarPoseTracker.Newest(this.odometry) - CarPoseTracker.Newest(this.accepted) > CarPoseTracker.MapGap)
        {
            this.Lose(CarPoseDoubt.NoMapPose, now);
        }

        if (this.IsAwaitingMap)
        {
            pose = this.last;
            this.Show(pose, CarPoseSource.Held, now, CarPoseTracker.Newest(this.odometry));
            return true;
        }
        if (this.isLost)
        {
            double newest = Math.Max(CarPoseTracker.Newest(this.map), CarPoseTracker.Newest(this.odometry));
            if (this.canCarry && this.odometry.Count > 0)
            {
                CarPose moved = this.Interpolated(this.odometry, this.odometryLags, now);
                pose = this.anchor.MovedBy(this.anchorOdometry, moved);
                this.Show(pose, CarPoseSource.Odometry, now, CarPoseTracker.Newest(this.odometry));
                return true;
            }
            pose = this.anchor;
            this.Show(pose, CarPoseSource.Held, now, newest);
            return true;
        }
        if (this.IsMapAvailable && this.accepted.Count > 0)
        {
            pose = this.Interpolated(this.accepted, this.acceptedLags, now);
            this.Show(pose, CarPoseSource.Map, now, CarPoseTracker.Newest(this.accepted));
            return true;
        }
        if (this.odometry.Count > 0)
        {
            pose = this.Interpolated(this.odometry, this.odometryLags, now);
            this.Show(pose, CarPoseSource.Odometry, now, CarPoseTracker.Newest(this.odometry));
            return true;
        }
        pose = this.last;
        return this.hasLast;
    }

    /// <summary>
    /// The car's own estimate of its pose at a past time, shown or not, without changing the
    /// tracker's state; for placing a sensor reading where the car was when it was taken.
    /// </summary>
    public bool TryPoseAt(double time, out CarPose pose)
    {
        pose = default;
        if (this.IsMapAvailable && this.map.Count > 0)
        {
            pose = CarPoseTracker.Interpolate(this.map, time);
            return true;
        }
        if (this.odometry.Count == 0 || this.IsAwaitingMap || (this.isLost && !this.canCarry))
        {
            return false;
        }
        pose = CarPoseTracker.Interpolate(this.odometry, time);
        if (this.isLost)
        {
            pose = this.anchor.MovedBy(this.anchorOdometry, pose);
        }
        return true;
    }

    /// <summary>
    /// The pose at a time between samples (sorted by time); held at the ends.
    /// </summary>
    public static CarPose Interpolate(IReadOnlyList<(double time, CarPose pose)> samples, double time)
    {
        if (time <= samples[0].time)
        {
            return samples[0].pose;
        }
        for (int i = 1; i < samples.Count; i++)
        {
            if (time <= samples[i].time)
            {
                (double t0, CarPose a) = samples[i - 1];
                (double t1, CarPose b) = samples[i];
                double f = t1 > t0 ? (time - t0) / (t1 - t0) : 1;
                double turn = CarFrames.WrapAngle(b.Yaw - a.Yaw);
                return new CarPose(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f, CarFrames.WrapAngle(a.Yaw + turn * f));
            }
        }
        return samples[samples.Count - 1].pose;
    }
    #endregion

    /// <summary>
    /// Map poses as received, and those shown.
    /// </summary>
    private readonly List<(double time, CarPose pose)> map = new List<(double time, CarPose pose)>();
    private readonly List<(double time, CarPose pose)> accepted = new List<(double time, CarPose pose)>();
    private readonly List<(double time, CarPose pose)> odometry = new List<(double time, CarPose pose)>();
    private readonly List<double> mapLags = new List<double>();
    private readonly List<double> acceptedLags = new List<double>();
    private readonly List<double> odometryLags = new List<double>();

    /// <summary>
    /// Accepted map poses and odometry over HistoryLength.
    /// </summary>
    private readonly List<(double time, CarPose pose)> history = new List<(double time, CarPose pose)>();
    private readonly List<(double time, CarPose pose)> odometryHistory = new List<(double time, CarPose pose)>();

    /// <summary>
    /// Agreeing map poses not shown yet.
    /// </summary>
    private readonly List<(double time, CarPose pose)> candidates = new List<(double time, CarPose pose)>();

    private bool isMapAvailable;
    private bool isLocalized = true;
    private bool isAwaitingMap;

    /// <summary>
    /// While lost: why, the last good map pose, the odometry at that time when known, and whether
    /// the car is shown moving on from it.
    /// </summary>
    private bool isLost;
    private CarPoseDoubt lostReason;
    private CarPose anchor;
    private CarPose anchorOdometry;
    private bool hasAnchorOdometry;
    private bool canCarry;

    private int fitLowRun;
    private double fitLowSince;

    private CarPose last;
    private bool hasLast;
    private double delay = double.NaN;
    private double lastSampleAt;

    private bool IsAwaitingMap { get { return this.isAwaitingMap && this.IsMapAvailable; } }

    /// <summary>
    /// When a message without a stamp was sent, by the newest stamped one: late messages of all
    /// topics arrive together.
    /// </summary>
    private double SentAt(double arrivedAt)
    {
        double newest = Math.Max(CarPoseTracker.Newest(this.map), CarPoseTracker.Newest(this.odometry));
        return double.IsNegativeInfinity(newest) ? arrivedAt : Math.Min(arrivedAt, newest);
    }

    /// <summary>
    /// Stops showing map poses and picks the pose to go on from.
    /// </summary>
    private void Lose(CarPoseDoubt reason, double time)
    {
        this.candidates.Clear();
        this.lostReason = reason;
        if (this.isLost)
        {
            return;
        }
        this.isLost = true;
        this.isAwaitingMap = false;
        if (this.history.Count == 0)
        {
            // Never localized on this map: the car's own estimate is all there is
            (double _, CarPose estimate) = this.map[this.map.Count - 1];
            this.anchor = estimate;
            this.hasAnchorOdometry = this.TryOdometryAt(time, out this.anchorOdometry);
            this.canCarry = this.hasAnchorOdometry;
            return;
        }
        double newest = this.history[this.history.Count - 1].time;
        double at = newest;
        if (this.fitLowRun > 0)
        {
            at = this.fitLowSince;
        }
        else if (reason == CarPoseDoubt.NotLocalized)
        {
            at = time - CarPoseTracker.LookBack;
        }
        at = Math.Max(this.history[0].time, Math.Min(newest, at));
        this.anchor = CarPoseTracker.Interpolate(this.history, at);
        this.hasAnchorOdometry = this.TryOdometryAt(at, out this.anchorOdometry);
        this.canCarry = this.hasAnchorOdometry;
        if (this.canCarry && this.fitLowRun > 0 && this.TryOdometryAt(time, out CarPose moved))
        {
            this.canCarry = this.anchorOdometry.DistanceTo(moved) > CarPoseTracker.HoldDistance;
        }
    }

    /// <summary>
    /// Weighs a map pose while lost: shown at once where the car is expected, else once the
    /// poses agree for ConfirmTime.
    /// </summary>
    private void Recover(double time, CarPose pose)
    {
        if (!this.isLocalized)
        {
            return;
        }
        if (this.lostReason == CarPoseDoubt.NoMapPose || this.lostReason == CarPoseDoubt.None)
        {
            if (this.history.Count > 0 && this.IsReachable(time, pose))
            {
                this.Accept(time, pose);
                return;
            }
            this.lostReason = CarPoseDoubt.Jump;
        }
        else
        {
            // Held or driven on since: one of the two is where the car should be
            CarPose expected = this.anchor;
            bool isExpected = CarPoseTracker.IsNear(this.anchor, pose);
            if (this.hasAnchorOdometry && this.TryOdometryAt(time, out CarPose moved))
            {
                expected = this.anchor.MovedBy(this.anchorOdometry, moved);
                isExpected |= CarPoseTracker.IsNear(expected, pose);
            }
            if (isExpected)
            {
                this.Accept(time, pose);
                return;
            }
            double turn = Math.Abs(CarFrames.WrapAngle(pose.Yaw - expected.Yaw));
            this.Reject(time, expected.DistanceTo(pose), CarPoseTracker.JumpDistance, turn, CarPoseTracker.JumpTurn);
        }

        if (this.candidates.Count > 0)
        {
            (double before, CarPose previous) = this.candidates[this.candidates.Count - 1];
            double elapsed = time - before;
            if (elapsed > CarPoseTracker.StaleAfter
                || previous.DistanceTo(pose) > this.MaxSpeed * elapsed + CarPoseTracker.ConfirmDistance
                || Math.Abs(CarFrames.WrapAngle(pose.Yaw - previous.Yaw)) > CarPoseTracker.MaxTurnRate * elapsed + CarPoseTracker.ConfirmTurn)
            {
                this.candidates.Clear();
            }
        }
        this.candidates.Add((time, pose));
        if (this.candidates.Count >= CarPoseTracker.minConfirmPoses && time - this.candidates[0].time >= CarPoseTracker.ConfirmTime)
        {
            this.Accept(time, pose);
        }
    }

    private void Accept(double time, CarPose pose)
    {
        if (this.isLost || this.isAwaitingMap)
        {
            // No slide from the old place, and no return to it
            this.accepted.Clear();
            this.acceptedLags.Clear();
            this.history.Clear();
            this.candidates.Clear();
            this.isLost = false;
            this.isAwaitingMap = false;
            if (this.hasLast && this.last.DistanceTo(pose) > CarPoseTracker.JumpDistance)
            {
                this.Relocations++;
            }
        }
        CarPoseTracker.Add(this.accepted, this.acceptedLags, time, pose, time + this.mapLags[this.mapLags.Count - 1]);
        CarPoseTracker.Remember(this.history, time, pose);
    }

    /// <summary>
    /// True when the car could have driven from the last accepted pose to this one, or did by its
    /// odometry; reports the pose otherwise.
    /// </summary>
    private bool IsReachable(double time, CarPose pose)
    {
        (double before, CarPose previous) = this.history[this.history.Count - 1];
        double elapsed = time - before;
        double distance = previous.DistanceTo(pose);
        double turn = Math.Abs(CarFrames.WrapAngle(pose.Yaw - previous.Yaw));
        double distanceLimit = this.MaxSpeed * elapsed + CarPoseTracker.JumpDistance;
        double turnLimit = CarPoseTracker.MaxTurnRate * elapsed + CarPoseTracker.JumpTurn;
        if (distance <= distanceLimit && turn <= turnLimit)
        {
            return true;
        }
        if (this.TryOdometryAt(before, out CarPose from) && this.TryOdometryAt(time, out CarPose to)
            && CarPoseTracker.IsNear(previous.MovedBy(from, to), pose))
        {
            return true;
        }
        this.Reject(time, distance, distanceLimit, turn, turnLimit);
        return false;
    }

    private static bool IsNear(CarPose expected, CarPose pose)
    {
        return expected.DistanceTo(pose) <= CarPoseTracker.JumpDistance
            && Math.Abs(CarFrames.WrapAngle(pose.Yaw - expected.Yaw)) <= CarPoseTracker.JumpTurn;
    }

    private void Reject(double time, double distance, double distanceLimit, double turn, double turnLimit)
    {
        this.OnRejected?.Invoke(new PoseRejection
        {
            Time = time,
            Distance = distance,
            DistanceLimit = distanceLimit,
            Turn = turn,
            TurnLimit = turnLimit,
            Elapsed = this.history.Count > 0 ? time - this.history[this.history.Count - 1].time : double.NaN,
        });
    }

    private void Show(CarPose pose, CarPoseSource source, double now, double newest)
    {
        this.last = pose;
        this.hasLast = true;
        this.Source = source;
        this.Age = double.IsNegativeInfinity(newest) ? double.NaN : Math.Max(0, now - newest);
        this.IsStale = !(this.Age <= (this.IsStale ? CarPoseTracker.LateEnd : CarPoseTracker.StaleAfter));
    }

    /// <summary>
    /// A source's pose enough behind the newest to cover one interval and the slowest recent arrival.
    /// </summary>
    private CarPose Interpolated(List<(double time, CarPose pose)> samples, List<double> lags, double now)
    {
        double lag = 0;
        foreach (double each in lags)
        {
            lag = Math.Max(lag, each);
        }
        double target = Math.Min(CarPoseTracker.MaxDelay, 1.5 * CarPoseTracker.MeanInterval(samples) + lag + CarPoseTracker.DelayMargin);
        if (double.IsNaN(this.delay))
        {
            this.delay = target;
        }
        else
        {
            double elapsed = Math.Max(0, now - this.lastSampleAt);
            this.delay += Math.Max(-CarPoseTracker.DelayShrink * elapsed, Math.Min(CarPoseTracker.DelayGrowth * elapsed, target - this.delay));
        }
        this.lastSampleAt = now;
        return CarPoseTracker.Interpolate(samples, now - this.delay);
    }

    /// <summary>
    /// The odometry at a time, held at the ends for up to StaleAfter.
    /// </summary>
    private bool TryOdometryAt(double time, out CarPose pose)
    {
        pose = default;
        int count = this.odometryHistory.Count;
        if (count == 0 || time < this.odometryHistory[0].time - CarPoseTracker.StaleAfter
            || time > this.odometryHistory[count - 1].time + CarPoseTracker.StaleAfter)
        {
            return false;
        }
        pose = CarPoseTracker.Interpolate(this.odometryHistory, time);
        return true;
    }

    /// <summary>
    /// Adds a sample; one older than the newest (reordered or repeated) is dropped.
    /// </summary>
    private static bool Add(List<(double time, CarPose pose)> samples, List<double> lags, double time, CarPose pose, double arrivedAt)
    {
        if (samples.Count > 0 && time <= samples[samples.Count - 1].time)
        {
            return false;
        }
        samples.Add((time, pose));
        lags.Add(double.IsNaN(arrivedAt) ? 0 : Math.Max(0, arrivedAt - time));
        if (samples.Count > CarPoseTracker.Capacity)
        {
            samples.RemoveAt(0);
            lags.RemoveAt(0);
        }
        return true;
    }

    private static void Remember(List<(double time, CarPose pose)> samples, double time, CarPose pose)
    {
        samples.Add((time, pose));
        while (time - samples[0].time > CarPoseTracker.HistoryLength)
        {
            samples.RemoveAt(0);
        }
    }

    /// <summary>
    /// Time of the newest sample, or negative infinity.
    /// </summary>
    private static double Newest(List<(double time, CarPose pose)> samples)
    {
        return samples.Count > 0 ? samples[samples.Count - 1].time : double.NegativeInfinity;
    }

    private static bool IsFresh(List<(double time, CarPose pose)> samples, double now)
    {
        return samples.Count > 0 && now - samples[samples.Count - 1].time <= CarPoseTracker.StaleAfter;
    }

    private static double MeanInterval(List<(double time, CarPose pose)> samples)
    {
        if (samples.Count < 2)
        {
            return 0;
        }
        return (samples[samples.Count - 1].time - samples[0].time) / (samples.Count - 1);
    }
}
