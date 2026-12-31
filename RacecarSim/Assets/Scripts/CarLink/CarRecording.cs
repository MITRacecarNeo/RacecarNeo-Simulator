using System;
using System.Collections.Generic;

/// <summary>
/// A recorded value and its time (in seconds since the epoch).
/// </summary>
public struct Timed<T>
{
    public double Time;
    public T Value;

    public Timed(double time, T value)
    {
        this.Time = time;
        this.Value = value;
    }
}

/// <summary>
/// One topic of a recording, read or not: its type and when each message was recorded (in seconds
/// since the epoch).
/// </summary>
public sealed class RecordedTopic
{
    public string Name;
    public string Type;
    public readonly List<double> Times = new List<double>();
}

/// <summary>
/// The topics of a car recording the simulator reads, decoded and in time order. A topic that was
/// not recorded, or not asked for, is an empty list.
/// </summary>
/// <remarks>
/// Times are the message's header stamp, or the time it was recorded for types without one.
/// </remarks>
public sealed class CarRecording
{
    #region Constants
    public const string PoseTopic = "/autonomy/pose";
    public const string StatusTopic = "/autonomy/status";
    public const string OdometryTopic = "/odom";
    public const string IntegratedOdometryTopic = "/odom/integrated";
    public const string DriveTopic = "/mux_out";
    public const string MotorTopic = "/motor";
    public const string EncoderTopic = "/encoder/speed";
    public const string VoltageTopic = "/battery/voltage";
    public const string CurrentTopic = "/battery/current";
    public const string ImuTopic = "/imu/fused";
    public const string RawImuTopic = "/imu/lsm9ds1/raw";
    public const string ScanTopic = "/scan";
    public const string MapTopic = "/map";
    public const string TransformTopic = "/tf";
    public const string StaticTransformTopic = "/tf_static";

    public const string MapFrame = "map";
    public const string OdometryFrame = "odom";
    public const string CarFrame = "base_link";
    #endregion

    #region Public Interface
    public readonly List<Timed<PoseStamped2D>> Poses = new List<Timed<PoseStamped2D>>();
    public readonly List<Timed<AutonomyStatus>> Status = new List<Timed<AutonomyStatus>>();
    public readonly List<Timed<OdometryMsg>> Odometry = new List<Timed<OdometryMsg>>();
    public readonly List<Timed<OdometryMsg>> IntegratedOdometry = new List<Timed<OdometryMsg>>();

    /// <summary>
    /// The command the car applied (speed and steering in [-1, 1], positive steering left).
    /// </summary>
    public readonly List<Timed<DriveCmd>> Drive = new List<Timed<DriveCmd>>();

    /// <summary>
    /// The command sent to the motor, after the car's speed limit and steering trim.
    /// </summary>
    public readonly List<Timed<DriveCmd>> Motor = new List<Timed<DriveCmd>>();

    /// <summary>
    /// Wheel encoder speed (in m/s).
    /// </summary>
    public readonly List<Timed<float>> EncoderSpeed = new List<Timed<float>>();

    public readonly List<Timed<float>> BatteryVoltage = new List<Timed<float>>();
    public readonly List<Timed<float>> BatteryCurrent = new List<Timed<float>>();
    public readonly List<Timed<ImuMsg>> Imu = new List<Timed<ImuMsg>>();
    public readonly List<Timed<ImuMsg>> RawImu = new List<Timed<ImuMsg>>();
    public readonly List<Timed<LaserScanMsg>> Scans = new List<Timed<LaserScanMsg>>();
    public readonly List<Timed<FrameTransform>> Transforms = new List<Timed<FrameTransform>>();
    public readonly List<FrameTransform> StaticTransforms = new List<FrameTransform>();

    /// <summary>
    /// The newest map in the recording, or null.
    /// </summary>
    public OccupancyGridMsg Map;

    /// <summary>
    /// Every topic in the recording by name, including those not read.
    /// </summary>
    public readonly SortedDictionary<string, RecordedTopic> Topics = new SortedDictionary<string, RecordedTopic>(StringComparer.Ordinal);

    /// <summary>
    /// True when the recording ended without being closed; everything before the cut is read.
    /// </summary>
    public bool IsTruncated;

    /// <summary>
    /// Topics asked for but not read, each with the reason.
    /// </summary>
    public readonly List<string> Skipped = new List<string>();

