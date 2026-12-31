using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Car link targets, recent cars, the -racecarsim-car option, the pose tracker, and the car world
/// panel text.
/// </summary>
public class CarLinkWorldTests
{
    [TestCase("10.42.0.1", "10.42.0.1", 9090, 8084)]
    [TestCase("racecar-neo.local", "racecar-neo.local", 9090, 8084)]
    [TestCase(" 192.168.1.2 ", "192.168.1.2", 9090, 8084)]
    [TestCase("127.0.0.1:19090", "127.0.0.1", 19090, 8084)]
    [TestCase("127.0.0.1:19090:18084", "127.0.0.1", 19090, 18084)]
    public void Target_Parses(string text, string host, int bridgePort, int apiPort)
    {
        Assert.IsTrue(CarLinkTarget.TryParse(text, out CarLinkTarget target));
        Assert.AreEqual(host, target.Host);
        Assert.AreEqual(bridgePort, target.BridgePort);
        Assert.AreEqual(apiPort, target.ApiPort);
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("my car")]
    [TestCase("http://10.42.0.1")]
    [TestCase("10.42.0.1:0")]
    [TestCase("10.42.0.1:70000")]
    [TestCase("10.42.0.1:abc")]
    [TestCase("10.42.0.1:1:2:3")]
    [TestCase(null)]
    public void Target_RejectsBadText(string text)
    {
        Assert.IsFalse(CarLinkTarget.TryParse(text, out CarLinkTarget _));
    }

    [Test]
    public void Target_LabelAndAddress()
    {
        Assert.AreEqual("10.42.0.1", new CarLinkTarget().Label);
        CarLinkTarget custom = new CarLinkTarget { Host = "127.0.0.1", BridgePort = 19090, ApiPort = 18084 };
        Assert.AreEqual("127.0.0.1:19090:18084", custom.Label);
        Assert.AreEqual("ws://127.0.0.1:19090/", custom.BridgeUri.ToString());
        Assert.IsTrue(custom.SameAddress(new CarLinkTarget { Host = "127.0.0.1", BridgePort = 19090, ApiPort = 18084, Name = "other" }));
        Assert.IsFalse(custom.SameAddress(new CarLinkTarget { Host = "127.0.0.1" }));
    }

    [Test]
    public void RecentCars_NewestFirstWithoutDuplicates()
    {
        SavedData data = SavedData.Default;
        for (int i = 0; i < SavedData.MaxRecentCars + 2; i++)
        {
            data.RememberCar(new CarLinkTarget { Host = $"10.0.0.{i}" });
        }
        data.RememberCar(new CarLinkTarget { Host = "10.0.0.3", Name = "neo-3" });
        Assert.AreEqual(SavedData.MaxRecentCars, data.RecentCars.Count);
        Assert.AreEqual("10.0.0.3", data.RecentCars[0].Host);
        Assert.AreEqual("neo-3", data.RecentCars[0].Name);
        Assert.AreEqual(1, data.RecentCars.FindAll(car => car.Host == "10.0.0.3").Count);
    }

    [Test]
    public void RecentCars_RoundTripAndOldSaves()
    {
        SavedData data = SavedData.Default;
        data.RememberCar(new CarLinkTarget { Host = "racecar-neo.local", BridgePort = 9091, Name = "neo" });
        SavedData loaded = SavedDataManager.FromJson(UnityEngine.JsonUtility.ToJson(data));
        Assert.AreEqual(1, loaded.RecentCars.Count);
        Assert.AreEqual(9091, loaded.RecentCars[0].BridgePort);
        Assert.AreEqual("neo", loaded.RecentCars[0].Name);

        // A save written before recent cars existed
        SavedData old = SavedDataManager.FromJson("{\"Version\": 3, \"BestTimes\": []}");
        Assert.IsNotNull(old.RecentCars);
        Assert.AreEqual(0, old.RecentCars.Count);
    }

    [Test]
    public void LaunchOption_Car()
    {
        Assert.AreEqual("127.0.0.1:19090", LaunchOptions.Parse(new[] { "RacecarSim", "-racecarsim-car", "127.0.0.1:19090" }).Car);
        Assert.IsNull(LaunchOptions.Parse(new[] { "RacecarSim" }).Car);
        Assert.IsNull(LaunchOptions.Parse(new[] { "RacecarSim", "-racecarsim-car" }).Car);
        Assert.IsTrue(LaunchOptions.Parse(new[] { "RacecarSim", "-racecarsim-link-log" }).LinkLog);
        Assert.IsFalse(LaunchOptions.Parse(new[] { "RacecarSim" }).LinkLog);
    }

