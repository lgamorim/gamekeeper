using System.IO.Abstractions;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameKeeper.Core;

/// <summary>
/// Loads <see cref="SyncProfile"/> definitions from a single JSON configuration file. The file
/// holds a <c>profiles</c> array; each entry needs a <c>name</c>, <c>game</c>, and <c>cloud</c>,
/// and may set <c>mode</c> (<c>both</c>/<c>up</c>/<c>down</c>), <c>delete</c>, <c>backup</c>,
/// <c>keepBackups</c>, and <c>include</c>/<c>exclude</c> patterns. Property names are matched
/// case-insensitively, and comments and trailing commas are tolerated, so the file is easy to
/// hand-edit. A missing file yields no profiles, unless it was named explicitly and so must
/// exist; a malformed or invalid file is reported. A setting the schema does not know is
/// ignored with a warning, so a typo is noticed without breaking a file that worked before.
/// <c>%NAME%</c> tokens in the folder paths are left as written: whether one is set depends on
/// the PC a profile runs on, so they are expanded when it runs, not when the file loads.
/// </summary>
public sealed class JsonProfileStore : IProfileStore
{
    private const string KnownProfileSettings = "name, game, cloud, mode, delete, backup, keepBackups, include, exclude";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly IFileSystem _fileSystem;
    private readonly string _configPath;
    private readonly bool _requireFile;

    /// <summary>Initializes a new instance.</summary>
    /// <param name="fileSystem">The file system to read the configuration through.</param>
    /// <param name="configPath">The full path to the JSON configuration file.</param>
    /// <param name="requireFile">
    /// Whether a missing file is an error rather than "no profiles": true for a path the user
    /// named, where a missing file is a typo or an unplugged drive.
    /// </param>
    public JsonProfileStore(IFileSystem fileSystem, string configPath, bool requireFile = false)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);
        _fileSystem = fileSystem;
        _configPath = configPath;
        _requireFile = requireFile;
    }

    /// <inheritdoc/>
    public string Location => _configPath;

    /// <inheritdoc/>
    public ProfileConfiguration LoadAll()
    {
        // A required file that is missing is left to ReadAllText, whose FileNotFoundException
        // names the path.
        if (!_requireFile && !_fileSystem.File.Exists(_configPath))
        {
            return new ProfileConfiguration([], []);
        }

        ConfigDocument document = Deserialize(_fileSystem.File.ReadAllText(_configPath));

        // Materialized eagerly so an invalid entry is reported up front rather than mid-run,
        // after earlier profiles have already synced.
        IReadOnlyList<ProfileEntry?> entries = document.Profiles ?? [];
        SyncProfile[] profiles = [.. entries.Select(ToProfileAt)];
        return new ProfileConfiguration(profiles, UnknownSettingWarnings(document, profiles, entries));
    }

    private List<string> UnknownSettingWarnings(
        ConfigDocument document, SyncProfile[] profiles, IReadOnlyList<ProfileEntry?> entries)
    {
        var warnings = new List<string>();
        foreach (string key in document.UnknownSettings?.Keys ?? Enumerable.Empty<string>())
        {
            warnings.Add(
                $"The GameKeeper configuration file has an unknown setting '{key}', which is ignored; "
                + $"only 'profiles' is read: {_configPath}");
        }

        // Every entry converted without throwing, so each lines up with its profile.
        for (int i = 0; i < profiles.Length; i++)
        {
            foreach (string key in entries[i]?.UnknownSettings?.Keys ?? Enumerable.Empty<string>())
            {
                warnings.Add(
                    $"Profile '{profiles[i].Name}' has an unknown setting '{key}', which is ignored; "
                    + $"a profile may set {KnownProfileSettings}: {_configPath}");
            }
        }

        return warnings;
    }

    // Every message names the profile, the field, and the file, so a mistake can be found in a
    // file with many profiles. A profile is named by its position until its name is known.
    private SyncProfile ToProfileAt(ProfileEntry? entry, int index)
    {
        // Counted from 1 for people.
        string label = $"Profile entry {index + 1}";

        // A stray 'null' in the array is valid JSON but no profile.
        if (entry is null)
        {
            throw Invalid($"{label} in the GameKeeper configuration file is null, not a profile");
        }

        string name = Require(entry.Name, "name", label);
        label = $"Profile '{name}'";
        return new SyncProfile(
            name,
            Require(entry.Game, "game", label),
            Require(entry.Cloud, "cloud", label),
            ParseMode(entry.Mode, label),
            entry.Delete ?? false,
            entry.Backup ?? true,
            KeepBackupsOf(entry.KeepBackups, label),
            entry.Include ?? [],
            entry.Exclude ?? []);
    }

    private ConfigDocument Deserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ConfigDocument>(json, SerializerOptions) ?? new ConfigDocument(null);
        }
        catch (JsonException ex)
        {
            // The same exception covers malformed JSON and a value of the wrong type, so the
            // message gives both, with the place: line and position count from 0, people from 1.
            string where = ex.LineNumber is long line
                ? $" at line {line + 1}" + (ex.BytePositionInLine is long position ? $", position {position + 1}" : "")
                : "";
            string value = string.IsNullOrEmpty(ex.Path) || ex.Path == "$" ? "" : $" ({ex.Path})";
            throw new InvalidDataException(
                $"The GameKeeper configuration file has a problem{where}{value}: either the JSON is malformed "
                + $"or a value has the wrong type, such as text where a list is expected: {_configPath}",
                ex);
        }
    }

    // Zero is a real setting ("keep every backup"), so an omitted field is the only thing that
    // may fall back to the default. A negative count has no meaning and is refused rather than
    // quietly clamped, matching how --keep-backups treats one on the command line.
    private int KeepBackupsOf(int? keepBackups, string label)
    {
        if (keepBackups is < 0)
        {
            throw Invalid(
                $"{label} in the GameKeeper configuration file has a negative 'keepBackups'; expected a "
                + "whole number, 0 to keep every backup");
        }

        return keepBackups ?? SyncOptions.Default.KeepBackups;
    }

    private string Require(string? value, string field, string label) =>
        string.IsNullOrWhiteSpace(value)
            ? throw Invalid($"{label} in the GameKeeper configuration file is missing its '{field}'")
            : value;

    private SyncMode ParseMode(string? mode, string label) => (mode ?? "both").Trim().ToLowerInvariant() switch
    {
        "both" => SyncMode.Bidirectional,
        "up" => SyncMode.FirstToSecond,
        "down" => SyncMode.SecondToFirst,
        _ => throw Invalid(
            $"{label} in the GameKeeper configuration file has an unknown 'mode', '{mode}'; expected "
            + "'both', 'up', or 'down'"),
    };

    private InvalidDataException Invalid(string problem) => new($"{problem}: {_configPath}");

    // JSON shapes for deserialization; the domain uses SyncProfile instead. Members the schema
    // does not name are collected rather than dropped, so they can be reported.
    private sealed record ConfigDocument(IReadOnlyList<ProfileEntry?>? Profiles)
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? UnknownSettings { get; init; }
    }

    private sealed record ProfileEntry(
        string? Name,
        string? Game,
        string? Cloud,
        string? Mode,
        bool? Delete,
        bool? Backup,
        int? KeepBackups,
        IReadOnlyList<string>? Include,
        IReadOnlyList<string>? Exclude)
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? UnknownSettings { get; init; }
    }
}
