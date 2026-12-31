using System;
using System.Globalization;
using System.IO;
using System.Text;

/// <summary>
/// Writes what the car sent and what was shown to one CSV per connection, for finding out why the
/// shown car moved the way it did. Turned on with -racecarsim-link-log.
/// </summary>
/// <remarks>
/// One row per event; columns that do not apply are empty. The link keeps the newest message per
/// topic and the session reads it once a frame, so messages closer together than a frame are not
/// all logged.
/// </remarks>
public sealed class LinkLog : IDisposable
{
    #region Constants
    /// <summary>
    /// Folder under the data directory.
    /// </summary>
    public const string Folder = "Link logs";

    /// <summary>
    /// time and arrival are link time, car_time the car's clock (all in seconds); positions in
    /// meters, yaw in radians, speed in m/s for odometry and the command from -1 to 1 for drive.
    /// </summary>
    public const string Header = "event,time,arrival,car_time,x,y,yaw,speed,steer,sd_m,sd_deg,scan_fit,match,localized,source,doubt,detail";

    /// <summary>
    /// Time between shown rows (in seconds).
    /// </summary>
    public const double ShownInterval = 0.05;

    private const double flushInterval = 1;
    #endregion

    #region Public Interface
    public string Path { get; }

    /// <summary>
    /// Opens a log in a folder, named by the time and the car.
    /// </summary>
    public LinkLog(string folder, string car, DateTime now)
    {
        Directory.CreateDirectory(folder);
        this.Path = System.IO.Path.Combine(folder, $"{now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}_{car}.csv");
        this.writer = new StreamWriter(this.Path, false, new UTF8Encoding(false)) { NewLine = "\n" };
        this.writer.WriteLine(LinkLog.Header);
    }

    /// <summary>
    /// A map pose as received.
    /// </summary>
    public void MapPose(double time, double arrival, PoseStamped2D pose)
    {
        double[] covariance = pose.Covariance;
        bool hasSpread = covariance != null && covariance.Length == 36;
        this.Write("map", time, arrival, pose.Stamp, new CarPose(pose.X, pose.Y, pose.Yaw),
            spread: hasSpread ? Math.Sqrt(Math.Max(covariance[0], covariance[7])) : double.NaN,
            spreadDegrees: hasSpread ? Math.Sqrt(covariance[35]) * 180 / Math.PI : double.NaN);
    }

    public void Odometry(double time, double arrival, OdometryMsg odometry)
    {
        this.Write("odometry", time, arrival, odometry.Stamp, new CarPose(odometry.X, odometry.Y, odometry.Yaw), speed: odometry.LinearX);
    }

    public void Status(double time, AutonomyStatus status)
    {
        this.Write("status", time, time, spread: status.SpreadMeters ?? double.NaN, spreadDegrees: status.SpreadDegrees ?? double.NaN,
            fit: status.ScanFit ?? double.NaN, localized: status.Localized, detail: $"{status.Mode} {status.Map}".Trim());
    }

    /// <summary>
    /// A scan's match with the shown map at the car's own pose.
    /// </summary>
    public void Scan(double time, float match)
    {
        this.Write("scan", time, double.NaN, match: match);
    }

    public void Drive(double time, DriveCmd drive)
    {
        this.Write("drive", time, time, speed: drive.Speed, steer: drive.SteeringAngle);
    }

    /// <summary>
    /// What is on screen, at most every ShownInterval.
    /// </summary>
    public void Shown(double time, CarPoseTracker tracker)
    {
        if (time < this.nextShown || tracker.Source == CarPoseSource.None)
        {
            return;
        }
        this.nextShown = time + LinkLog.ShownInterval;
        this.Write("shown", time, double.NaN, pose: tracker.Shown, source: tracker.IsStale ? "stale" : tracker.Source.ToString().ToLowerInvariant(),
            doubt: tracker.Doubt.ToString(), detail: $"relocations {tracker.Relocations.ToString(CultureInfo.InvariantCulture)} age {LinkLog.Number(tracker.Age, "0.00")}");
    }

    public void Rejected(PoseRejection rejection)
    {
        this.Write("rejected", rejection.Time, double.NaN, detail:
            $"{LinkLog.Number(rejection.Distance, "0.000")} m of {LinkLog.Number(rejection.DistanceLimit, "0.000")}; "
            + $"{LinkLog.Number(rejection.Turn * 180 / Math.PI, "0.0")} deg of {LinkLog.Number(rejection.TurnLimit * 180 / Math.PI, "0.0")}; "
            + $"{LinkLog.Number(rejection.Elapsed, "0.000")} s since the last accepted pose");
    }

    /// <summary>
    /// A change of the link or the clock.
    /// </summary>
    public void Link(double time, string detail)
    {
        this.Write("link", time, double.NaN, detail: detail);
    }

    public void Dispose()
    {
        this.writer?.Dispose();
        this.writer = null;
    }
    #endregion

    private StreamWriter writer;
    private double nextShown = double.NegativeInfinity;
    private double nextFlush = double.NegativeInfinity;

    private void Write(string name, double time, double arrival, double carTime = double.NaN, CarPose? pose = null, double speed = double.NaN,
        double steer = double.NaN, double spread = double.NaN, double spreadDegrees = double.NaN, double fit = double.NaN,
        double match = double.NaN, bool? localized = null, string source = null, string doubt = null, string detail = null)
    {
        if (this.writer == null)
        {
            return;
        }
        this.writer.WriteLine(string.Join(",",
            name,
            LinkLog.Number(time, "0.0000"),
            LinkLog.Number(arrival, "0.0000"),
            LinkLog.Number(carTime, "0.0000"),
            LinkLog.Number(pose?.X ?? double.NaN, "0.0000"),
            LinkLog.Number(pose?.Y ?? double.NaN, "0.0000"),
            LinkLog.Number(pose?.Yaw ?? double.NaN, "0.0000"),
            LinkLog.Number(speed, "0.000"),
            LinkLog.Number(steer, "0.000"),
            LinkLog.Number(spread, "0.000"),
            LinkLog.Number(spreadDegrees, "0.00"),
            LinkLog.Number(fit, "0.000"),
            LinkLog.Number(match, "0.000"),
            localized.HasValue ? (localized.Value ? "1" : "0") : string.Empty,
            source ?? string.Empty,
            doubt ?? string.Empty,
            (detail ?? string.Empty).Replace(',', ' ').Replace('\n', ' ').Replace('\r', ' ')));
        if (!double.IsNaN(time) && time >= this.nextFlush)
        {
            this.nextFlush = time + LinkLog.flushInterval;
            this.writer.Flush();
        }
    }

    private static string Number(double value, string format)
    {
        return double.IsNaN(value) || double.IsInfinity(value) ? string.Empty : value.ToString(format, CultureInfo.InvariantCulture);
    }
}