    [Test]
    public void Tracker_PassesThroughSamples()
    {
        CarPoseTracker tracker = new CarPoseTracker();
        Assert.IsFalse(tracker.TrySample(0, out CarPose _), "nothing before a pose");
        for (int i = 0; i <= 10; i++)
        {
            tracker.AddOdometry(i * 0.02, i * 0.01, 0, 0);
        }
        // 1.5 intervals plus the margin (0.05 s) behind: at 0.2 s the shown pose is from 0.15 s
        Assert.IsTrue(tracker.TrySample(0.2, out CarPose pose));
        Assert.AreEqual(0.075, pose.X, 1e-9);
        Assert.AreEqual(CarPoseSource.Odometry, tracker.Source);
        Assert.IsTrue(tracker.TrySample(0.21, out pose));
        Assert.AreEqual(0.08, pose.X, 1e-9, "between samples");
    }

    [Test]
    public void Tracker_PrefersMapWhileAvailable()
    {
        CarPoseTracker tracker = new CarPoseTracker();
        tracker.AddOdometry(1.0, 5, 5, 0);
        tracker.AddMapPose(1.0, 1, 2, 0.5);
        Assert.IsTrue(tracker.TrySample(1.0, out CarPose pose));
        Assert.AreEqual(CarPoseSource.Odometry, tracker.Source, "map ignored while not available");
        tracker.IsMapAvailable = true;
        Assert.IsTrue(tracker.TrySample(1.0, out pose));
        Assert.AreEqual(CarPoseSource.Map, tracker.Source);
        Assert.AreEqual(1, pose.X);
        Assert.AreEqual(0.5, pose.Yaw);
    }

    [Test]
    public void Tracker_FallsBackAndGoesStale()
    {
        // The odometry frame is turned 90 degrees and shifted against the map frame
        CarPoseTracker tracker = new CarPoseTracker { IsMapAvailable = true };
        tracker.AddOdometry(1.0, 7, 8, Math.PI / 2);
        tracker.AddMapPose(1.0, 1, 2, 0);
        Assert.IsTrue(tracker.TrySample(1.0, out CarPose pose));
        Assert.AreEqual(CarPoseSource.Map, tracker.Source);
        tracker.AddOdometry(1.4, 7, 8.5, Math.PI / 2);
        tracker.AddOdometry(1.6, 7, 8.5, Math.PI / 2);
        tracker.AddOdometry(1.9, 7, 8.5, Math.PI / 2);
        Assert.IsTrue(tracker.TrySample(1.9, out pose));
        Assert.AreEqual(CarPoseSource.Odometry, tracker.Source, "map older than 0.5 s");
        Assert.AreEqual(CarPoseDoubt.NoMapPose, tracker.Doubt);
        Assert.AreEqual(1.5, pose.X, 1e-9, "moved on from the map pose");
        Assert.AreEqual(2, pose.Y, 1e-9);
        Assert.AreEqual(0, pose.Yaw, 1e-9);
        Assert.IsFalse(tracker.IsStale);

        Assert.IsTrue(tracker.TrySample(3.0, out pose), "holds the last pose");
        Assert.IsTrue(tracker.IsStale);
        Assert.AreEqual(1.5, pose.X, 1e-9);
    }

    /// <summary>
    /// A localized car driving along map x at 1 m/s, with an odometry frame turned 90 degrees and
    /// shifted by (20, 30): map (x, y) is odometry (20 - y, 30 + x). Poses at 20 Hz.
    /// </summary>
    private sealed class Drive
    {
        public readonly CarPoseTracker Tracker = new CarPoseTracker { IsMapAvailable = true };
        public readonly List<PoseRejection> Rejections = new List<PoseRejection>();
        public double Time;
        public double X;
        public double Speed = 1;

        /// <summary>
        /// Error of the car's own map pose along x, and distance the odometry slipped.
        /// </summary>
        public double MapError;
        public double Slip;
        public CarPose Shown;

        public Drive()
        {
            this.Tracker.OnRejected = this.Rejections.Add;
        }

        public void Run(double seconds, Action<Drive> check = null)
        {
            for (int i = 0; i < Math.Round(seconds * 20); i++)
            {
                this.Time += 0.05;
                this.X += this.Speed * 0.05;
                this.Tracker.AddOdometry(this.Time, 20, 30 + this.X + this.Slip, Math.PI / 2);
                this.Tracker.AddMapPose(this.Time, this.X + this.MapError, 0, 0);
                Assert.IsTrue(this.Tracker.TrySample(this.Time, out this.Shown));
                check?.Invoke(this);
            }
        }

