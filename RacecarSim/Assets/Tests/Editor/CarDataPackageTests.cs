using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Data packages: the manifest's rules; recordings written by the reference MCAP and ROS 2
/// libraries, uncompressed and lz4, decoded to the values written; damaged and cut files; and the
/// world rebuilt from a package against an import of the same map.
/// </summary>
/// <remarks>
/// The recordings hold one second of driving: odometry moves along +x at 0.5 m/s turning at
/// 0.3 rad/s, in a map frame offset by (1, 2) and a quarter turn; localized from 0.42 s.
/// </remarks>
public class CarDataPackageTests
{
    private const double start = 1796823512;

    private string folder;
    private WorldLibrary library;

    private static string Fixtures { get { return Path.Combine(Application.dataPath, "Tests", "Editor", "CarDataFixtures"); } }

    [SetUp]
    public void SetUp()
    {
        this.folder = Path.Combine(Path.GetTempPath(), "racecarsim-package-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this.folder);
        this.library = new WorldLibrary(Path.Combine(this.folder, "Worlds"));
    }

    [TearDown]
    public void TearDown()
    {
        Directory.Delete(this.folder, true);
    }

    private static string Fixture(string name)
    {
        return Path.Combine(CarDataPackageTests.Fixtures, name);
    }

    private static OccupancyGridMsg Grid()
    {
        sbyte[] data = new sbyte[20 * 10];
        for (int i = 0; i < data.Length; i++)
        {
            data[i] = i < 20 || i % 20 == 0 ? (sbyte)100 : i % 7 == 0 ? (sbyte)-1 : (sbyte)0;
        }
        return new OccupancyGridMsg { Width = 20, Height = 10, Resolution = 0.05f, OriginX = -0.4, OriginY = 1.5, Data = data };
    }

    /// <summary>
    /// A package folder with a map and a recording.
    /// </summary>
    private string WriteFolder(string manifest, string recording, string name = "package")
    {
        string root = Path.Combine(this.folder, name);
        Directory.CreateDirectory(Path.Combine(root, "drive"));
        Directory.CreateDirectory(Path.Combine(root, "map"));
        File.Copy(CarDataPackageTests.Fixture(manifest), Path.Combine(root, PackageManifest.FileName));
        File.Copy(CarDataPackageTests.Fixture(recording), Path.Combine(root, "drive", "drive_0.mcap"));
        MapServerFile.Save(CarDataPackageTests.Grid(), Path.Combine(root, "map", "room.yaml"), "room.pgm");
        File.WriteAllText(Path.Combine(root, "map", "meta.yaml"), "name: room\nstart_pose: [9.0, 9.0, 0.0]\n");
        return root;
    }

    private string Zip(string root, System.IO.Compression.CompressionLevel level)
    {
        string path = root + ".zip";
        ZipFile.CreateFromDirectory(root, path, level, false);
        return path;
    }

    private static CarRecording ReadAll(string path)
    {
        using (CarDataPackage package = CarDataPackage.Open(path))
        {
            return package.Read();
        }
    }

    [TestCase("recording_none.mcap")]
    [TestCase("recording_lz4.mcap")]
    public void Recording_DecodesToTheValuesWritten(string file)
    {
        CarRecording recording = CarDataPackageTests.ReadAll(this.WriteFolder("manifest.json", file));
        CollectionAssert.IsEmpty(recording.Skipped);
        Assert.IsFalse(recording.IsTruncated);

        Assert.AreEqual(50, recording.Odometry.Count);
        Assert.AreEqual(CarDataPackageTests.start + 0.98, recording.Odometry[49].Time, 1e-6);
        OdometryMsg odometry = recording.Odometry[49].Value;
        Assert.AreEqual("odom", odometry.FrameId);
        Assert.AreEqual("base_link", odometry.ChildFrameId);
        Assert.AreEqual(0.49, odometry.X, 1e-9);
        Assert.AreEqual(0, odometry.Y, 1e-9);
        Assert.AreEqual(0.294, odometry.Yaw, 1e-9);
        Assert.AreEqual(0.5, odometry.LinearX, 1e-9);
        Assert.AreEqual(0.3, odometry.AngularZ, 1e-9);
        Assert.AreEqual(50, recording.IntegratedOdometry.Count);
        Assert.AreEqual(0.01, recording.IntegratedOdometry[3].Value.Y, 1e-9);

        Assert.AreEqual(25, recording.Poses.Count);
        Assert.AreEqual("map", recording.Poses[24].Value.FrameId);
        Assert.AreEqual(2.48, recording.Poses[24].Value.Y, 1e-9);
        Assert.AreEqual(36, recording.Poses[24].Value.Covariance.Length);

        Assert.AreEqual(50, recording.Imu.Count);
        Assert.AreEqual(50, recording.RawImu.Count);
        Assert.AreEqual(0.5f, recording.Imu[7].Value.AngularVelocity.z);
        Assert.AreEqual(-0.2f, recording.Imu[7].Value.LinearAcceleration.y);
        Assert.AreEqual(9.81f, recording.Imu[7].Value.LinearAcceleration.z);

        Assert.AreEqual(0.125f, recording.Drive[10].Value.Speed);
        Assert.AreEqual(-0.25f, recording.Drive[10].Value.SteeringAngle);
        Assert.AreEqual(0.35f, recording.EncoderSpeed[10].Value, 1e-6f);
        Assert.AreEqual(CarDataPackageTests.start + 0.2, recording.EncoderSpeed[10].Time, 1e-6);
        Assert.AreEqual(11.5f, recording.BatteryVoltage[0].Value);
        Assert.AreEqual(1.25f, recording.BatteryCurrent[0].Value);

        Assert.AreEqual(8, recording.Scans.Count);
        LaserScanMsg scan = recording.Scans[0].Value;
        Assert.AreEqual(36, scan.Ranges.Length);
        Assert.AreEqual(1.5f, scan.Ranges[10]);
        Assert.IsFalse(scan.IsValid(5), "infinite range");
        Assert.AreEqual(12f, scan.RangeMax);

        Assert.AreEqual(2, recording.Status.Count);
        Assert.AreEqual("localization", recording.Status[1].Value.Mode);
        Assert.AreEqual("room", recording.Status[1].Value.Map);
        Assert.IsTrue(recording.Status[1].Value.Localized);

        Assert.AreEqual(12, recording.Map.Width);
        Assert.AreEqual(8, recording.Map.Height);
        Assert.AreEqual(-0.25, recording.Map.OriginX, 1e-9);
        Assert.AreEqual(100, recording.Map.At(0, 0));
        Assert.AreEqual(-1, recording.Map.At(3, 2));

        Assert.AreEqual(55, recording.Transforms.Count);
        Assert.AreEqual("laser", recording.StaticTransforms.Single().Child);
        Assert.AreEqual(0.2383, recording.StaticTransforms.Single().Pose.X, 1e-9);
    }

    [Test]
    public void MapPoses_TransformsMatchTheCarsOwnPoses()
    {
        CarRecording recording = CarDataPackageTests.ReadAll(this.WriteFolder("manifest.json", "recording_none.mcap"));
        List<Timed<CarPose>> own = recording.MapPoses();
        Assert.AreEqual(25, own.Count);
        CarPose? first = recording.FirstLocalizedPose(own);
        Assert.IsTrue(first.HasValue);
        Assert.AreEqual(1, first.Value.X, 1e-9);
        Assert.AreEqual(2.22, first.Value.Y, 1e-9, "the pose at 0.44 s, the first after localizing");

        recording.Poses.Clear();
        List<Timed<CarPose>> transformed = recording.MapPoses();
        Assert.AreEqual(50, transformed.Count);
        for (int i = 0; i < own.Count; i++)
        {
            Assert.AreEqual(own[i].Time, transformed[2 * i].Time, 1e-6);
            Assert.AreEqual(own[i].Value.X, transformed[2 * i].Value.X, 1e-9);
            Assert.AreEqual(own[i].Value.Y, transformed[2 * i].Value.Y, 1e-9);
            Assert.AreEqual(own[i].Value.Yaw, transformed[2 * i].Value.Yaw, 1e-9);
        }

        recording.Transforms.Clear();
        CollectionAssert.IsEmpty(recording.MapPoses());
        Assert.IsNull(recording.FirstLocalizedPose(recording.MapPoses()));
    }

    [Test]
    public void Read_OnlyTheTopicsAskedFor_WithProgress()
    {
        string zip = this.Zip(this.WriteFolder("manifest.json", "recording_lz4.mcap"), System.IO.Compression.CompressionLevel.Optimal);
        List<double> progress = new List<double>();
        using (CarDataPackage package = CarDataPackage.Open(zip))
        {
            CarRecording recording = package.Read(new[] { CarRecording.DriveTopic }, new Steps(progress));
            Assert.AreEqual(50, recording.Drive.Count);
            Assert.AreEqual(0, recording.Odometry.Count);
            CollectionAssert.IsOrdered(progress);
            Assert.AreEqual(1, progress.Last());

            using (CancellationTokenSource cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                Assert.Throws<OperationCanceledException>(() => package.Read(null, null, cancelled.Token));
            }
        }
    }

    [Test]
    public void Damage_IsNamedAndCutFilesReadToTheCut()
    {
        byte[] whole = File.ReadAllBytes(CarDataPackageTests.Fixture("recording_none.mcap"));
        string root = this.WriteFolder("manifest.json", "recording_none.mcap");
        string mcap = Path.Combine(root, "drive", "drive_0.mcap");

        File.WriteAllBytes(mcap, whole.Take(whole.Length / 2).ToArray());
        CarRecording cut = CarDataPackageTests.ReadAll(root);
        Assert.IsTrue(cut.IsTruncated);
        Assert.That(cut.Odometry.Count, Is.InRange(5, 45));

        byte[] flipped = (byte[])whole.Clone();
        flipped[5000] ^= 0x40;
        File.WriteAllBytes(mcap, flipped);
        StringAssert.Contains("checksum", Assert.Throws<CarLinkFormatException>(() => CarDataPackageTests.ReadAll(root)).Message);

        File.WriteAllText(mcap, "not a recording at all");
        StringAssert.Contains("not an MCAP file", Assert.Throws<CarLinkFormatException>(() => CarDataPackageTests.ReadAll(root)).Message);

        // Every single-byte change to the lz4 file is either refused or harmless, never a crash
        byte[] packed = File.ReadAllBytes(CarDataPackageTests.Fixture("recording_lz4.mcap"));
        for (int at = 8; at < packed.Length; at += 97)
        {
            byte[] damaged = (byte[])packed.Clone();
            damaged[at] ^= 0xff;
            try
            {
                McapReader reader = new McapReader(new MemoryStream(damaged));
                CarRecording recording = new CarRecording();
                foreach (McapMessage message in reader.Messages())
                {
                    if (CarRecording.TopicTypes.ContainsKey(message.Channel.Topic))
                    {
                        recording.Add(message);
                    }
                }
            }
            catch (CarLinkFormatException)
            {
            }
        }
    }

    [Test]
    public void SplitRecording_ReadsInNumberOrder()
    {
        string root = this.WriteFolder("manifest.json", "recording_none.mcap");
        File.Copy(CarDataPackageTests.Fixture("recording_lz4.mcap"), Path.Combine(root, "drive", "drive_10.mcap"));
        CarRecording recording = CarDataPackageTests.ReadAll(root);
        Assert.AreEqual(100, recording.Odometry.Count);
        for (int i = 1; i < recording.Odometry.Count; i++)
        {
            Assert.LessOrEqual(recording.Odometry[i - 1].Time, recording.Odometry[i].Time);
        }
    }

    [TestCase("\"racecar-data-package\"", "\"other\"", "not a RACECAR data package")]
    [TestCase("\"schema_version\": 1", "\"schema_version\": 2", "newer simulator")]
    [TestCase("\"chunk_compression\": \"none\"", "\"chunk_compression\": \"zstd\"", "zstd")]
    [TestCase("\"storage\": \"mcap\"", "\"storage\": \"sqlite3\"", "bag.storage")]
    [TestCase("\"driver_version\": \"0.9.3\", ", "", "driver_version")]
    [TestCase("\"ros_epoch\"", "\"uptime\"", "time_base")]
    [TestCase("\"path\": \"drive\"", "\"path\": \"../drive\"", "bag.path")]
    [TestCase("\"path\": \"drive\"", "\"path\": \"C:/drive\"", "bag.path")]
    [TestCase("\"path\": \"drive\"", "\"path\": \"elsewhere\"", "no recording in elsewhere")]
    [TestCase("map/room.pgm", "/map/room.pgm", "map.pgm")]
    [TestCase("map/room.pgm", "map/other.pgm", "no map/other.pgm")]
    public void Manifest_RefusedWithTheReason(string from, string to, string reason)
    {
        string root = this.WriteFolder("manifest.json", "recording_none.mcap");
        string path = Path.Combine(root, PackageManifest.FileName);
        string text = File.ReadAllText(path);
        StringAssert.Contains(from, text);
        File.WriteAllText(path, text.Replace(from, to));
        StringAssert.Contains(reason, Assert.Throws<CarLinkFormatException>(() => CarDataPackage.Open(root)).Message);
    }

    [Test]
    public void Open_RefusesOtherFiles()
    {
        string text = Path.Combine(this.folder, "notes.zip");
        File.WriteAllText(text, "not a zip");
        StringAssert.Contains(".zip", Assert.Throws<CarLinkFormatException>(() => CarDataPackage.Open(text)).Message);
        // The failed open let go of the file
        File.Delete(text);

        string empty = Path.Combine(this.folder, "empty");
        Directory.CreateDirectory(empty);
        StringAssert.Contains("manifest.json", Assert.Throws<CarLinkFormatException>(() => CarDataPackage.Open(empty)).Message);
        Assert.Throws<FileNotFoundException>(() => CarDataPackage.Open(Path.Combine(this.folder, "none.zip")));
    }

    [TestCase("map/room.pgm")]
    [TestCase("drive/drive_0.mcap")]
    [TestCase(PackageManifest.FileName)]
    [TestCase(null)]
    public void DamagedZip_SaysDownloadAgain(string damaged)
    {
        string zip = this.Zip(this.WriteFolder("manifest.json", "recording_none.mcap"), System.IO.Compression.CompressionLevel.Optimal);
        byte[] bytes = File.ReadAllBytes(zip);
        // A local file header holds the name 30 bytes in, then the compressed data; the list of files starts PK 1 2
        int at = CarDataPackageTests.Find(bytes, damaged != null ? Encoding.ASCII.GetBytes(damaged) : new byte[] { (byte)'P', (byte)'K', 1, 2 });
        int from = damaged != null ? at + damaged.Length : at;
        for (int i = from; i < from + (damaged != null ? 40 : 4); i++)
        {
            bytes[i] = 0xff;
        }
        File.WriteAllBytes(zip, bytes);

        CarLinkFormatException error = Assert.Throws<CarLinkFormatException>(() =>
        {
            using (CarDataPackage package = CarDataPackage.Open(zip))
            {
                this.library.SaveFromPackage(package);
            }
        });
        Assert.AreEqual("The package is damaged. Download it again.", error.Message);
        Assert.IsTrue(!Directory.Exists(this.library.Root) || Directory.GetDirectories(this.library.Root).Length == 0);
    }

    private static int Find(byte[] data, byte[] wanted)
    {
        for (int i = 0; i <= data.Length - wanted.Length; i++)
        {
            int matched = 0;
            while (matched < wanted.Length && data[i + matched] == wanted[matched])
            {
                matched++;
            }
            if (matched == wanted.Length)
            {
                return i;
            }
        }
        throw new ArgumentException("not found");
    }

    [Test]
    public void World_MatchesAnImportOfTheSameMap()
    {
        string root = this.WriteFolder("manifest.json", "recording_none.mcap");
        CapturedWorld imported = this.library.Import(Path.Combine(root, "map", "room.yaml"));
        CapturedWorld world;
        using (CarDataPackage package = CarDataPackage.Open(this.Zip(root, System.IO.Compression.CompressionLevel.NoCompression)))
        {
            world = this.library.SaveFromPackage(package);
        }
        Assert.AreEqual("room_2", world.Name);
        Assert.AreEqual(imported.GridHash, world.GridHash);

        CapturedWorld read = WorldLibrary.Read(world.Folder);
        Assert.AreEqual(read.GridHash, MapServerFile.GridHash(WorldLibrary.LoadGrid(read)));
        Assert.AreEqual("package", read.SourceKind);
        Assert.AreEqual("racecar-neo-0", read.CarHostname);
        Assert.AreEqual("0.9.3", read.DriverVersion);
        Assert.AreEqual("room", read.SourceMap);
        Assert.AreEqual("drive", read.Package.At("recording.name").AsString());
        Assert.AreEqual(0.0225, read.Package.At("calibration.steering_trim").AsDouble());
        Assert.IsNull(read.Terrain);
        Assert.AreEqual(1, read.StartX, 1e-9, "the first localized pose, not the map's own start");
        Assert.AreEqual(2.22, read.StartY, 1e-9);
        Assert.AreEqual(Math.PI / 2 + 0.132, read.StartYaw, 1e-9);
        CollectionAssert.AreEquivalent(
            new[] { CapturedWorld.FileName, CapturedWorld.MapImage, CapturedWorld.MapYaml, CapturedWorld.MetaFile, SessionRecorder.FileName },
            Directory.GetFiles(world.Folder).Select(Path.GetFileName));

        string[] rows = File.ReadAllLines(Path.Combine(world.Folder, SessionRecorder.FileName));
        Assert.AreEqual(SessionRecorder.Header, rows[0]);
        Assert.That(rows.Length, Is.InRange(9, 12), "ten rows a second");
        string[] last = rows[rows.Length - 1].Split(',');
        Assert.AreEqual("map", last[4]);
        Assert.AreEqual("0.500", last[5]);
        Assert.AreEqual("0.125", last[6]);
        Assert.AreEqual("-0.2500", last[7]);
        Assert.AreEqual("1", last[9]);
        Assert.AreEqual("0", rows[1].Split(',')[9], "not localized at the start");

        read.Terrain = "carpet";
        WorldLibrary.SaveSettings(read);
        CapturedWorld changed = WorldLibrary.Read(world.Folder);
        Assert.AreEqual("carpet", changed.Terrain);
        Assert.AreEqual("drive", changed.Package.At("recording.name").AsString(), "manifest kept");
    }

    [Test]
    public void World_WithoutAMapFile_UsesTheRecordedMap()
    {
        string root = this.WriteFolder("manifest_no_map.json", "recording_lz4.mcap");
        CapturedWorld world;
        using (CarDataPackage package = CarDataPackage.Open(root))
        {
            world = this.library.SaveFromPackage(package, terrains: new TerrainLibrary(Path.Combine(this.library.Root, "..", "Terrain")));
        }
        Assert.IsNull(world.Terrain, "no stop to measure");
        Assert.AreEqual("drive", world.Name);
        Assert.AreEqual(12, world.Width);
        Assert.AreEqual(8, world.Height);
        Assert.AreEqual(2.22, world.StartY, 1e-9);
    }

    [Test]
    public void World_FailureOrCancel_LeavesNothing()
    {
        string root = this.WriteFolder("manifest.json", "recording_none.mcap");
        File.WriteAllText(Path.Combine(root, "map", "room.pgm"), "P5\n20 10\n255\nshort");
        using (CarDataPackage package = CarDataPackage.Open(root))
        {
            Assert.Throws<CarLinkFormatException>(() => this.library.SaveFromPackage(package));
            using (CancellationTokenSource cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                Assert.Throws<OperationCanceledException>(() => this.library.SaveFromPackage(package, null, cancelled.Token));
            }
        }
        Assert.IsTrue(!Directory.Exists(this.library.Root) || Directory.GetDirectories(this.library.Root).Length == 0);
    }

    private sealed class Steps : IProgress<double>
    {
        private readonly List<double> values;

        public Steps(List<double> values)
        {
            this.values = values;
        }

        public void Report(double value)
        {
            this.values.Add(value);
        }
    }
}