    /// <summary>
    /// The car's poses in the map frame: /autonomy/pose, else /tf through the odometry frame; empty
    /// when the car was never placed on a map.
    /// </summary>
    public List<Timed<CarPose>> MapPoses()
    {
        List<Timed<CarPose>> poses = new List<Timed<CarPose>>();
        foreach (Timed<PoseStamped2D> pose in this.Poses)
        {
            if (string.IsNullOrEmpty(pose.Value.FrameId) || pose.Value.FrameId.TrimStart('/') == CarRecording.MapFrame)
            {
                poses.Add(new Timed<CarPose>(pose.Time, new CarPose(pose.Value.X, pose.Value.Y, pose.Value.Yaw)));
            }
        }
        if (poses.Count > 0)
        {
            return poses;
        }

        List<Timed<CarPose>> corrections = this.Between(CarRecording.MapFrame, CarRecording.OdometryFrame);
        if (corrections.Count == 0)
        {
            return poses;
        }
        foreach (Timed<CarPose> odometry in this.Between(CarRecording.OdometryFrame, CarRecording.CarFrame))
        {
            // Localization corrects a few times a second; each correction holds until the next
            int at = CarRecording.IndexAt(corrections, odometry.Time);
            if (at >= 0)
            {
                poses.Add(new Timed<CarPose>(odometry.Time, CarRecording.Compose(corrections[at].Value, odometry.Value)));
            }
        }
        return poses;
    }

    /// <summary>
    /// The first map pose at which the car reported itself localized; the first of all when the
    /// recording has no localization state. Null when there is none.
    /// </summary>
    public CarPose? FirstLocalizedPose(List<Timed<CarPose>> mapPoses)
    {
        foreach (Timed<CarPose> pose in mapPoses)
        {
            if (this.Status.Count == 0)
            {
                return pose.Value;
            }
            int at = CarRecording.IndexAt(this.Status, pose.Time);
            if (at >= 0 && this.Status[at].Value.Localized != false && this.Status[at].Value.Mode != "off")
            {
                return pose.Value;
            }
        }
        return null;
    }

    /// <summary>
    /// Index of the newest sample at or before a time; -1 when every sample is later.
    /// </summary>
    public static int IndexAt<T>(List<Timed<T>> samples, double time)
    {
        int low = 0;
        int high = samples.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (samples[middle].Time <= time)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        return low - 1;
    }

    /// <summary>
    /// A pose given in a frame, moved to that frame's parent.
    /// </summary>
    public static CarPose Compose(CarPose frame, CarPose pose)
    {
        double cos = Math.Cos(frame.Yaw);
        double sin = Math.Sin(frame.Yaw);
        double yaw = frame.Yaw + pose.Yaw;
        return new CarPose(
            frame.X + cos * pose.X - sin * pose.Y,
            frame.Y + sin * pose.X + cos * pose.Y,
            Math.Atan2(Math.Sin(yaw), Math.Cos(yaw)));
    }

    /// <summary>
    /// Notes that a message was recorded.
    /// </summary>
    public void Count(McapMessage message)
    {
        if (!this.Topics.TryGetValue(message.Channel.Topic, out RecordedTopic topic))
        {
            topic = new RecordedTopic { Name = message.Channel.Topic, Type = message.Channel.Type };
            this.Topics[topic.Name] = topic;
        }
        topic.Times.Add(message.LogTime);
    }

    /// <summary>
    /// Decodes one message into its topic's list.
    /// </summary>
    /// <exception cref="CarLinkFormatException">The message does not decode.</exception>
    public void Add(McapMessage message)
    {
        CdrReader cdr = new CdrReader(message.Buffer, message.Offset, message.Length);
        double logged = message.LogTime;
        switch (message.Channel.Topic)
        {
            case CarRecording.PoseTopic:
                PoseStamped2D pose = CdrMessages.Pose(cdr);
                this.Poses.Add(new Timed<PoseStamped2D>(CarRecording.TimeOf(pose.Stamp, logged), pose));
                break;
            case CarRecording.StatusTopic:
                this.Status.Add(new Timed<AutonomyStatus>(logged, CdrMessages.Status(cdr)));
                break;
            case CarRecording.OdometryTopic:
            case CarRecording.IntegratedOdometryTopic:
                OdometryMsg odometry = CdrMessages.Odometry(cdr);
                (message.Channel.Topic == CarRecording.OdometryTopic ? this.Odometry : this.IntegratedOdometry)
                    .Add(new Timed<OdometryMsg>(CarRecording.TimeOf(odometry.Stamp, logged), odometry));
                break;
            case CarRecording.DriveTopic:
            case CarRecording.MotorTopic:
                DriveCmd drive = CdrMessages.Drive(cdr);
                (message.Channel.Topic == CarRecording.DriveTopic ? this.Drive : this.Motor)
                    .Add(new Timed<DriveCmd>(CarRecording.TimeOf(drive.Stamp, logged), drive));
                break;
            case CarRecording.EncoderTopic:
                this.EncoderSpeed.Add(new Timed<float>(logged, CdrMessages.Float32(cdr)));
                break;
            case CarRecording.VoltageTopic:
                this.BatteryVoltage.Add(new Timed<float>(logged, CdrMessages.Float32(cdr)));
                break;
            case CarRecording.CurrentTopic:
                this.BatteryCurrent.Add(new Timed<float>(logged, CdrMessages.Float32(cdr)));
                break;
            case CarRecording.ImuTopic:
            case CarRecording.RawImuTopic:
                ImuMsg imu = CdrMessages.Imu(cdr);
                (message.Channel.Topic == CarRecording.ImuTopic ? this.Imu : this.RawImu)
                    .Add(new Timed<ImuMsg>(CarRecording.TimeOf(imu.Stamp, logged), imu));
                break;
            case CarRecording.ScanTopic:
                LaserScanMsg scan = CdrMessages.Scan(cdr);
                this.Scans.Add(new Timed<LaserScanMsg>(CarRecording.TimeOf(scan.Stamp, logged), scan));
                break;
            case CarRecording.MapTopic:
                this.Map = CdrMessages.Grid(cdr);
                break;
            case CarRecording.TransformTopic:
                foreach (FrameTransform transform in CdrMessages.Transforms(cdr))
                {
                    this.Transforms.Add(new Timed<FrameTransform>(CarRecording.TimeOf(transform.Stamp, logged), transform));
                }
                break;
            case CarRecording.StaticTransformTopic:
                this.StaticTransforms.AddRange(CdrMessages.Transforms(cdr));
                break;
        }
    }