        /// <summary>
        /// One status a second, as the car sends it.
        /// </summary>
        public void Fit(double fit, int count)
        {
            for (int i = 0; i < count; i++)
            {
                this.Run(1);
                this.Tracker.SetScanFit(fit, this.Time);
            }
        }
    }

    [Test]
    public void Tracker_NotLocalized_MovesOnFromTheMapPose()
    {
        Drive drive = new Drive();
        drive.Run(3);
        drive.Tracker.SetLocalized(false, drive.Time);
        drive.Run(2, d =>
        {
            Assert.AreEqual(d.X, d.Shown.X, 0.2, "near the car, not at the odometry origin");
            Assert.AreEqual(0, d.Shown.Y, 1e-6);
        });
        Assert.AreEqual(CarPoseDoubt.NotLocalized, drive.Tracker.Doubt);
        Assert.AreEqual(CarPoseSource.Odometry, drive.Tracker.Source);

        drive.Tracker.SetLocalized(true, drive.Time);
        drive.Run(0.05);
        Assert.AreEqual(CarPoseDoubt.None, drive.Tracker.Doubt);
        Assert.AreEqual(CarPoseSource.Map, drive.Tracker.Source);
        Assert.AreEqual(0, drive.Tracker.Relocations, "returned where it was");
    }

    [Test]
    public void Tracker_NotLocalized_GoesBackBeforeTheErrorBegan()
    {
        // The pose goes wrong by 0.25 m (within one step's limit) 1 s before the car notices
        Drive drive = new Drive { Speed = 0 };
        drive.Run(4);
        drive.MapError = 0.25;
        drive.Run(1);
        Assert.AreEqual(0.25, drive.Shown.X, 1e-6);
        drive.Tracker.SetLocalized(false, drive.Time);
        drive.Run(1);
        Assert.AreEqual(0, drive.Shown.X, 1e-6, "the pose from before the error");
    }

    [Test]
    public void Tracker_Jump_IsNotShownUntilConfirmed()
    {
        Drive drive = new Drive { Speed = 0 };
        drive.Run(2);
        drive.MapError = 3;
        drive.Run(0.9, d => Assert.AreEqual(0, d.Shown.X, 1e-6, "jump not shown"));
        Assert.AreEqual(CarPoseDoubt.Jump, drive.Tracker.Doubt);
        Assert.Greater(drive.Rejections.Count, 0);
        Assert.AreEqual(3, drive.Rejections[0].Distance, 1e-6);
        Assert.Less(drive.Rejections[0].DistanceLimit, 3);
        Assert.AreEqual(0.05, drive.Rejections[0].Elapsed, 1e-6);
        drive.Run(0.3);
        Assert.AreEqual(CarPoseDoubt.None, drive.Tracker.Doubt, "the poses agreed for 1 s");
        Assert.AreEqual(3, drive.Shown.X, 1e-6);
        Assert.AreEqual(1, drive.Tracker.Relocations);
    }

    [Test]
    public void Tracker_Outlier_ReturnsAtOnce()
    {
        Drive drive = new Drive();
        drive.Run(2);
        drive.MapError = -2;
        drive.Run(0.05);
        Assert.AreEqual(CarPoseDoubt.Jump, drive.Tracker.Doubt);
        drive.MapError = 0;
        drive.Run(0.05);
        Assert.AreEqual(CarPoseDoubt.None, drive.Tracker.Doubt);
        drive.Run(1, d => Assert.AreEqual(d.X, d.Shown.X, 0.2));
        Assert.AreEqual(0, drive.Tracker.Relocations);
    }

    [Test]
    public void Tracker_WanderingPose_IsNotConfirmed()
    {
        Drive drive = new Drive { Speed = 0 };
        drive.Run(2);
        for (int i = 0; i < 30; i++)
        {
            drive.MapError = i % 2 == 0 ? 3 : 5;
            drive.Run(0.1, d => Assert.AreEqual(0, d.Shown.X, 1e-6));
        }
        Assert.AreEqual(CarPoseDoubt.Jump, drive.Tracker.Doubt);
    }

    [Test]
    public void Tracker_FastestDriving_IsNotAJump()
    {
        Drive drive = new Drive { Speed = CarPoseTracker.DefaultMaxSpeed };
        drive.Run(3, d => Assert.AreEqual(CarPoseDoubt.None, d.Tracker.Doubt));
        Assert.AreEqual(0, drive.Rejections.Count);
    }

