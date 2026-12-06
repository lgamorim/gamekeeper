using System.IO.Abstractions;
using System.Text.Json;

namespace GameKeeper.Core;

/// <summary>
/// Loads <see cref="SyncProfile"/> definitions from a single JSON configuration file. The file
/// holds a <c>profiles</c> array; each entry needs a <c>name</c>, <c>game</c>, and <c>cloud</c>,
/// and may set <c>mode</c> (<c>both</c>/<c>up</c>/<c>down</c>), <c>delete</c>, <c>backup</c>,
/// <c>keepBackups</c>, and <c>include</c>/<c>exclude</c> patterns. Property names are matched
/// case-insensitively, and comments and trailing commas are tolerated, so the file is easy to
/// hand-edit. A missing file yields no profiles; a malformed or invalid file is reported.
/// </summary>
public sealed class JsonProfileStore : IProfileStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly IFileSystem _fileSystem;
    private readonly string _configPath;
    private readonly PathTokenExpander _expander;

    /// <summary>Initializes a new instance.</summary>
    /// <param name="fileSystem">The file system to read the configuration through.</param>
    /// <param name="configPath">The full path to the JSON configuration file.</param>
    /// <param name="expander">Expands <c>%NAME%</c> tokens in the folder paths.</param>
    public JsonProfileStore(IFileSystem fileSystem, string configPath, PathTokenExpander expander)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);
        ArgumentNullException.ThrowIfNull(expander);
        _fileSystem = fileSystem;
        _configPath = configPath;
        _expander = expander;
    }

    /// <inheritdoc/>
    public IReadOnlyList<SyncProfile> LoadAll()
    {
        if (!_fileSystem.File.Exists(_configPath))
        {
            return [];
        }

        ConfigDocument document = Deserialize(_fileSystem.File.ReadAllText(_configPath));

        // Materialized eagerly so an invalid entry is reported up front rather than mid-run,
        // after earlier profiles have already synced.
        return [.. (document.Profiles ?? []).Select(ToProfileAt)];
    }

    private SyncProfile ToProfileAt(ProfileEntry? entry, int index)
    {
        // A stray 'null' in the array is valid JSON but no profile; counted from 1 for people.
        if (entry is null)
        {
            throw new InvalidDataException(
                $"Profile entry {index + 1} in the GameKeeper configuration file is null, not a profile: {_configPath}");
        }

        return ToProfile(entry);
    }

    private ConfigDocument Deserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ConfigDocument>(json, SerializerOptions) ?? new ConfigDocument(null);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The GameKeeper configuration file is not valid JSON: {_configPath}", ex);
        }
    }

    private SyncProfile ToProfile(ProfileEntry entry)
    {
        Require(entry.Name, "name");
        Require(entry.Game, "game");
        Require(entry.Cloud, "cloud");

        // The Require calls above throw unless each of these is present, so they are non-null here.
        return new SyncProfile(
            entry.Name!,
            ExpandPath(entry.Game!, entry.Name!, "game"),
            ExpandPath(entry.Cloud!, entry.Name!, "cloud"),
            ParseMode(entry.Mode),
            entry.Delete ?? false,
            entry.Backup ?? true,
            KeepBackupsOf(entry.KeepBackups),
            entry.Include ?? [],
            entry.Exclude ?? []);
    }

    // A %NAME% token that cannot be resolved is refused rather than passed through: the path
    // would otherwise be taken literally, and for the cloud folder that means creating a real
    // folder called '%NOPE%' and syncing into it.
    private string ExpandPath(string path, string profileName, string field)
    {
        if (_expander.TryExpand(path, out string expanded, out string? unresolved))
        {
            return expanded;
        }

        throw new InvalidDataException(
            $"Profile '{profileName}' in the GameKeeper configuration file uses %{unresolved}% in its "
            + $"'{field}', which is not set on this machine: {_configPath}");
    }

    // Zero is a real setting ("keep every backup"), so an omitted field is the only thing that
    // may fall back to the default. A negative count has no meaning and is refused rather than
    // quietly clamped, matching how --keep-backups treats one on the command line.
    private int KeepBackupsOf(int? keepBackups)
    {
        if (keepBackups is < 0)
        {
            throw new InvalidDataException(
                $"A profile in the GameKeeper configuration file has a negative 'keepBackups': {_configPath}. "
                + "Expected a whole number, 0 to keep every backup.");
        }

        return keepBackups ?? SyncOptions.Default.KeepBackups;
    }

    private void Require(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidDataException(
                $"A profile in the GameKeeper configuration file is missing its '{field}': {_configPath}");
        }
    }

    private static SyncMode ParseMode(string? mode) => (mode ?? "both").Trim().ToLowerInvariant() switch
    {
        "both" => SyncMode.Bidirectional,
        "up" => SyncMode.FirstToSecond,
        "down" => SyncMode.SecondToFirst,
        _ => throw new InvalidDataException(
            $"Unknown sync mode '{mode}' in the GameKeeper configuration file. Expected 'both', 'up', or 'down'."),
    };

    // JSON shapes for deserialization; the domain uses SyncProfile instead.
    private sealed record ConfigDocument(IReadOnlyList<ProfileEntry?>? Profiles);

    private sealed record ProfileEntry(
        string? Name,
        string? Game,
        string? Cloud,
        string? Mode,
        bool? Delete,
        bool? Backup,
        int? KeepBackups,
        IReadOnlyList<string>? Include,
        IReadOnlyList<string>? Exclude);
}
