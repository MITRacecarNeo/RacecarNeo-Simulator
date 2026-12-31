using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;

/// <summary>
/// A data package's manifest.json: which car recorded it, when, and where its files are.
/// </summary>
public sealed class PackageManifest
{
    #region Constants
    public const string FileName = "manifest.json";
    public const string Schema = "racecar-data-package";

    /// <summary>
    /// Newest schema version read.
    /// </summary>
    public const int CurrentVersion = 1;
    #endregion

    #region Public Interface
    public string Created;
    public string RecordingName;
    public string RecordingStart;
    public double Duration;
    public string CarHostname;
    public string DriverVersion;
    public string FirmwareVersion;

    /// <summary>
    /// The recording's folder in the package.
    /// </summary>
    public string BagPath;

    /// <summary>
    /// The map's files in the package; null without a map. MapMeta may be null with one.
    /// </summary>
    public string MapImage;
    public string MapYaml;
    public string MapMeta;

    /// <summary>
    /// The manifest as read.
    /// </summary>
    public CarLinkValue Source;

    /// <exception cref="CarLinkFormatException">Not a package this simulator reads; the message says why.</exception>
    public static PackageManifest Parse(CarLinkValue value)
    {
        if (value["schema"].Kind != CarLinkValueKind.String || value["schema"].AsString() != PackageManifest.Schema)
        {
            throw new CarLinkFormatException("this is not a RACECAR data package");
        }
        if (CarLinkFields.Int(value, "schema_version") > PackageManifest.CurrentVersion)
        {
            throw new CarLinkFormatException("this package needs a newer simulator");
        }
        PackageManifest manifest = new PackageManifest
        {
            Source = value,
            Created = CarLinkFields.String(value, "created"),
            RecordingName = CarLinkFields.String(value, "recording.name"),
            RecordingStart = CarLinkFields.String(value, "recording.start"),
            Duration = CarLinkFields.Double(value, "recording.duration_s"),
            CarHostname = CarLinkFields.String(value, "car.hostname"),
            DriverVersion = CarLinkFields.String(value, "driver_version"),
            FirmwareVersion = CarLinkFields.String(value, "firmware_version"),
            BagPath = PackageManifest.SafePath(value, "bag.path"),
        };
        PackageManifest.RequireKind(value, "frames", CarLinkValueKind.List);
        PackageManifest.RequireKind(value, "topics", CarLinkValueKind.List);
        PackageManifest.RequireKind(value, "calibration", CarLinkValueKind.Map);
        PackageManifest.RequireText(value, "time_base", "ros_epoch");
        PackageManifest.RequireText(value, "bag.storage", "mcap");
        string compression = CarLinkFields.String(value, "bag.chunk_compression");
        if (compression != "none" && compression != "lz4")
        {
            throw new CarLinkFormatException($"The recording uses {compression} compression. Record with lz4 or without compression.");
        }
        if (!value["map"].IsNull)
        {
            manifest.MapImage = PackageManifest.SafePath(value, "map.pgm");
            manifest.MapYaml = PackageManifest.SafePath(value, "map.yaml");
            manifest.MapMeta = value.At("map.meta").IsNull ? null : PackageManifest.SafePath(value, "map.meta");
        }
        return manifest;
    }
    #endregion

    /// <summary>
    /// A path that stays inside the package.
    /// </summary>
    private static string SafePath(CarLinkValue value, string field)
    {
        string path = CarLinkFields.String(value, field).TrimEnd('/');
        bool isSafe = path.Length > 0 && path.IndexOf('\\') < 0 && path.IndexOf(':') < 0;
        foreach (string part in path.Split('/'))
        {
            isSafe &= part.Length > 0 && part != "." && part != "..";
        }
        if (!isSafe)
        {
            throw new CarLinkFormatException($"field '{field}': '{path}' is not a path inside the package");
        }
        return path;
    }

    private static void RequireKind(CarLinkValue value, string field, CarLinkValueKind kind)
    {
        CarLinkValue found = CarLinkFields.Required(value, field);
        if (found.Kind != kind)
        {
            throw new CarLinkFormatException($"field '{field}': unexpected {found.Describe()}");
        }
    }