    [Test]
    public void Tracker_BackAfterAHold_FollowsTheOdometry()
    {
        // Held at the last good pose, then localized again after 1.5 m more driving
        Drive drive = new Drive { Speed = 0.2 };
        drive.Run(3);
        drive.Tracker.SetScanFit(0.4, drive.Time);
        drive.Tracker.SetLocalized(false, drive.Time);
        drive.Run(0.1);
        Assert.AreEqual(CarPoseSource.Held, drive.Tracker.Source);
        drive.Speed = 1;
        drive.Run(1.5);
        drive.Tracker.SetLocalized(true, drive.Time);
        drive.Run(0.05);
        Assert.AreEqual(CarPoseDoubt.None, drive.Tracker.Doubt);
        Assert.AreEqual(0, drive.Rejections.Count);
        Assert.AreEqual(drive.X, drive.Shown.X, 0.1);
    }

    [Test]
    public void Tracker_FasterThanTheReportedTopSpeed_IsNotAJump()
    {
        // The map alone, without odometry to explain the way
        CarPoseTracker tracker = new CarPoseTracker { IsMapAvailable = true, MaxSpeed = 1 };
        tracker.ReportSpeed(-1.8);
        tracker.ReportSpeed(0.5);
        tracker.ReportSpeed(double.NaN);
        Assert.AreEqual(1.8, tracker.MaxSpeed);
        tracker.AddMapPose(0, 0, 0, 0);
        tracker.AddMapPose(1, 1.8, 0, 0);
        Assert.AreEqual(CarPoseDoubt.None, tracker.Doubt);
        tracker.ReportSpeed(50);
        Assert.AreEqual(CarPoseTracker.DefaultMaxSpeed, tracker.MaxSpeed, "a slipping wheel");
    }

    [Test]
    public void Tracker_LowScanFit_GraysAfterTwoReports()
    {
        Drive drive = new Drive();
        drive.Fit(0.55, 1);
        drive.Fit(0.4, 1);
        Assert.AreEqual(CarPoseDoubt.None, drive.Tracker.Doubt, "one low report can be a bump");
        drive.Fit(0.55, 1);
        drive.Fit(0.4, 1);
        Assert.AreEqual(CarPoseDoubt.None, drive.Tracker.Doubt, "not in a row");
        drive.Fit(0.45, 1);
        Assert.AreEqual(CarPoseDoubt.ScanMismatch, drive.Tracker.Doubt);
        Assert.IsFalse(drive.Tracker.IsLost);
        Assert.AreEqual(CarPoseSource.Map, drive.Tracker.Source, "still shown at the car's pose");
        drive.Fit(0.6, 1);
        Assert.AreEqual(CarPoseDoubt.ScanMismatch, drive.Tracker.Doubt, "not good again yet");
        drive.Fit(0.7, 1);
        Assert.AreEqual(CarPoseDoubt.None, drive.Tracker.Doubt);
    }

    [Test]
    public void Tracker_Slip_HoldsWhereTheScanFitLast()
    {
        // The wheels spin 0.8 m further over 1 s: odometry and the car's map pose slide on, the
        // fit drops, then the car reports it is not localized
        Drive drive = new Drive { Speed = 0 };
        drive.Fit(0.8, 3);
        for (int i = 0; i < 20; i++)
        {
            drive.Slip += 0.04;
            drive.MapError = drive.Slip;
            drive.Run(0.05);
        }
        drive.Tracker.SetScanFit(0.4, drive.Time);
        Assert.AreEqual(0.8, drive.Shown.X, 0.1, "a slide is not a jump");
        drive.Tracker.SetScanFit(0.4, drive.Time);
        drive.Tracker.SetLocalized(false, drive.Time);
        drive.Slip += 1;
        drive.Run(1);
        Assert.AreEqual(CarPoseSource.Held, drive.Tracker.Source);
        Assert.IsFalse(drive.Tracker.IsStale);
        Assert.AreEqual(0, drive.Shown.X, 0.12, "slipped odometry not followed");
        drive.MapError = 0;
        drive.Tracker.SetLocalized(true, drive.Time);
        drive.Run(0.05);
        Assert.IsFalse(drive.Tracker.IsLost);
        Assert.AreEqual(0, drive.Shown.X, 1e-6);
    }

