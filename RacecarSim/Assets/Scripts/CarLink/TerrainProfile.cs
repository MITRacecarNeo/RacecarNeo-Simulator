using System;
using System.Collections.Generic;

/// <summary>
/// A floor measured from a car's recording, by name: how hard that car stops on it. Saved as one
/// JSON file in a TerrainLibrary.
/// </summary>
public sealed class TerrainProfile
{
    #region Constants
    public const int CurrentFormat = 1;
    #endregion

    #region Public Interface
    public int Format = TerrainProfile.CurrentFormat;

    /// <summary>
    /// File name in the library, also the shown name.
    /// </summary>
    public string Name;

    /// <summary>
    /// Local time measured, ISO 8601.
    /// </summary>
    public string Created;

    /// <summary>
    /// The recording it was measured from and the car that made it.
    /// </summary>
    public string RecordingName;
    public string RecordingStart;
    public string CarHostname;

    /// <summary>
    /// TerrainSurface.ForwardStopDeceleration and ReverseStopDeceleration (in m/s^2), each the mean
    /// of its stops. A direction with too few stops has the other's value and a count of 0.
    /// </summary>
    public double ForwardStop;
    public double ReverseStop;
    public int ForwardStops;
    public int ReverseStops;

    /// <summary>
    /// Measures the floor of a recording. Null when it has too few straight stops.
    /// </summary>
    public static TerrainProfile Measure(PackageManifest manifest, CarRecording recording)
    {
        double scale = CarLinkFields.OptionalDouble(manifest.Source, "calibration.odometry_speed_scale") ?? 1;
        (List<double> forward, List<double> reverse) = TerrainEstimator.Stops(recording, scale);
        bool hasForward = forward.Count >= TerrainEstimator.MinStops;
        bool hasReverse = reverse.Count >= TerrainEstimator.MinStops;
        if (!hasForward && !hasReverse)
        {
            return null;
        }
        string surface = CarLinkFields.OptionalString(manifest.Source, "surface");
        double forwardStop = hasForward ? TerrainProfile.Mean(forward) : TerrainProfile.Mean(reverse);
        return new TerrainProfile
        {
            Name = string.IsNullOrWhiteSpace(surface) ? manifest.RecordingName : surface,
            RecordingName = manifest.RecordingName,
            RecordingStart = manifest.RecordingStart,
            CarHostname = manifest.CarHostname,
            ForwardStop = forwardStop,
            ReverseStop = hasReverse ? TerrainProfile.Mean(reverse) : forwardStop,
            ForwardStops = hasForward ? forward.Count : 0,
            ReverseStops = hasReverse ? reverse.Count : 0,
        };
    }

    /// <summary>
    /// Gives a ground this floor.
    /// </summary>
    public void Apply(TerrainSurface surface)
    {
        surface.ForwardStopDeceleration = (float)this.ForwardStop;
        surface.ReverseStopDeceleration = (float)this.ReverseStop;
    }

    public CarLinkValue ToValue()
    {
        return CarLinkValue.FromMap(new Dictionary<string, CarLinkValue>
        {
            { "format", CarLinkValue.FromLong(this.Format) },
            { "name", TerrainProfile.Text(this.Name) },
            { "created", TerrainProfile.Text(this.Created) },
            {
                "source", CarLinkValue.FromMap(new Dictionary<string, CarLinkValue>
                {
                    { "recording", TerrainProfile.Text(this.RecordingName) },
                    { "start", TerrainProfile.Text(this.RecordingStart) },
                    { "car_hostname", TerrainProfile.Text(this.CarHostname) },
                })
            },
            {
                "stop_deceleration_mps2", CarLinkValue.FromMap(new Dictionary<string, CarLinkValue>
                {
                    { "forward", CarLinkValue.FromDouble(this.ForwardStop) },
                    { "reverse", CarLinkValue.FromDouble(this.ReverseStop) },
                })
            },
            {
                "stops", CarLinkValue.FromMap(new Dictionary<string, CarLinkValue>
                {
                    { "forward", CarLinkValue.FromLong(this.ForwardStops) },
                    { "reverse", CarLinkValue.FromLong(this.ReverseStops) },
                })
            },
        });
    }

    /// <exception cref="CarLinkFormatException">A required field is missing or wrong, or the format is newer.</exception>
    public static TerrainProfile Parse(CarLinkValue value)
    {
        int format = CarLinkFields.Int(value, "format");
        if (format > TerrainProfile.CurrentFormat)
        {
            throw new CarLinkFormatException($"terrain profile format {format} is newer than this simulator");
        }
        TerrainProfile profile = new TerrainProfile
        {
            Format = format,
            Name = CarLinkFields.String(value, "name"),
            Created = CarLinkFields.OptionalString(value, "created"),
            RecordingName = CarLinkFields.OptionalString(value, "source.recording"),
            RecordingStart = CarLinkFields.OptionalString(value, "source.start"),
            CarHostname = CarLinkFields.OptionalString(value, "source.car_hostname"),
            ForwardStop = CarLinkFields.Double(value, "stop_deceleration_mps2.forward"),
            ReverseStop = CarLinkFields.Double(value, "stop_deceleration_mps2.reverse"),
            ForwardStops = CarLinkFields.OptionalInt(value, "stops.forward") ?? 0,
            ReverseStops = CarLinkFields.OptionalInt(value, "stops.reverse") ?? 0,
        };
        if (!(profile.ForwardStop > 0) || !(profile.ReverseStop > 0))
        {
            throw new CarLinkFormatException("field 'stop_deceleration_mps2': expected numbers above 0");
        }
        return profile;
    }
    #endregion

    private static double Mean(List<double> values)
    {
        double sum = 0;
        foreach (double value in values)
        {
            sum += value;
        }
        return sum / values.Count;
    }

    private static CarLinkValue Text(string value)
    {
        return value == null ? CarLinkValue.Null : CarLinkValue.FromString(value);
    }
}