    private static void RequireText(CarLinkValue value, string field, string expected)
    {
        string found = CarLinkFields.String(value, field);
        if (found != expected)
        {
            throw new CarLinkFormatException($"field '{field}': '{found}' is not supported");
        }
    }
}

/// <summary>
/// A recording exported by the car: a .zip, or the same files in a folder, with manifest.json, the
/// recording, and the map it was made on.
/// </summary>
/// <remarks>
/// Read in place; nothing is unpacked to disk. One thread at a time, any thread.
/// </remarks>
public sealed class CarDataPackage : IDisposable
{
    #region Public Interface
    public PackageManifest Manifest { get; private set; }

    /// <summary>
    /// Full path of the .zip or folder.
    /// </summary>
    public string Location { get; private set; }

    /// <summary>
    /// Opens a package and checks its manifest and that the files it names are there.
    /// </summary>
    /// <exception cref="CarLinkFormatException">Not a readable package; the message says why.</exception>
    /// <exception cref="IOException">The file or folder cannot be read.</exception>
    public static CarDataPackage Open(string path)
    {
        CarDataPackage package = new CarDataPackage { Location = Path.GetFullPath(path) };
        try
        {
            if (Directory.Exists(path))
            {
                package.folder = path;
            }
            else
            {
                package.file = File.OpenRead(path);
                try
                {
                    package.archive = new ZipArchive(package.file, ZipArchiveMode.Read);
                }
                catch (InvalidDataException)
                {
                    throw new CarLinkFormatException("The file is not a complete .zip. Download it again.");
                }
            }
            if (!package.Exists(PackageManifest.FileName))
            {
                throw new CarLinkFormatException("this is not a RACECAR data package (no manifest.json)");
            }
            package.Manifest = PackageManifest.Parse(CarLinkJson.Parse(package.ReadText(PackageManifest.FileName)));
            foreach (string named in new[] { package.Manifest.MapImage, package.Manifest.MapYaml, package.Manifest.MapMeta })
            {
                if (named != null && !package.Exists(named))
                {
                    throw new CarLinkFormatException($"the package has no {named}");
                }
            }
            if (package.Recordings().Count == 0)
            {
                throw new CarLinkFormatException($"the package has no recording in {package.Manifest.BagPath}");
            }
            return package;
        }
        catch (Exception exception)
        {
            package.Dispose();
            if (exception is InvalidDataException)
            {
                // The zip's list of files is damaged
                throw CarDataPackage.Damaged();
            }
            throw;
        }
    }

    /// <summary>
    /// Reads topics of the recording.
    /// </summary>
    /// <param name="topics">Topics wanted; every topic of CarRecording.TopicTypes when null.</param>
    /// <param name="progress">Receives the fraction read, 0 to 1.</param>
    /// <exception cref="CarLinkFormatException">The recording is damaged.</exception>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public CarRecording Read(ICollection<string> topics = null, IProgress<double> progress = null, CancellationToken cancellation = default)
    {
        CarRecording recording = new CarRecording();
        List<string> files = this.Recordings();
        long total = 0;
        foreach (string name in files)
        {
            total += this.Length(name);
        }
        long before = 0;
        HashSet<string> refused = new HashSet<string>();
        double reported = 0;
        foreach (string name in files)
        {
            using (Stream stream = this.OpenFile(name))
            {
                McapReader reader = new McapReader(stream);
                try
                {
                    foreach (McapMessage message in reader.Messages())
                    {
                        cancellation.ThrowIfCancellationRequested();
                        double done = total > 0 ? (double)(before + reader.BytesRead) / total : 0;
                        if (done >= reported + 0.01)
                        {
                            reported = done;
                            progress?.Report(done);
                        }
                        string topic = message.Channel.Topic;
                        recording.Count(message);
                        if (!CarRecording.TopicTypes.TryGetValue(topic, out string type) || (topics != null && !topics.Contains(topic)) || refused.Contains(topic))
                        {
                            continue;
                        }
                        if (message.Channel.Type != type || message.Channel.Encoding != "cdr")
                        {
                            refused.Add(topic);
                            recording.Skipped.Add($"{topic}: recorded as {message.Channel.Type} ({message.Channel.Encoding}), not {type}");
                            continue;
                        }
                        try
                        {
                            recording.Add(message);
                        }
                        catch (CarLinkFormatException exception)
                        {
                            throw new CarLinkFormatException($"{topic}: {exception.Message}");
                        }
                    }
                }
                catch (Exception exception) when (this.IsDamage(exception))
                {
                    throw CarDataPackage.Damaged();
                }
                recording.IsTruncated |= reader.IsTruncated;
            }
            before += this.Length(name);
        }
        recording.Sort();
        progress?.Report(1);
        return recording;
    }

