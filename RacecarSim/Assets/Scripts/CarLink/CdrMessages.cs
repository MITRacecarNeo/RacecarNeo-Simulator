using System;
using UnityEngine;

/// <summary>
/// Decodes recorded ROS 2 messages (CDR) into the car link's message types.
/// </summary>
public static class CdrMessages
{
    public static PoseStamped2D Pose(CdrReader cdr)
    {
        PoseStamped2D pose = new PoseStamped2D { Stamp = cdr.Stamp(), FrameId = cdr.String() };
        pose.X = cdr.Double();
        pose.Y = cdr.Double();
        cdr.Double();
        pose.Yaw = cdr.Yaw();
        pose.Covariance = cdr.Doubles(36);
        return pose;
    }

    public static OdometryMsg Odometry(CdrReader cdr)
    {
        OdometryMsg odometry = new OdometryMsg { Stamp = cdr.Stamp(), FrameId = cdr.String(), ChildFrameId = cdr.String() };
        odometry.X = cdr.Double();
        odometry.Y = cdr.Double();
        cdr.Double();
        odometry.Yaw = cdr.Yaw();
        cdr.Doubles(36);
        double[] twist = cdr.Doubles(6);
        odometry.LinearX = twist[0];
        odometry.LinearY = twist[1];
        odometry.AngularZ = twist[5];
        return odometry;
    }

    public static ImuMsg Imu(CdrReader cdr)
    {
        ImuMsg imu = new ImuMsg { Stamp = cdr.Stamp(), FrameId = cdr.String() };
        double[] q = cdr.Doubles(4);
        double[] covariance = cdr.Doubles(9);
        // A covariance of -1 marks an IMU without orientation
        double norm = q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3];
        if (covariance[0] != -1 && norm > 0.5)
        {
            imu.Roll = Math.Atan2(2 * (q[3] * q[0] + q[1] * q[2]) / norm, 1 - 2 * (q[0] * q[0] + q[1] * q[1]) / norm);
            imu.Pitch = Math.Asin(Math.Max(-1, Math.Min(1, 2 * (q[3] * q[1] - q[2] * q[0]) / norm)));
        }
        double[] rate = cdr.Doubles(3);
        cdr.Doubles(9);
        double[] acceleration = cdr.Doubles(3);
        imu.AngularVelocity = new Vector3((float)rate[0], (float)rate[1], (float)rate[2]);
        imu.LinearAcceleration = new Vector3((float)acceleration[0], (float)acceleration[1], (float)acceleration[2]);
        return imu;
    }

    public static LaserScanMsg Scan(CdrReader cdr)
    {
        return new LaserScanMsg
        {
            Stamp = cdr.Stamp(),
            FrameId = cdr.String(),
            AngleMin = cdr.Float(),
            AngleMax = cdr.Float(),
            AngleIncrement = cdr.Float(),
            TimeIncrement = cdr.Float(),
            ScanTime = cdr.Float(),
            RangeMin = cdr.Float(),
            RangeMax = cdr.Float(),
            Ranges = cdr.FloatSequence(),
            Intensities = cdr.FloatSequence(),
        };
    }

    public static OccupancyGridMsg Grid(CdrReader cdr)
    {
        OccupancyGridMsg grid = new OccupancyGridMsg { Stamp = cdr.Stamp(), FrameId = cdr.String() };
        cdr.Stamp();
        grid.Resolution = cdr.Float();
        uint width = cdr.UInt32();
        uint height = cdr.UInt32();
        grid.OriginX = cdr.Double();
        grid.OriginY = cdr.Double();
        cdr.Double();
        grid.OriginYaw = cdr.Yaw();
        grid.Data = cdr.SByteSequence();
        if ((ulong)width * height != (ulong)grid.Data.Length)
        {
            throw new CarLinkFormatException($"grid {width} x {height} does not match {grid.Data.Length} cells");
        }
        if (!(grid.Resolution > 0))
        {
            throw new CarLinkFormatException($"grid resolution {grid.Resolution} is not positive");
        }
        grid.Width = (int)width;
        grid.Height = (int)height;
        return grid;
    }

    public static DriveCmd Drive(CdrReader cdr)
    {
        DriveCmd command = new DriveCmd { Stamp = cdr.Stamp(), FrameId = cdr.String(), SteeringAngle = cdr.Float() };
        // Steering angle velocity
        cdr.Float();
        command.Speed = cdr.Float();
        return command;
    }

    public static float Float32(CdrReader cdr)
    {
        return cdr.Float();
    }

    public static AutonomyStatus Status(CdrReader cdr)
    {
        AutonomyStatus status = new AutonomyStatus { Level = cdr.Byte() };
        // Status name
        cdr.String();
        status.Message = cdr.String();
        // Hardware id
        cdr.String();
        int count = cdr.Count(8);
        for (int i = 0; i < count; i++)
        {
            string key = cdr.String();
            status.Values[key] = cdr.String();
        }
        status.ReadValues();
        return status;
    }

    /// <summary>
    /// The transforms of a TFMessage, flattened to the floor plane.
    /// </summary>
    public static FrameTransform[] Transforms(CdrReader cdr)
    {
        FrameTransform[] transforms = new FrameTransform[cdr.Count(8)];
        for (int i = 0; i < transforms.Length; i++)
        {
            transforms[i].Stamp = cdr.Stamp();
            transforms[i].Parent = cdr.String().TrimStart('/');
            transforms[i].Child = cdr.String().TrimStart('/');
            double x = cdr.Double();
            double y = cdr.Double();
            cdr.Double();
            transforms[i].Pose = new CarPose(x, y, cdr.Yaw());
        }
        return transforms;
    }
}

/// <summary>
/// The pose of a child frame in its parent on the floor plane, from /tf or /tf_static.
/// </summary>
public struct FrameTransform
{
    public double Stamp;
    public string Parent;
    public string Child;
    public CarPose Pose;
}