    [Test]
    public void Tracker_SlipWhileDriving_DoesNotStepBack()
    {
        // 0.3 m of slip in a drive at 1 m/s; not localized 2 s later
        Drive drive = new Drive();
        drive.Fit(0.8, 2);
        drive.Slip = 0.3;
        drive.MapError = 0.3;
        drive.Fit(0.4, 2);
        double before = drive.Shown.X;
        drive.Tracker.SetLocalized(false, drive.Time);
        drive.Run(0.05);
        Assert.AreEqual(before, drive.Shown.X, 0.35, "no step back over the way driven since");
        drive.Run(2, d => Assert.AreEqual(d.X, d.Shown.X, 0.45, "off by the slip at most"));
        Assert.AreEqual(CarPoseSource.Odometry, drive.Tracker.Source);
    }

    [Test]
    public void Tracker_LateMessages_ShowTheNewestPoseGray()
    {
        // 1 m/s at 20 Hz; for 3 s the messages arrive 2 s late, then catch up
        CarPoseTracker tracker = new CarPoseTracker { IsMapAvailable = true, MaxSpeed = 1 };
        List<PoseRejection> rejections = new List<PoseRejection>();
        tracker.OnRejected = rejections.Add;
        int sent = 0;
        int changes = 0;
        CarPoseDoubt doubt = CarPoseDoubt.None;
        for (double now = 1; now < 10; now += 0.02)
        {
            double lag = now > 3 && now < 6 ? 2 : 0.03;
            while (sent * 0.05 <= now - lag)
            {
                tracker.AddMapPose(sent * 0.05, sent * 0.05, 0, 0, now);
                tracker.AddOdometry(sent * 0.05, 20, 30 + sent * 0.05, Math.PI / 2, now);
                sent++;
            }
            Assert.IsTrue(tracker.TrySample(now, out CarPose pose));
            if (tracker.Doubt == CarPoseDoubt.None)
            {
                Assert.AreEqual(now, pose.X, CarPoseTracker.StaleAfter + CarPoseTracker.MaxDelay, "not gray, so near the car");
            }
            changes += tracker.Doubt != doubt ? 1 : 0;
            doubt = tracker.Doubt;
            if (now > 3.6 && now < 5.9)
            {
                Assert.AreEqual(CarPoseDoubt.Late, tracker.Doubt);
                Assert.Greater(tracker.Age, 0.5);
                StringAssert.EndsWith(" s old", CarWorld.PoseText(tracker));
            }
        }
        Assert.AreEqual(CarPoseDoubt.None, doubt);
        Assert.AreEqual(2, changes, "gray once, normal once");
        Assert.AreEqual(0, rejections.Count);
        Assert.AreEqual(0, tracker.Relocations);
    }

    /// <summary>
    /// A recorded drive whose messages arrived up to 4.4 s late, twice with a normal look 1.4 m
    /// from the car and once with a drive taken for a jump.
    /// </summary>
    [TestCase("late_drive.csv")]
    [TestCase("late_drive_end.csv")]
    public void Tracker_RecordedDriveWithLateMessages(string file)
    {
        string path = System.IO.Path.Combine(UnityEngine.Application.dataPath, "Tests", "Editor", "CarLinkFixtures", file);
        List<string[]> rows = new List<string[]>();
        foreach (string line in System.IO.File.ReadAllLines(path))
        {
            rows.Add(line.Split(','));
        }
        rows.RemoveAt(0);
        double Number(string text)
        {
            return double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        }
        List<(double time, CarPose pose)> truth = new List<(double time, CarPose pose)>();
        foreach (string[] row in rows)
        {
            if (row[0] == "map")
            {
                truth.Add((Number(row[2]), new CarPose(Number(row[3]), Number(row[4]), Number(row[5]))));
            }
        }

        CarPoseTracker tracker = new CarPoseTracker { IsMapAvailable = true, MaxSpeed = 1 };
        List<PoseRejection> rejections = new List<PoseRejection>();
        tracker.OnRejected = rejections.Add;
        System.Text.StringBuilder report = new System.Text.StringBuilder();
        int next = 0;
        double largestSure = 0;
        double largestStep = 0;
        double since = 0;
        double worst = 0;
        CarPoseDoubt doubt = CarPoseDoubt.None;
        CarPose? previous = null;
        double last = Number(rows[rows.Count - 1][1]);
        for (double now = Number(rows[0][1]); now <= last; now += 1.0 / 60)
        {
            for (; next < rows.Count && Number(rows[next][1]) <= now; next++)
            {
                string[] row = rows[next];
                double arrival = Number(row[1]);
                switch (row[0])
                {
                    case "map":
                        tracker.AddMapPose(Math.Min(Number(row[2]), arrival), Number(row[3]), Number(row[4]), Number(row[5]), arrival);
                        break;
                    case "odometry":
                        tracker.ReportSpeed(Number(row[6]));
                        tracker.AddOdometry(Math.Min(Number(row[2]), arrival), Number(row[3]), Number(row[4]), Number(row[5]), arrival);
                        break;
                    default:
                        tracker.SetScanFit(Number(row[6]), arrival);
                        tracker.SetLocalized(row[2] == "1", arrival);
                        break;
                }
            }
            if (!tracker.TrySample(now, out CarPose pose))
            {
                continue;
            }
            double error = CarPoseTracker.Interpolate(truth, now).DistanceTo(pose);
            if (tracker.Doubt != doubt)
            {
                report.AppendLine($"{since:0.00} to {now:0.00} {doubt}, at most {worst:0.00} m from the car");
                doubt = tracker.Doubt;
                since = now;
                worst = 0;
            }
            worst = Math.Max(worst, error);
            largestSure = doubt == CarPoseDoubt.None ? Math.Max(largestSure, error) : largestSure;
            double step = previous.HasValue ? previous.Value.DistanceTo(pose) : 0;
            if (step > 0.3)
            {
                report.AppendLine($"step {step:0.00} m at {now:0.00} ({tracker.Source}, {doubt})");
            }
            largestStep = Math.Max(largestStep, step);
            previous = pose;
        }
        report.AppendLine($"{since:0.00} to {last:0.00} {doubt}, at most {worst:0.00} m from the car");
        report.AppendLine($"largest error while not gray {largestSure:0.00} m, largest step {largestStep:0.00} m, {rejections.Count} rejected");
        TestContext.WriteLine(report.ToString());
        Assert.Less(largestSure, 0.75, report.ToString());
        Assert.AreEqual(0, rejections.Count, report.ToString());
        Assert.AreEqual(0, tracker.Relocations, report.ToString());
    }

