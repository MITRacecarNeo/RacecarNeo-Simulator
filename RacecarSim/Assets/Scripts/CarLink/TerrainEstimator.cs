using System;
using System.Collections.Generic;

/// <summary>
/// Measures how hard a car stops on the floor of a recording: its straight stops, from the moment
/// the motor command goes to 0 until the wheels stand still.
/// </summary>
/// <remarks>
/// A stop has a constant part, the motor brake and the floor together, and a part that grows with
/// speed, taken as the simulated car's wheel damping (Drive.StopDamping). Only the constant part is
/// measured, so stops from different speeds agree. Stops in a turn are left out: the turned
/// wheels slow the car as well.
/// </remarks>
public static class TerrainEstimator
{
    #region Constants
    /// <summary>
    /// Fewest stops in one direction that give a value.
    /// </summary>
    public const int MinStops = 2;

    /// <summary>
    /// Slowest speed a measured stop starts at (in m/s); slower ones are too short.
    /// </summary>
    private const double minSpeed = 0.4;

    /// <summary>
    /// Speed (in m/s) under which the wheels count as standing.
    /// </summary>
    private const double standingSpeed = 0.05;

    /// <summary>
    /// How long the wheels stay under standingSpeed at the end of a stop (in seconds).
    /// </summary>
    private const double standingTime = 0.05;

    /// <summary>
    /// The longest a stop takes (in seconds).
    /// </summary>
    private const double maxStopTime = 3;

    /// <summary>
    /// How long the car was driving before the stop (in seconds).
    /// </summary>
    private const double minDriveTime = 0.4;

    /// <summary>
    /// Time before the stop over which its first speed is read (in seconds).
    /// </summary>
    private const double startWindow = 0.06;

    /// <summary>
    /// Half the window of the median that removes single wrong encoder samples (in seconds).
    /// </summary>
    private const double medianHalfWindow = 0.0275;

    /// <summary>
    /// Largest steering command, 0 to 1, of a straight stop; a car's steering trim is below it.
    /// </summary>
    private const double maxSteering = 0.15;

    /// <summary>
    /// Motor commands under this count as 0.
    /// </summary>
    private const double minCommand = 1e-3;
    #endregion

    #region Public Interface
    /// <summary>
    /// The topics Estimate reads.
    /// </summary>
    public static readonly string[] Topics = { CarRecording.MotorTopic, CarRecording.DriveTopic, CarRecording.EncoderTopic };

    /// <summary>
    /// The constant part of the deceleration of every straight stop in a recording (in m/s^2),
    /// those rolling forward and those rolling backward.
    /// </summary>
    /// <param name="speedScale">The car's calibration of its encoder speed.</param>
    public static (List<double> Forward, List<double> Reverse) Stops(CarRecording recording, double speedScale)
    {
        List<double> forward = new List<double>();
        List<double> reverse = new List<double>();
        // What the motor was told, else the command before the car's own speed limit
        List<Timed<DriveCmd>> commands = recording.Motor.Count > 0 ? recording.Motor : recording.Drive;
        List<Timed<float>> speeds = recording.EncoderSpeed;
        int driving = -1;
        for (int i = 0; i < commands.Count; i++)
        {
            bool isDriving = Math.Abs(commands[i].Value.Speed) > TerrainEstimator.minCommand;
            if (isDriving)
            {
                driving = driving < 0 ? i : driving;
                continue;
            }
            if (driving >= 0 && commands[i].Time - commands[driving].Time >= TerrainEstimator.minDriveTime)
            {
                double end = TerrainEstimator.NextDrive(commands, i);
                if (TerrainEstimator.IsStraight(commands, commands[i].Time - TerrainEstimator.minDriveTime, end)
                    && TerrainEstimator.Stop(speeds, commands[i].Time, end, speedScale) is (double speed, double distance))
                {
                    (speed > 0 ? forward : reverse).Add(TerrainEstimator.ConstantDeceleration(Math.Abs(speed), distance));
                }
            }
            driving = -1;
        }
        return (forward, reverse);
    }

