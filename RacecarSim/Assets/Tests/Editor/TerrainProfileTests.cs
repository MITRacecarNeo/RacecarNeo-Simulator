using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

/// <summary>
/// The floor measured from a recording's stops (TerrainEstimator, TerrainProfile), and the profiles
/// kept on this computer (TerrainLibrary).
/// </summary>
public class TerrainProfileTests
{
    private const double start = 1796823512;
    private const double encoderRate = 200;
    private const double commandRate = 50;

    private string folder;

    [SetUp]
    public void SetUp()
    {
        this.folder = Path.Combine(Path.GetTempPath(), "racecarsim-terrain-" + Guid.NewGuid().ToString("N"));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this.folder))
        {
            Directory.Delete(this.folder, true);
        }
    }

    [Test]
    public void ConstantDeceleration_InvertsStopDistance([Values(0.5, 1.0, 3.0)] double speed, [Values(0.3, 0.9, 4.0)] double deceleration)
    {
        double distance = TerrainEstimator.StopDistance(speed, deceleration);
        Assert.AreEqual(deceleration, TerrainEstimator.ConstantDeceleration(speed, distance), 1e-6);
    }

    /// <summary>
    /// Stops from several speeds, each direction with its own deceleration, are measured within 3%,
    /// with single wrong encoder samples and the car's speed calibration.
    /// </summary>
    [Test]
    public void Measure_FindsBothDirections()
    {
        const double scale = 0.93;
        Recorder recorder = new Recorder(scale) { HasWrongSamples = true };
        foreach (double speed in new[] { 0.6, -0.7, 1.0, -1.1 })
        {
            recorder.DriveAndStop(speed, speed > 0 ? 1.0 : 0.7);
        }
        TerrainProfile profile = TerrainProfile.Measure(TerrainProfileTests.Manifest("carpet", scale), recorder.Recording);
        Assert.AreEqual("carpet", profile.Name);
        Assert.AreEqual(1.0, profile.ForwardStop, 0.03);
        Assert.AreEqual(0.7, profile.ReverseStop, 0.03 * 0.7);
        Assert.AreEqual(2, profile.ForwardStops);
        Assert.AreEqual(2, profile.ReverseStops);
    }

    [Test]
    public void Measure_LeavesOutTurnsSlowStopsAndStopsCutShort()
    {
        Recorder recorder = new Recorder(1);
        recorder.DriveAndStop(0.8, 1.0);
        recorder.DriveAndStop(0.8, 1.0);
        recorder.DriveAndStop(0.8, 3.0, steering: 1);
        recorder.DriveAndStop(0.3, 3.0);
        recorder.DriveAndStop(0.8, 1.0, rest: 0.2);
        recorder.DriveAndStop(0.3, 1.0);
        TerrainProfile profile = TerrainProfile.Measure(TerrainProfileTests.Manifest(null, null), recorder.Recording);
        Assert.AreEqual("drive", profile.Name, "the recording's name without a surface");
        Assert.AreEqual(2, profile.ForwardStops);
        Assert.AreEqual(1.0, profile.ForwardStop, 0.03);
        Assert.AreEqual(0, profile.ReverseStops);
        Assert.AreEqual(profile.ForwardStop, profile.ReverseStop, "the other direction's value");
    }

    [Test]
    public void Measure_TooFewStops_GivesNothing()
    {
        Recorder recorder = new Recorder(1);
        recorder.DriveAndStop(0.8, 1.0);
        recorder.DriveAndStop(-0.8, 1.0);
        Assert.IsNull(TerrainProfile.Measure(TerrainProfileTests.Manifest("carpet", 1), recorder.Recording));
        Assert.IsNull(TerrainProfile.Measure(TerrainProfileTests.Manifest("carpet", 1), new CarRecording()));
    }

    [Test]
    public void Measure_WithoutMotorCommands_UsesTheDriveCommands()
    {
        Recorder recorder = new Recorder(1);
        recorder.DriveAndStop(0.8, 1.0);
        recorder.DriveAndStop(0.9, 1.0);
        recorder.Recording.Drive.AddRange(recorder.Recording.Motor);
        recorder.Recording.Motor.Clear();
        Assert.AreEqual(2, TerrainProfile.Measure(TerrainProfileTests.Manifest("carpet", 1), recorder.Recording).ForwardStops);
    }

    [Test]
    public void Library_KeepsOneProfilePerRecordingAndNeverOverwrites()
    {
        TerrainLibrary library = new TerrainLibrary(this.folder);
        CollectionAssert.IsEmpty(library.List());
        TerrainProfile carpet = library.Save(TerrainProfileTests.Profile("wood: floor", "first"));
        Assert.AreEqual("wood_ floor", carpet.Name);
        Assert.AreEqual("wood_ floor_2", library.Save(TerrainProfileTests.Profile("wood: floor", "second")).Name);
        Assert.AreEqual("wood_ floor", library.Save(TerrainProfileTests.Profile("wood: floor", "first")).Name, "measured before");
        CollectionAssert.AreEqual(new[] { "wood_ floor", "wood_ floor_2" }, library.List().Select(each => each.Name));

        TerrainProfile read = library.Find("wood_ floor");
        Assert.AreEqual(0.91, read.ForwardStop);
        Assert.AreEqual(0.62, read.ReverseStop);
        Assert.AreEqual(3, read.ForwardStops);
        Assert.AreEqual("racecar-neo-7", read.CarHostname);
        Assert.IsNull(library.Find("gone"));
        Assert.IsNull(library.Find(null));
    }

    [Test]
    public void Library_SkipsFilesThatDoNotRead()
    {
        TerrainLibrary library = new TerrainLibrary(this.folder);
        library.Save(TerrainProfileTests.Profile("carpet", "first"));
        File.WriteAllText(Path.Combine(this.folder, "broken.json"), "{");
        File.WriteAllText(Path.Combine(this.folder, "newer.json"), "{\"format\": 99, \"name\": \"newer\"}");
        UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning, new System.Text.RegularExpressions.Regex("skipped broken.json"));
        UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning, new System.Text.RegularExpressions.Regex("skipped newer.json"));
        CollectionAssert.AreEqual(new[] { "carpet" }, library.List().Select(each => each.Name));
    }

    private static TerrainProfile Profile(string name, string recording)
    {
        return new TerrainProfile
        {
            Name = name,
            RecordingName = recording,
            RecordingStart = "2026-12-09T13:38:32Z",
            CarHostname = "racecar-neo-7",
            ForwardStop = 0.91,
            ReverseStop = 0.62,
            ForwardStops = 3,
            ReverseStops = 5,
        };
    }

    private static PackageManifest Manifest(string surface, double? scale)
    {
        Dictionary<string, CarLinkValue> calibration = new Dictionary<string, CarLinkValue>
        {
            { "odometry_speed_scale", scale is double value ? CarLinkValue.FromDouble(value) : CarLinkValue.Null },
        };
        return new PackageManifest
        {
            RecordingName = "drive",
            RecordingStart = "2026-12-09T13:38:32Z",
            CarHostname = "racecar-neo-7",
            Source = CarLinkValue.FromMap(new Dictionary<string, CarLinkValue>
            {
                { "calibration", CarLinkValue.FromMap(calibration) },
                { "surface", surface == null ? CarLinkValue.Null : CarLinkValue.FromString(surface) },
            }),
        };
    }

    /// <summary>
    /// Writes the commands and encoder speeds of a car that drives and stops.
    /// </summary>
    private sealed class Recorder
    {
        public readonly CarRecording Recording = new CarRecording();
        public bool HasWrongSamples;

        private readonly double scale;
        private double time = TerrainProfileTests.start;
        private int samples;

        public Recorder(double scale)
        {
            this.scale = scale;
        }

        /// <summary>
        /// Drives at a speed for 2 s, then stops with a deceleration and stands until rest seconds
        /// after the stop command.
        /// </summary>
        public void DriveAndStop(double speed, double deceleration, double steering = 0.02, double rest = 2)
        {
            const double driveTime = 2;
            for (int i = 0; i < (driveTime + rest) * TerrainProfileTests.commandRate; i++)
            {
                double at = i / TerrainProfileTests.commandRate;
                this.Recording.Motor.Add(new Timed<DriveCmd>(this.time + at, new DriveCmd
                {
                    Speed = at < driveTime ? (float)(speed / 2) : 0,
                    SteeringAngle = (float)steering,
                }));
            }
            double rolling = Math.Abs(speed);
            for (int i = 0; i < (driveTime + rest) * TerrainProfileTests.encoderRate; i++)
            {
                double at = i / TerrainProfileTests.encoderRate;
                if (at > driveTime)
                {
                    rolling = Math.Max(0, rolling - (deceleration + Drive.StopDamping * rolling) / TerrainProfileTests.encoderRate);
                }
                bool isWrong = this.HasWrongSamples && ++this.samples % 37 == 0;
                this.Recording.EncoderSpeed.Add(new Timed<float>(this.time + at, isWrong ? 0 : (float)(Math.Sign(speed) * rolling / this.scale)));
            }
            this.time += driveTime + rest;
        }
    }
}