    [Test]
    public void Tracker_MapServiceOff_KeepsTheMapFrame()
    {
        Drive drive = new Drive();
        drive.Run(2);
        drive.Tracker.IsMapAvailable = false;
        for (int i = 0; i < 20; i++)
        {
            drive.Time += 0.05;
            drive.X += 0.05;
            drive.Tracker.AddOdometry(drive.Time, 20, 30 + drive.X, Math.PI / 2);
            Assert.IsTrue(drive.Tracker.TrySample(drive.Time, out CarPose pose));
            Assert.AreEqual(drive.X, pose.X, 0.2);
        }
        Assert.AreEqual(CarPoseSource.Odometry, drive.Tracker.Source);
        Assert.AreEqual(CarPoseDoubt.None, drive.Tracker.Doubt);
    }

    [Test]
    public void Tracker_NewMap_HoldsUntilItsFirstPose()
    {
        Drive drive = new Drive { Speed = 0, X = 4 };
        drive.Run(1);
        drive.Tracker.ResetMap();
        drive.Tracker.AddOdometry(drive.Time + 0.02, 20, 34, Math.PI / 2);
        Assert.IsTrue(drive.Tracker.TrySample(drive.Time + 0.02, out CarPose pose));
        Assert.AreEqual(4, pose.X, 1e-6, "not at the odometry pose");
        Assert.AreEqual(CarPoseDoubt.NoMapPose, drive.Tracker.Doubt);
        drive.MapError = -4;
        drive.Run(0.05);
        Assert.AreEqual(0, drive.Shown.X, 1e-6, "the new map's pose at once");
        Assert.AreEqual(CarPoseDoubt.None, drive.Tracker.Doubt);
    }

    [Test]
    public void Tracker_ConnectedWhileNotLocalized_ShowsTheEstimateAsUncertain()
    {
        Drive drive = new Drive { X = 2, Speed = 0 };
        drive.Tracker.SetLocalized(false, 0);
        drive.Run(1);
        Assert.AreEqual(2, drive.Shown.X, 1e-6);
        Assert.AreEqual(CarPoseDoubt.NotLocalized, drive.Tracker.Doubt);
    }

    [Test]
    public void AutonomyStatus_ReadsTheLocalizationMeasures()
    {
        AutonomyStatus status = new AutonomyStatus();
        status.Values["mode"] = "localization";
        status.Values["scan_fit"] = "0.83";
        status.Values["pose_sd_m"] = "0.051";
        status.Values["pose_sd_deg"] = "nan";
        status.ReadValues();
        Assert.AreEqual(0.83, status.ScanFit);
        Assert.AreEqual(0.051, status.SpreadMeters);
        Assert.IsNull(status.SpreadDegrees);
        Assert.IsNull(status.Localized);
    }

