using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// The recording viewer's data: values read from a package on one time axis, speed and corrections
/// along the path, a blank map without one, states, topics, missions, and the plots' axes.
/// </summary>
/// <remarks>
/// The recording is the one CarDataPackageTests describes: one second at 0.5 m/s.
/// </remarks>
public class RecordingReviewTests
{
    private string folder;

    [SetUp]
    public void SetUp()
    {
        this.folder = Path.Combine(Path.GetTempPath(), "racecarsim-review-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(this.folder, "drive"));
        string fixtures = Path.Combine(Application.dataPath, "Tests", "Editor", "CarDataFixtures");
        File.Copy(Path.Combine(fixtures, "recording_lz4.mcap"), Path.Combine(this.folder, "drive", "drive_0.mcap"));
        File.Copy(Path.Combine(fixtures, "manifest_no_map.json"), Path.Combine(this.folder, PackageManifest.FileName));
    }

    [TearDown]
    public void TearDown()
    {
        Directory.Delete(this.folder, true);
    }

    private RecordingReview Read()
    {
        using (CarDataPackage package = CarDataPackage.Open(this.folder))
        {
            return RecordingReview.Read(package);
        }
    }

    private static PackageManifest Manifest()
    {
        return new PackageManifest { RecordingName = "drive", Source = CarLinkValue.Null };
    }

    /// <summary>
    /// A recording of odometry along +x at 1 m/s, 10 poses a second, with each pose moved by an offset.
    /// </summary>
    private static CarRecording Driving(int count, Func<int, double> offset)
    {
        CarRecording recording = new CarRecording();
        RecordedTopic topic = new RecordedTopic { Name = CarRecording.PoseTopic, Type = "test" };
        recording.Topics[topic.Name] = topic;
        for (int i = 0; i < count; i++)
        {
            double time = 100 + i * 0.1;
            topic.Times.Add(time);
            recording.Poses.Add(new Timed<PoseStamped2D>(time, new PoseStamped2D { FrameId = "map", X = i * 0.1 + offset(i) }));
        }
        return recording;
    }

    [Test]
    public void Read_ValuesOnTheRecordingsTime()
    {
        RecordingReview review = this.Read();
        Assert.AreEqual(0.98f, review.Duration, 0.05f);
        Assert.AreEqual(12, review.Map.Width, "the recording's own map");
        Assert.AreEqual(25, review.Path.Count);
        Assert.AreEqual(0.48, review.Distance.Value, 0.005, "along the map positions");
        Assert.IsNull(review.Mission);

        ReviewPlot speed = review.Plots.Single(plot => plot.Title == "Speed");
        CollectionAssert.AreEqual(new[] { "Encoder", "Odometry", "Localization" }, speed.Series.Select(series => series.Name));
        Assert.AreEqual(0.35f, speed.Series[0].At(0.21f), 1e-4f, "encoder at 0.2 s");
        Assert.AreEqual(0.5f, speed.Series[1].At(0.5f), 1e-4f);
        ReviewPlot command = review.Plots.Single(plot => plot.Title == "Drive command");
        Assert.AreEqual(0.125f, command.Series[0].At(0.5f));
        Assert.AreEqual(-0.25f, command.Series[1].At(0.5f));
        Assert.AreEqual(0.5f * Mathf.Rad2Deg, review.Plots.Single(plot => plot.Title == "Yaw rate").Series[0].At(0.5f), 0.01f);
        Assert.AreEqual(11.5f, review.Plots.Single(plot => plot.Title == "Battery voltage").Series[0].At(0.5f));

        ReviewTopic odometry = review.Topics.Single(topic => topic.Name == CarRecording.OdometryTopic);
        Assert.AreEqual(50, odometry.Count);
        Assert.AreEqual("nav_msgs/msg/Odometry", odometry.Type);
        Assert.AreEqual(1, odometry.Density.Max());
        ReviewTopic scans = review.Topics.Single(topic => topic.Name == CarRecording.ScanTopic);
        Assert.AreEqual(8, scans.Count, "counted, though not read");

        Assert.AreEqual("Not localized", review.StateAt(0.1f).Value.Text);
        Assert.IsTrue(review.StateAt(0.1f).Value.IsLost);
        Assert.AreEqual("Localization", review.StateAt(0.9f).Value.Text);
    }

    [Test]
    public void Speeds_BreakAtACorrectedPosition()
    {
        RecordingReview steady = RecordingReview.From(RecordingReviewTests.Manifest(), RecordingReviewTests.Driving(20, i => 0), null, null);
        foreach (float speed in steady.PathSpeeds)
        {
            Assert.AreEqual(1, speed, 1e-3f);
        }
        Assert.AreEqual(1.9, steady.Distance.Value, 1e-6);

        // Moved 2 m aside at the tenth pose
        RecordingReview corrected = RecordingReview.From(RecordingReviewTests.Manifest(), RecordingReviewTests.Driving(20, i => i >= 10 ? 2 : 0), null, null);
        Assert.IsNaN(corrected.PathSpeeds[9]);
        Assert.IsNaN(corrected.PathSpeeds[10]);
        Assert.AreEqual(1, corrected.PathSpeeds[5], 1e-3f);
        Assert.AreEqual(1, corrected.PathSpeeds[15], 1e-3f);
        Assert.AreEqual(1.8, corrected.Distance.Value, 1e-6, "the correction is not distance driven");
        Assert.AreEqual(0.9, corrected.PoseAt(0.95f).Value.X, 1e-6, "no driving across the correction");
        Assert.AreEqual(0.45, corrected.PoseAt(0.45f).Value.X, 1e-4, "even motion between two poses");
    }

    [Test]
    public void WithoutAMap_ABlankOneHoldsThePath()
    {
        RecordingReview review = RecordingReview.From(RecordingReviewTests.Manifest(), RecordingReviewTests.Driving(50, i => 0), null, null);
        Assert.AreEqual(-0.5, review.Map.OriginX, 1e-6);
        Assert.AreEqual(5.9f, review.Map.Width * review.Map.Resolution, 0.06f);
        Assert.AreEqual(1f, review.Map.Height * review.Map.Resolution, 0.06f);

        CarRecording still = new CarRecording();
        still.Topics["/x"] = new RecordedTopic { Name = "/x", Type = "test" };
        still.Topics["/x"].Times.Add(5);
        RecordingReview none = RecordingReview.From(RecordingReviewTests.Manifest(), still, null, null);
        Assert.IsNull(none.Map);
        Assert.IsNull(none.Distance);
        Assert.IsNull(none.PoseAt(0));
        CollectionAssert.IsEmpty(none.Plots);
        Assert.Throws<CarLinkFormatException>(() => RecordingReview.From(RecordingReviewTests.Manifest(), new CarRecording(), null, null));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OdometryWithoutPositions_AddsUpTheSpeeds(bool hasYawRate)
    {
        // A quarter turn of 1 m radius at 1 m/s, with the pose left at zero
        CarRecording recording = new CarRecording();
        RecordedTopic topic = new RecordedTopic { Name = CarRecording.OdometryTopic, Type = "test" };
        recording.Topics[topic.Name] = topic;
        for (int i = 0; i <= 157; i++)
        {
            topic.Times.Add(100 + i * 0.01);
            recording.Odometry.Add(new Timed<OdometryMsg>(100 + i * 0.01, new OdometryMsg { LinearX = 1, AngularZ = hasYawRate ? 1 : 0 }));
            recording.Imu.Add(new Timed<ImuMsg>(100 + i * 0.01, new ImuMsg { AngularVelocity = new Vector3(0, 0, 1) }));
        }
        RecordingReview review = RecordingReview.From(RecordingReviewTests.Manifest(), recording, null, null);
        Assert.AreEqual(1.57, review.Distance.Value, 1e-3);
        CarPose end = review.Path[review.Path.Count - 1].Value;
        Assert.AreEqual(1, end.X, 0.01);
        Assert.AreEqual(1, end.Y, 0.01);
        Assert.AreEqual(1.57, end.Yaw, 1e-3);
        CollectionAssert.AreEqual(
            hasYawRate ? new[] { "IMU", "Odometry" } : new[] { "IMU" },
            review.Plots.Single(plot => plot.Title == "Yaw rate").Series.Select(series => series.Name));
    }

    /// <summary>
    /// A recording of IMU samples, 100 a second.
    /// </summary>
    private static RecordingReview WithImu(int count, Func<double, ImuMsg> sample)
    {
        CarRecording recording = new CarRecording();
        RecordedTopic topic = new RecordedTopic { Name = CarRecording.ImuTopic, Type = "test" };
        recording.Topics[topic.Name] = topic;
        for (int i = 0; i < count; i++)
        {
            topic.Times.Add(100 + i * 0.01);
            recording.Imu.Add(new Timed<ImuMsg>(100 + i * 0.01, sample(i * 0.01)));
        }
        return RecordingReview.From(RecordingReviewTests.Manifest(), recording, null, null);
    }

    private static float Tilt(RecordingReview review, string line, float time)
    {
        return review.Plots.Single(plot => plot.Title == "Tilt").Series.Single(series => series.Name == line).At(time);
    }

    [Test]
    public void TiltWithoutOrientation_FollowsTheGyroAndGravity()
    {
        // Nose down by 0.1 rad, left side up by 0.2 rad, reached in the first 0.2 s and then held
        RecordingReview review = RecordingReviewTests.WithImu(600, time =>
        {
            double part = Math.Min(time / 0.2, 1);
            double pitch = 0.1 * part;
            double roll = 0.2 * part;
            return new ImuMsg
            {
                AngularVelocity = time > 0 && time <= 0.2 ? new Vector3(1, 0.5f, 0) : Vector3.zero,
                LinearAcceleration = 9.81f * new Vector3((float)-Math.Sin(pitch), (float)(Math.Sin(roll) * Math.Cos(pitch)), (float)(Math.Cos(roll) * Math.Cos(pitch))),
            };
        });
        foreach (float time in new[] { 0.2f, 5.9f })
        {
            Assert.AreEqual(0.1f * Mathf.Rad2Deg, RecordingReviewTests.Tilt(review, "Pitch", time), 0.3f);
            Assert.AreEqual(0.2f * Mathf.Rad2Deg, RecordingReviewTests.Tilt(review, "Roll", time), 0.3f);
        }
    }

    [Test]
    public void TiltWithoutOrientation_DampsDrivingAcceleration()
    {
        // 3 m/s^2 forward for 0.3 s on flat ground; its direction alone reads as 17 degrees nose up
        RecordingReview review = RecordingReviewTests.WithImu(500, time => new ImuMsg { LinearAcceleration = new Vector3(time >= 1 && time < 1.3 ? 3 : 0, 0, 9.81f) });
        Assert.AreEqual(0, RecordingReviewTests.Tilt(review, "Pitch", 0.9f), 0.01f);
        Assert.AreEqual(-4.4f, RecordingReviewTests.Tilt(review, "Pitch", 1.29f), 0.3f);
        Assert.AreEqual(0, RecordingReviewTests.Tilt(review, "Pitch", 4.9f), 0.2f);
        Assert.AreEqual(0, RecordingReviewTests.Tilt(review, "Roll", 1.29f), 0.01f);
    }

    [Test]
    public void Tilt_UsesTheOrientationWhenThereIsOne()
    {
        RecordingReview review = RecordingReviewTests.WithImu(10, time => new ImuMsg { Pitch = 0.1, Roll = -0.2, LinearAcceleration = new Vector3(0, 0, 9.81f) });
        Assert.AreEqual(0.1f * Mathf.Rad2Deg, RecordingReviewTests.Tilt(review, "Pitch", 0.05f), 0.01f);
        Assert.AreEqual(-0.2f * Mathf.Rad2Deg, RecordingReviewTests.Tilt(review, "Roll", 0.05f), 0.01f);

        RecordingReview none = RecordingReviewTests.WithImu(10, time => new ImuMsg { AngularVelocity = new Vector3(1, 0, 0) });
        Assert.IsFalse(none.Plots.Exists(plot => plot.Title == "Tilt"), "no acceleration, no direction of gravity");
    }

    [Test]
    public void Mission_ReachedStopsAndSkippedLines()
    {
        string events = string.Join("\n", new[]
        {
            "{\"t\": 99.5, \"event\": \"recording\", \"waypoint\": 1, \"mission\": {\"waypoints\": [{\"x\": 1.0, \"y\": -1.5}, {\"x\": 2, \"y\": 3}, {\"x\": 4, \"y\": 5}]}}",
            "{\"t\": 101.0, \"event\": \"reached\", \"waypoint\": 1}",
            "{\"t\": 101.0, \"event\": \"sent\", \"waypoint\": 2}",
            "{\"t\": 102.0, \"event\": \"paused\", \"waypoint\": 2, \"reason\": \"failed\"}",
            "{\"t\": 104.5, \"event\": \"resumed\", \"waypoint\": 2}",
            "not json",
            "{\"event\": \"reached\", \"waypoint\": 2}",
            "{\"t\": 105.0, \"event\": \"relocalizing\", \"waypoint\": 2}",
            "{\"t\": 106.0, \"event\": \"localized\", \"waypoint\": 2}",
            "{\"t\": 109.0, \"event\": \"reached\", \"waypoint\": 3}",
            "{\"t\": 109.0, \"event\": \"arrived\"}",
            string.Empty,
        });
        ReviewMission mission = ReviewMission.Parse(events, 100);
        Assert.AreEqual(3, mission.Waypoints.Count);
        Assert.AreEqual(-1.5, mission.Waypoints[0].Y);
        CollectionAssert.AreEqual(new[] { 1, 3 }, mission.Reached);
        Assert.AreEqual(2, mission.Stops);
        Assert.AreEqual(3.5, mission.StoppedSeconds, 1e-6);
        CollectionAssert.AreEqual(
            new[] { "Reached", "Paused: failed", "Resumed", "Localization lost", "Localized", "Reached", "Finished" },
            mission.Events.Select(each => each.Text));
        Assert.AreEqual(2f, mission.Events[1].Time, 1e-4f);
        Assert.IsNull(ReviewMission.Parse("\n\n", 100));
    }

    [Test]
    public void Series_HoldsAValueForASecond()
    {
        ReviewSeries series = new ReviewSeries();
        series.Add(1, 10);
        series.Add(2, 20);
        series.Add(5, float.NaN);
        Assert.IsNaN(series.At(0.5f));
        Assert.AreEqual(10, series.At(1));
        Assert.AreEqual(10, series.At(1.9f));
        Assert.AreEqual(20, series.At(2.9f));
        Assert.IsNaN(series.At(3.5f));
        Assert.IsNaN(series.At(5.1f));
    }

    [TestCase(0.02f, 0.93f, 2, 0f, 1f)]
    [TestCase(-0.4f, 1.1f, 2, -0.5f, 1.5f)]
    [TestCase(7.4f, 7.6f, 2, 7.4f, 7.6f)]
    [TestCase(3f, 3f, 1, 2.5f, 3.5f)]
    [TestCase(-41f, -3f, 0, -60f, 0f)]
    public void Axis_RoundEndsAroundTheData(float least, float most, int digits, float low, float high)
    {
        ReviewPlot plot = new ReviewPlot { Digits = digits };
        ReviewSeries series = new ReviewSeries();
        series.Add(0, least);
        series.Add(1, float.NaN);
        series.Add(2, most);
        plot.Series.Add(series);
        (float from, float to) = TimePlot.Axis(plot);
        Assert.LessOrEqual(from, least + 1e-4f);
        Assert.GreaterOrEqual(to, most - 1e-4f);
        Assert.AreEqual(low, from, 0.11f * Mathf.Max(1, Mathf.Abs(low) / 5));
        Assert.AreEqual(high, to, 0.11f * Mathf.Max(1, Mathf.Abs(high) / 5));
        plot.Range = (-1, 1);
        Assert.AreEqual((-1f, 1f), TimePlot.Axis(plot));
    }

    [TestCase(0, "0:00.0")]
    [TestCase(59.96, "1:00.0")]
    [TestCase(75.25, "1:15.2")]
    [TestCase(-0.31, "-0:00.3")]
    [TestCase(-0.01, "0:00.0")]
    public void FormatTime_MinutesAndTenths(double seconds, string shown)
    {
        Assert.AreEqual(shown, RecordingReview.FormatTime(seconds));
    }

    [Test]
    public void SpeedShade_CoversTheRamp()
    {
        int last = CarMinimap.SpeedRamp.Length - 1;
        Assert.AreEqual(0, CarMinimap.SpeedShade(0, 1));
        Assert.AreEqual(last, CarMinimap.SpeedShade(1, 1));
        Assert.AreEqual(last, CarMinimap.SpeedShade(-1, 1), "reverse is as fast as forward");
        Assert.AreEqual(0, CarMinimap.SpeedShade(1, 0));
    }

    [Test]
    public void World_RemembersItsPackage()
    {
        WorldLibrary library = new WorldLibrary(Path.Combine(this.folder, "Worlds"));
        CapturedWorld world;
        using (CarDataPackage package = CarDataPackage.Open(this.folder))
        {
            world = library.SaveFromPackage(package);
        }
        Assert.AreEqual(Path.GetFullPath(this.folder), WorldLibrary.Read(world.Folder).RecordingPath());

        CapturedWorld kept = new CapturedWorld { Folder = world.Folder };
        Assert.IsNull(kept.RecordingPath());
        string file = Path.Combine(world.Folder, CapturedWorld.RecordingFile);
        File.WriteAllText(file, "zip");
        Assert.AreEqual(file, kept.RecordingPath(), "a mapping run's own recording");
    }
}
