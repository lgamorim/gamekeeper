using System.IO.Abstractions;

namespace GameKeeper.App;

/// <summary>
/// Where GameKeeper keeps the profile config file and the sync-state manifests.
/// </summary>
/// <remarks>
/// Resolution order, applied independently to each location: an explicit path supplied on the
/// command line wins; otherwise a portable data folder sitting next to the executable is used
/// if present; otherwise the per-user app-data folders. The portable folder is opt-in by simply
/// creating it, which keeps a copy of the tool entirely self-contained (and its data visible)
/// without disturbing installs that already store state under app data.
/// </remarks>
/// <param name="ConfigPath">Full path to the profile config file.</param>
/// <param name="StateDirectory">Full path to the directory holding sync-state manifests.</param>
public sealed record DataLocations(string ConfigPath, string StateDirectory)
{
    /// <summary>Folder placed next to the executable to opt into portable storage.</summary>
    public const string PortableDirectoryName = "GameKeeper-data";

    private const string AppFolderName = "GameKeeper";
    private const string ConfigFileName = "config.json";
    private const string StateFolderName = "state";

    /// <summary>Resolves both locations.</summary>
    /// <param name="fileSystem">File system used to test for the portable folder.</param>
    /// <param name="executableDirectory">Directory containing the running executable.</param>
    /// <param name="appDataDirectory">The roaming app-data directory.</param>
    /// <param name="localAppDataDirectory">The local app-data directory.</param>
    /// <param name="configPathOverride">Explicit config path, or <see langword="null"/>.</param>
    /// <param name="stateDirectoryOverride">Explicit state directory, or <see langword="null"/>.</param>
    /// <returns>The resolved locations.</returns>
    public static DataLocations Resolve(
        IFileSystem fileSystem,
        string executableDirectory,
        string appDataDirectory,
        string localAppDataDirectory,
        string? configPathOverride,
        string? stateDirectoryOverride)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(executableDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(appDataDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(localAppDataDirectory);

        string portableDirectory = fileSystem.Path.Combine(executableDirectory, PortableDirectoryName);
        bool portable = fileSystem.Directory.Exists(portableDirectory);

        string configPath = Coalesce(
            configPathOverride,
            portable
                ? fileSystem.Path.Combine(portableDirectory, ConfigFileName)
                : fileSystem.Path.Combine(appDataDirectory, AppFolderName, ConfigFileName));

        string stateDirectory = Coalesce(
            stateDirectoryOverride,
            portable
                ? fileSystem.Path.Combine(portableDirectory, StateFolderName)
                : fileSystem.Path.Combine(localAppDataDirectory, AppFolderName, StateFolderName));

        return new DataLocations(configPath, stateDirectory);
    }

    // A blank override is treated as absent rather than as a path, so an empty value from a
    // script or environment variable falls back instead of failing deeper in the stores.
    private static string Coalesce(string? candidate, string fallback) =>
        string.IsNullOrWhiteSpace(candidate) ? fallback : candidate;
}
