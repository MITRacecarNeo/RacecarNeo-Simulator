using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// The measured floors on this computer: one JSON file per profile under a root folder
/// (<c>Terrain profiles/</c> in the data directory). File work only; any thread.
/// </summary>
public sealed class TerrainLibrary
{
    #region Constants
    public const string FolderName = "Terrain profiles";
    #endregion

    #region Public Interface
    public string Root { get; }

    /// <summary>
    /// The library in the data directory (-racecarsim-data-dir when given).
    /// </summary>
    public static TerrainLibrary Default
    {
        get { return new TerrainLibrary(Path.Combine(SavedDataManager.DataDirectory, TerrainLibrary.FolderName)); }
    }

    public TerrainLibrary(string root)
    {
        this.Root = root;
    }

    /// <summary>
    /// The profiles that read, by name; a file that does not read is skipped with a warning.
    /// </summary>
    public List<TerrainProfile> List()
    {
        List<TerrainProfile> profiles = new List<TerrainProfile>();
        if (!Directory.Exists(this.Root))
        {
            return profiles;
        }
        foreach (string file in Directory.GetFiles(this.Root, "*.json"))
        {
            try
            {
                TerrainProfile profile = TerrainProfile.Parse(CarLinkJson.Parse(File.ReadAllText(file)));
                profile.Name = Path.GetFileNameWithoutExtension(file);
                profiles.Add(profile);
            }
            catch (Exception exception) when (exception is IOException || exception is CarLinkFormatException || exception is UnauthorizedAccessException)
            {
                Debug.LogWarning($"Terrain profiles: skipped {Path.GetFileName(file)}: {exception.Message}");
            }
        }
        profiles.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return profiles;
    }

    /// <summary>
    /// A profile by name, or null.
    /// </summary>
    public TerrainProfile Find(string name)
    {
        return name == null ? null : this.List().Find(profile => string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Saves a profile under its name, cleaned and given a suffix when another recording has it. A
    /// recording measured before keeps its profile. Returns the profile in the library.
    /// </summary>
    public TerrainProfile Save(TerrainProfile profile)
    {
        TerrainProfile known = this.List().Find(each => each.RecordingName == profile.RecordingName
            && each.RecordingStart == profile.RecordingStart && each.CarHostname == profile.CarHostname);
        if (known != null)
        {
            return known;
        }
        Directory.CreateDirectory(this.Root);
        string clean = WorldLibrary.CleanName(profile.Name);
        string name = clean;
        for (int suffix = 2; File.Exists(this.PathOf(name)); suffix++)
        {
            name = $"{clean}_{suffix}";
        }
        profile.Name = name;
        profile.Created = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        string staging = this.PathOf(name) + ".saving";
        File.WriteAllText(staging, CarLinkJson.WriteIndented(profile.ToValue()), new UTF8Encoding(false));
        File.Move(staging, this.PathOf(name));
        return profile;
    }
    #endregion

    private string PathOf(string name)
    {
        return Path.Combine(this.Root, name + ".json");
    }
}