    /// <summary>
    /// The constant deceleration (in m/s^2) that, with the wheel damping, stops a car from a speed
    /// (in m/s) in a distance (in m).
    /// </summary>
    public static double ConstantDeceleration(double speed, double distance)
    {
        double low = 1e-3;
        double high = speed * speed / (2 * distance);
        for (int i = 0; i < 60; i++)
        {
            double middle = (low + high) / 2;
            if (TerrainEstimator.StopDistance(speed, middle) > distance)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }
        return high;
    }

    /// <summary>
    /// The distance (in m) a car rolls from a speed (in m/s) with a constant deceleration (in
    /// m/s^2) and the wheel damping.
    /// </summary>
    public static double StopDistance(double speed, double deceleration)
    {
        const double damping = Drive.StopDamping;
        return speed / damping - deceleration / (damping * damping) * Math.Log(1 + damping * speed / deceleration);
    }
    #endregion

    /// <summary>
    /// When the car is told to drive again; no later than maxStopTime.
    /// </summary>
    private static double NextDrive(List<Timed<DriveCmd>> commands, int stop)
    {
        double limit = commands[stop].Time + TerrainEstimator.maxStopTime;
        for (int i = stop; i < commands.Count && commands[i].Time < limit; i++)
        {
            if (Math.Abs(commands[i].Value.Speed) > TerrainEstimator.minCommand)
            {
                return commands[i].Time;
            }
        }
        return limit;
    }

    private static bool IsStraight(List<Timed<DriveCmd>> commands, double from, double to)
    {
        for (int i = Math.Max(0, CarRecording.IndexAt(commands, from)); i < commands.Count && commands[i].Time < to; i++)
        {
            if (Math.Abs(commands[i].Value.SteeringAngle) > TerrainEstimator.maxSteering)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// The speed a stop began at and the distance the wheels rolled; null when it was too slow, or
    /// the car did not stand still before it drove again.
    /// </summary>
    private static (double Speed, double Distance)? Stop(List<Timed<float>> speeds, double start, double end, double scale)
    {
        int first = CarRecording.IndexAt(speeds, start);
        if (first < 0)
        {
            return null;
        }
        double began = TerrainEstimator.Median(speeds, start - TerrainEstimator.startWindow, start) * scale;
        if (!(Math.Abs(began) >= TerrainEstimator.minSpeed))
        {
            return null;
        }
        double distance = 0;
        double lastTime = start;
        double lastSpeed = Math.Abs(began);
        double standingSince = double.NaN;
        double standingDistance = 0;
        for (int i = first + 1; i < speeds.Count && speeds[i].Time < end; i++)
        {
            double time = speeds[i].Time;
            double speed = Math.Abs(TerrainEstimator.Median(speeds, time - TerrainEstimator.medianHalfWindow, time + TerrainEstimator.medianHalfWindow)) * scale;
            distance += (speed + lastSpeed) / 2 * (time - lastTime);
            lastTime = time;
            lastSpeed = speed;
            if (speed >= TerrainEstimator.standingSpeed)
            {
                standingSince = double.NaN;
            }
            else if (double.IsNaN(standingSince))
            {
                standingSince = time;
                standingDistance = distance;
            }
            else if (time - standingSince >= TerrainEstimator.standingTime)
            {
                return standingDistance > 0 ? (began, standingDistance) : ((double, double)?)null;
            }
        }
        return null;
    }

    private static double Median(List<Timed<float>> samples, double from, double to)
    {
        List<float> window = new List<float>();
        for (int i = CarRecording.IndexAt(samples, to); i >= 0 && samples[i].Time >= from; i--)
        {
            window.Add(samples[i].Value);
        }
        if (window.Count == 0)
        {
            return double.NaN;
        }
        window.Sort();
        int middle = window.Count / 2;
        return window.Count % 2 == 1 ? window[middle] : (window[middle - 1] + window[middle]) / 2;
    }
}