    [Test]
    public void LinkLog_WritesOneRowPerEvent()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "racecarsim-linklog-" + Guid.NewGuid().ToString("N"));
        try
        {
            string path;
            using (LinkLog log = new LinkLog(folder, "bill", new DateTime(2026, 1, 2, 3, 4, 5)))
            {
                path = log.Path;
                double[] covariance = new double[36];
                covariance[0] = 0.04;
                log.MapPose(1, 1.01, new PoseStamped2D { Stamp = 100, X = 1.5, Y = -2, Yaw = 0.25, Covariance = covariance });
                log.Rejected(new PoseRejection { Time = 2, Distance = 3, DistanceLimit = 0.5, Elapsed = 0.05 });
                log.Link(3, "a, b");
            }
            Assert.AreEqual("20260102_030405_bill.csv", System.IO.Path.GetFileName(path));
            string[] rows = System.IO.File.ReadAllLines(path);
            Assert.AreEqual(4, rows.Length);
            int columns = LinkLog.Header.Split(',').Length;
            foreach (string row in rows)
            {
                Assert.AreEqual(columns, row.Split(',').Length, row);
            }
            StringAssert.StartsWith("map,1.0000,1.0100,100.0000,1.5000,-2.0000,0.2500,,,0.200,0.00,", rows[1]);
            StringAssert.StartsWith("rejected,2.0000,", rows[2]);
        }
        finally
        {
            System.IO.Directory.Delete(folder, true);
        }
    }

    [Test]
    public void SampleTime_UsesStampsOnceSynchronized()
    {
        LinkClock clock = new LinkClock();
        Assert.AreEqual(10.0, CarLinkSession.SampleTime(5000.0, 10.0, clock), "arrival before the clock syncs");
        // Car clock 4990 s ahead of link time, 4 ms round trips
        for (int i = 0; i < LinkClock.MinSamples; i++)
        {
            clock.AddSample(i, 4990 + i + 0.002, i + 0.004);
        }
        Assert.AreEqual(9.97, CarLinkSession.SampleTime(4999.97, 10.0, clock), 1e-6, "stamp through the clock");
        Assert.AreEqual(10.0, CarLinkSession.SampleTime(5000.05, 10.0, clock), 1e-9, "never after its arrival");
        Assert.AreEqual(5.0, CarLinkSession.SampleTime(4995.0, 10.0, clock), 1e-6, "a late message keeps its time");
        Assert.AreEqual(10.0, CarLinkSession.SampleTime(0, 10.0, clock), "no stamp");
    }

    [Test]
    public void Tracker_SteadyMotionFromEvenStamps()
    {
        // A car at 1 m/s posting at 20 Hz; poses arrive in bursts up to 60 ms late. Timed by their
        // stamps, the shown car moves at a steady speed; timed by arrival, it speeds up and stops.
        System.Random random = new System.Random(3);
        CarPoseTracker byStamp = new CarPoseTracker { IsMapAvailable = true };
        CarPoseTracker byArrival = new CarPoseTracker { IsMapAvailable = true };
        List<(double arrival, double stamp)> poses = new List<(double arrival, double stamp)>();
        for (int i = 0; i < 100; i++)
        {
            double stamp = i * 0.05;
            poses.Add((stamp + 0.005 + random.NextDouble() * 0.06, stamp));
        }
        poses.Sort((a, b) => a.arrival.CompareTo(b.arrival));
        int next = 0;
        double worstStamp = 0;
        double worstArrival = 0;
        double lastStamp = double.NaN;
        double lastArrival = double.NaN;
        for (double now = 1.0; now < 4.5; now += 1 / 60.0)
        {
            while (next < poses.Count && poses[next].arrival <= now)
            {
                byStamp.AddMapPose(poses[next].stamp, poses[next].stamp, 0, 0, poses[next].arrival);
                byArrival.AddMapPose(poses[next].arrival, poses[next].stamp, 0, 0);
                next++;
            }
            byStamp.TrySample(now, out CarPose a);
            byArrival.TrySample(now, out CarPose b);
            if (!double.IsNaN(lastStamp))
            {
                worstStamp = Math.Max(worstStamp, Math.Abs((a.X - lastStamp) * 60 - 1));
                worstArrival = Math.Max(worstArrival, Math.Abs((b.X - lastArrival) * 60 - 1));
            }
            lastStamp = a.X;
            lastArrival = b.X;
        }
        Assert.Less(worstStamp, 0.06, "speed within 6% every frame, never held");
        Assert.Greater(worstArrival, 0.2, "arrival timing wobbles");
    }

    [Test]
    public void Minimap_ViewFitsThenFollowsTheCar()
    {
        // A 100 x 80 cell map: at zoom 1 the window is 100 cells, centered (80 rows sit 10 in)
        (float x0, float y0, float side) = CarMinimap.View(100, 80, 1, 90, 70);
        Assert.AreEqual(100, side);
        Assert.AreEqual(0, x0);
        Assert.AreEqual(-10, y0, "zoom 1 ignores the car");

        (x0, y0, side) = CarMinimap.View(100, 80, 4, 50, 40);
        Assert.AreEqual(25, side);
        Assert.AreEqual(37.5f, x0, 1e-4);
        Assert.AreEqual(27.5f, y0, 1e-4, "centered on the car");

        (x0, y0, side) = CarMinimap.View(100, 80, 4, 98, 2);
        Assert.AreEqual(75, x0, 1e-4, "kept inside the right edge");
        Assert.AreEqual(0, y0, 1e-4, "kept inside the bottom edge");

        OccupancyGridMsg map = new OccupancyGridMsg { Width = 100, Height = 80, Resolution = 0.05f, OriginX = -2.5, OriginY = -2.0 };
        Vector2 cell = CarMinimap.ToCell(map, 0, 0);
        Assert.AreEqual(50, cell.x, 1e-4);
        Assert.AreEqual(40, cell.y, 1e-4);
        Assert.AreNotEqual(CarMinimap.CellColor(0), CarMinimap.CellColor(100));
        Assert.AreEqual(CarMinimap.CellColor(-1), CarMinimap.CellColor(50), "between thresholds reads unknown");
    }

    [Test]
    public void Tracker_InterpolatesYawTheShortWay()
    {
        List<(double time, CarPose pose)> samples = new List<(double time, CarPose pose)>
        {
            (0, new CarPose(0, 0, Math.PI - 0.1)),
            (1, new CarPose(0, 0, -Math.PI + 0.1)),
        };
        CarPose middle = CarPoseTracker.Interpolate(samples, 0.5);
        Assert.AreEqual(Math.PI, Math.Abs(middle.Yaw), 1e-9);
    }

    [Test]
    public void Tracker_DropsOutOfOrderSamples()
    {
        CarPoseTracker tracker = new CarPoseTracker();
        tracker.AddOdometry(2.0, 1, 0, 0);
        tracker.AddOdometry(1.5, 99, 0, 0);
        Assert.IsTrue(tracker.TrySample(2.0, out CarPose pose));
        Assert.AreEqual(1, pose.X);
    }

    [Test]
    public void PanelText()
    {
        Assert.AreEqual("Connected", CarWorld.StatusText(CarLinkStatus.Connected));
        Assert.AreEqual("Reconnecting", CarWorld.StatusText(CarLinkStatus.Reconnecting));
        Assert.AreEqual("No map", CarWorld.ModeText(null));
        AutonomyStatus mapping = new AutonomyStatus { Mode = "mapping", Map = "room_05" };
        Assert.AreEqual("Mapping room_05", CarWorld.ModeText(mapping));
        AutonomyStatus lost = new AutonomyStatus { Mode = "localization", Map = "lab", Localized = false };
        Assert.AreEqual("lab, not localized", CarWorld.ModeText(lost));
        Assert.AreEqual("Waiting", CarWorld.PoseText(new CarPoseTracker()));
        Drive drive = new Drive();
        drive.Run(1);
        Assert.AreEqual("Map", CarWorld.PoseText(drive.Tracker));
        drive.Tracker.SetLocalized(false, drive.Time);
        Assert.AreEqual("Position uncertain", CarWorld.PoseText(drive.Tracker));
    }

    [Test]
    public void FailureText_NamesTheCause()
    {
        CarLinkTarget target = new CarLinkTarget { Host = "10.42.0.7" };
        StringAssert.Contains("Join the car's network", CarLinkSession.Describe(new CarApiException(CarApiFailure.NoRoute, "x"), target));
        StringAssert.Contains("Mapper is not running on 10.42.0.7", CarLinkSession.Describe(new CarApiException(CarApiFailure.Refused, "x"), target));
        StringAssert.Contains("No answer from 10.42.0.7", CarLinkSession.Describe(new CarApiException(CarApiFailure.Timeout, "x"), target));
        StringAssert.Contains("Sim Link is off on 10.42.0.7", CarLinkSession.SimLinkOffText(target));
        StringAssert.Contains("error (500)", CarLinkSession.Describe(new CarApiException(CarApiFailure.Http, "x", 500), target));
    }
}
