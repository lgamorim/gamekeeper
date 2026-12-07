using System.Diagnostics.CodeAnalysis;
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
/// <para>
/// Sync state records what one PC last saw, so in portable mode, where the folder may travel
/// on a USB stick, each PC keeps its state in its own subfolder named after it. Sharing one
/// baseline would make files a PC never had look deleted from it.
/// </para>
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
    /// <param name="machineName">This PC's name, which keys its portable sync state.</param>
    /// <param name="appDataDirectory">The roaming app-data directory, or blank when unknown.</param>
    /// <param name="localAppDataDirectory">The local app-data directory, or blank when unknown.</param>
    /// <param name="configPathOverride">Explicit config path, or <see langword="null"/>.</param>
    /// <param name="stateDirectoryOverride">Explicit state directory, or <see langword="null"/>.</param>
    /// <param name="locations">The resolved locations, when resolution succeeds.</param>
    /// <param name="problem">Why resolution failed and how to fix it, when it does.</param>
    /// <returns>Whether both locations could be resolved.</returns>
    /// <remarks>
    /// An app-data directory matters only when a location actually falls back to it, so an
    /// unknown one is fine in portable mode or when both overrides are given.
    /// </remarks>
    public static bool TryResolve(
        IFileSystem fileSystem,
        string executableDirectory,
        string machineName,
        string appDataDirectory,
        string localAppDataDirectory,
        string? configPathOverride,
        string? stateDirectoryOverride,
        [NotNullWhen(true)] out DataLocations? locations,
        [NotNullWhen(false)] out string? problem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(executableDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(machineName);

        string portableDirectory = fileSystem.Path.Combine(executableDirectory, PortableDirectoryName);
        bool portable = fileSystem.Directory.Exists(portableDirectory);

        string? configPath = Choose(
            configPathOverride,
            portable,
            () => fileSystem.Path.Combine(portableDirectory, ConfigFileName),
            appDataDirectory,
            () => fileSystem.Path.Combine(appDataDirectory, AppFolderName, ConfigFileName));

        string? stateDirectory = Choose(
            stateDirectoryOverride,
            portable,
            () => fileSystem.Path.Combine(portableDirectory, StateFolderName, machineName),
            localAppDataDirectory,
            () => fileSystem.Path.Combine(localAppDataDirectory, AppFolderName, StateFolderName));

        if (configPath is null || stateDirectory is null)
        {
            locations = null;
            problem = "Windows did not report a user app-data folder, so GameKeeper has nowhere to keep "
                + $"its config and sync state. Create a '{PortableDirectoryName}' folder next to "
                + "GameKeeper.exe, or pass both --config and --state-dir.";
            return false;
        }

        locations = new DataLocations(configPath, stateDirectory);
        problem = null;
        return true;
    }

    // A blank override is treated as absent rather than as a path, so an empty value from a
    // script or environment variable falls back instead of failing deeper in the stores. Null
    // means the location would fall back to an app-data directory that is unknown.
    private static string? Choose(
        string? overridePath,
        bool portable,
        Func<string> portablePath,
        string appDataBase,
        Func<string> appDataPath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            return overridePath;
        }

        if (portable)
        {
            return portablePath();
        }

        return string.IsNullOrWhiteSpace(appDataBase) ? null : appDataPath();
    }
}