    /// <summary>
    /// The ROS type each topic is read as; topics not listed are not read.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> TopicTypes = new Dictionary<string, string>
    {
        { CarRecording.PoseTopic, "geometry_msgs/msg/PoseWithCovarianceStamped" },
        { CarRecording.StatusTopic, "diagnostic_msgs/msg/DiagnosticStatus" },
        { CarRecording.OdometryTopic, "nav_msgs/msg/Odometry" },
        { CarRecording.IntegratedOdometryTopic, "nav_msgs/msg/Odometry" },
        { CarRecording.DriveTopic, "ackermann_msgs/msg/AckermannDriveStamped" },
        { CarRecording.MotorTopic, "ackermann_msgs/msg/AckermannDriveStamped" },
        { CarRecording.EncoderTopic, "std_msgs/msg/Float32" },
        { CarRecording.VoltageTopic, "std_msgs/msg/Float32" },
        { CarRecording.CurrentTopic, "std_msgs/msg/Float32" },
        { CarRecording.ImuTopic, "sensor_msgs/msg/Imu" },
        { CarRecording.RawImuTopic, "sensor_msgs/msg/Imu" },
        { CarRecording.ScanTopic, "sensor_msgs/msg/LaserScan" },
        { CarRecording.MapTopic, "nav_msgs/msg/OccupancyGrid" },
        { CarRecording.TransformTopic, "tf2_msgs/msg/TFMessage" },
        { CarRecording.StaticTransformTopic, "tf2_msgs/msg/TFMessage" },
    };

    /// <summary>
    /// Puts every list in time order; publishers stamp messages before the recorder orders them.
    /// </summary>
    public void Sort()
    {
        CarRecording.Sort(this.Poses);
        CarRecording.Sort(this.Status);
        CarRecording.Sort(this.Odometry);
        CarRecording.Sort(this.IntegratedOdometry);
        CarRecording.Sort(this.Drive);
        CarRecording.Sort(this.Motor);
        CarRecording.Sort(this.EncoderSpeed);
        CarRecording.Sort(this.BatteryVoltage);
        CarRecording.Sort(this.BatteryCurrent);
        CarRecording.Sort(this.Imu);
        CarRecording.Sort(this.RawImu);
        CarRecording.Sort(this.Scans);
        CarRecording.Sort(this.Transforms);
    }
    #endregion

    private static double TimeOf(double stamp, double logged)
    {
        return stamp > 0 ? stamp : logged;
    }

    private static void Sort<T>(List<Timed<T>> samples)
    {
        for (int i = 1; i < samples.Count; i++)
        {
            if (samples[i].Time < samples[i - 1].Time)
            {
                samples.Sort((a, b) => a.Time.CompareTo(b.Time));
                return;
            }
        }
    }

    /// <summary>
    /// The poses of a child frame in its parent over the recording; a static transform holds from
    /// the start.
    /// </summary>
    private List<Timed<CarPose>> Between(string parent, string child)
    {
        List<Timed<CarPose>> poses = new List<Timed<CarPose>>();
        foreach (FrameTransform transform in this.StaticTransforms)
        {
            if (transform.Parent == parent && transform.Child == child)
            {
                poses.Add(new Timed<CarPose>(double.NegativeInfinity, transform.Pose));
            }
        }
        foreach (Timed<FrameTransform> transform in this.Transforms)
        {
            if (transform.Value.Parent == parent && transform.Value.Child == child)
            {
                poses.Add(new Timed<CarPose>(transform.Time, transform.Value.Pose));
            }
        }
        return poses;
    }
}