    /// <summary>
    /// The package's map files as a grid, or null without a map.
    /// </summary>
    public OccupancyGridMsg ReadMap()
    {
        return this.Manifest.MapImage == null ? null : MapServerFile.Read(this.ReadText(this.Manifest.MapYaml), this.ReadBytes(this.Manifest.MapImage));
    }

    /// <summary>
    /// A text file of the package.
    /// </summary>
    public string ReadText(string name)
    {
        using (StreamReader reader = new StreamReader(new MemoryStream(this.ReadBytes(name))))
        {
            return reader.ReadToEnd();
        }
    }

    /// <summary>
    /// Copies a file of the package to a new file.
    /// </summary>
    public void CopyFile(string name, string target)
    {
        byte[] data = this.ReadBytes(name);
        using (FileStream copy = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
        {
            copy.Write(data, 0, data.Length);
        }
    }

    public void Dispose()
    {
        this.archive?.Dispose();
        this.file?.Dispose();
    }
    #endregion

    private string folder;
    private FileStream file;
    private ZipArchive archive;

    private CarDataPackage() { }

    /// <summary>
    /// The recording's .mcap files, in name order: a long recording may be split.
    /// </summary>
    private List<string> Recordings()
    {
        List<string> names = new List<string>();
        string prefix = this.Manifest.BagPath + "/";
        if (this.folder != null)
        {
            string bag = Path.Combine(this.folder, this.Manifest.BagPath);
            if (Directory.Exists(bag))
            {
                foreach (string path in Directory.GetFiles(bag))
                {
                    names.Add(prefix + Path.GetFileName(path));
                }
            }
        }
        else
        {
            foreach (ZipArchiveEntry entry in this.archive.Entries)
            {
                if (entry.FullName.StartsWith(prefix, StringComparison.Ordinal) && entry.FullName.IndexOf('/', prefix.Length) < 0)
                {
                    names.Add(entry.FullName);
                }
            }
        }
        names.RemoveAll(name => !name.EndsWith(".mcap", StringComparison.OrdinalIgnoreCase));
        // Splits are numbered without padding (_9, _10): shorter names first
        names.Sort((a, b) => a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b));
        return names;
    }

    private byte[] ReadBytes(string name)
    {
        try
        {
            using (Stream source = this.OpenFile(name))
            using (MemoryStream data = new MemoryStream())
            {
                source.CopyTo(data);
                return data.ToArray();
            }
        }
        catch (Exception exception) when (this.IsDamage(exception))
        {
            throw CarDataPackage.Damaged();
        }
    }

    /// <summary>
    /// True for the errors a zip raises when its headers (InvalidDataException) or its compressed
    /// data (IOException) do not decode.
    /// </summary>
    private bool IsDamage(Exception exception)
    {
        return this.archive != null && (exception is InvalidDataException || exception is IOException);
    }

    private static CarLinkFormatException Damaged()
    {
        return new CarLinkFormatException("The package is damaged. Download it again.");
    }

    /// <summary>
    /// Whether the package has a file.
    /// </summary>
    public bool Exists(string name)
    {
        return this.folder != null ? File.Exists(Path.Combine(this.folder, name)) : this.archive.GetEntry(name) != null;
    }

    private long Length(string name)
    {
        return this.folder != null ? new FileInfo(Path.Combine(this.folder, name)).Length : this.archive.GetEntry(name).Length;
    }

    private Stream OpenFile(string name)
    {
        return this.folder != null ? File.OpenRead(Path.Combine(this.folder, name)) : this.archive.GetEntry(name).Open();
    }
}
