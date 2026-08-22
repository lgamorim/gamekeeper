namespace GameKeeper.Core;

/// <summary>
/// A named, reusable synchronization definition: a game/cloud folder pair together with the
/// settings to sync it. Profiles let a user run a sync by name instead of retyping paths and
/// options, and make multi-game setups manageable.
/// </summary>
/// <param name="Name">The profile's human-friendly name.</param>
/// <param name="Game">The local game folder.</param>
/// <param name="Cloud">The shared cloud folder.</param>
/// <param name="Mode">The sync direction.</param>
/// <param name="PropagateDeletions">Whether deletions are propagated across.</param>
/// <param name="CreateBackups">Whether overwritten or deleted files are backed up.</param>
/// <param name="KeepBackups">How many backups to keep per file; zero keeps every one.</param>
/// <param name="Include">Glob patterns a file must match to be synced; empty means all.</param>
/// <param name="Exclude">Glob patterns for paths to leave out of the sync.</param>
public sealed record SyncProfile(
    string Name,
    string Game,
    string Cloud,
    SyncMode Mode,
    bool PropagateDeletions,
    bool CreateBackups,
    int KeepBackups,
    IReadOnlyList<string> Include,
    IReadOnlyList<string> Exclude);
