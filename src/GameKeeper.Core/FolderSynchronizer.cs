using System.Globalization;
using System.IO.Abstractions;

namespace GameKeeper.Core;

/// <summary>
/// Synchronizes two folders by comparing each file's last write time and size against the
/// baseline recorded on the previous run. A copy that changed since then wins; when both
/// changed, the newer one does, and either way a copy that is overwritten while newer than its
/// replacement is backed up first. By default nothing is deleted -
/// a file missing on one side is restored from the other - unless deletions are explicitly
/// propagated, and even then an edit always outlives a delete.
/// </summary>
public sealed class FolderSynchronizer : IFolderSynchronizer
{
    /// <summary>Folder (at each root) that holds backups; never itself synced.</summary>
    private const string BackupsDirectoryName = ".gamekeeper-backups";

    // Kept identical to the state store's staging suffix on purpose: everything the app writes
    // and later swaps into place shares one recognizable, ignorable extension.
    private const string StagingFileSuffix = ".gamekeeper-tmp";

    // Backups are named '<file>.<yyyyMMddHHmmss>.bak'. Writing and pruning share these so the
    // two cannot drift apart and leave old backups unrecognized (and so never reaped).
    private const string BackupStampFormat = "yyyyMMddHHmmss";
    private const string BackupFileExtension = ".bak";

    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    private readonly IFileSystem _fileSystem;
    private readonly ISyncStateStore _stateStore;

    /// <summary>Initializes a synchronizer.</summary>
    /// <param name="fileSystem">The file system the folders live on.</param>
    /// <param name="stateStore">Where the per-pair baseline is kept between runs.</param>
    public FolderSynchronizer(IFileSystem fileSystem, ISyncStateStore stateStore)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(stateStore);
        _fileSystem = fileSystem;
        _stateStore = stateStore;
    }

    /// <inheritdoc/>
    public SyncResult Synchronize(string firstFolder, string secondFolder, SyncOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(firstFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(secondFolder);
        options ??= SyncOptions.Default;

        // Everything downstream, including the state key, works on the normalized roots. A
        // trailing separator is trimmed (a drive root keeps its own), so 'C:\cloud' and
        // 'C:\cloud\' are recognized as the same folder.
        string firstRoot = _fileSystem.Path.TrimEndingDirectorySeparator(_fileSystem.Path.GetFullPath(firstFolder));
        string secondRoot = _fileSystem.Path.TrimEndingDirectorySeparator(_fileSystem.Path.GetFullPath(secondFolder));

        // Checked before anything on disk is touched: a folder paired with itself, or with a
        // folder inside it, would be copied into itself - one level deeper on every run.
        if (OverlapOf(firstRoot, secondRoot) is { } overlap)
        {
            throw new OverlappingFoldersException(firstRoot, secondRoot, overlap);
        }

        // A dry run must not touch the disk at all; enumeration below tolerates a folder that
        // does not exist yet, so a real run can still preview copies into a missing root.
        if (!options.DryRun)
        {
            _fileSystem.Directory.CreateDirectory(firstRoot);
            _fileSystem.Directory.CreateDirectory(secondRoot);
        }

        var filter = new PathFilter(options.IncludePatterns, options.ExcludePatterns);

        SyncManifest baseline = _stateStore.Load(firstRoot, secondRoot);
        Dictionary<string, string> firstFiles = EnumerateRelativeFiles(firstRoot, filter);
        Dictionary<string, string> secondFiles = EnumerateRelativeFiles(secondRoot, filter);

        var outcomes = new List<SyncedFile>();
        var newBaseline = new List<FileState>();
        var deletions = new DeletionBudget(options.DeletionLimit);
        int trackedFiles = 0;

        foreach (string relativePath in AllPaths(firstFiles, secondFiles, baseline, filter))
        {
            LiveFile? first = LiveFileAt(firstFiles, relativePath);
            LiveFile? second = LiveFileAt(secondFiles, relativePath);
            if (baseline.TryGet(relativePath, out FileState? baseEntry))
            {
                trackedFiles++;
            }

            // A file that cannot exist on the other side, because a folder there has its
            // name, is neither copied nor deleted: either would fail, and a failure here used
            // to end the run before the baseline was saved, every run. The path keeps its
            // baseline record until the user renames one of the two.
            Reconciliation outcome = IsNameClash(relativePath, first, second, firstRoot, secondRoot)
                ? new Reconciliation(SyncAction.Blocked, false, baseEntry)
                : options.Mode == SyncMode.Bidirectional
                    ? ReconcileTwoWay(relativePath, first, second, baseEntry, firstRoot, secondRoot, options, deletions)
                    : ReconcileOneWay(relativePath, first, second, baseEntry, firstRoot, secondRoot, options, deletions);

            if (outcome.Entry is not null)
            {
                newBaseline.Add(outcome.Entry);
            }

            // A path gone from both sides produces no row at all; everything else is reported.
            if (outcome.Action != SyncAction.None || outcome.Entry is not null)
            {
                outcomes.Add(new SyncedFile(relativePath, outcome.Action, outcome.Conflict));
            }
        }

        // A file outside today's filters is left alone, and so is its record: narrowing the
        // filters for one run, even by mistake, must not lose what was last synced, or the next
        // run would take a file deleted on one side for a new one on the other and copy it back.
        newBaseline.AddRange(baseline.Files.Where(entry => IsExcludedFile(entry.RelativePath, filter)));

        if (!options.DryRun)
        {
            RemoveFoldersEmptiedByDeletions(firstRoot, secondRoot, FoldersOf(outcomes, SyncAction.DeletedFromFirst));
            RemoveFoldersEmptiedByDeletions(secondRoot, firstRoot, FoldersOf(outcomes, SyncAction.DeletedFromSecond));
        }

        FolderMirroring folders = ReplicateEmptyDirectories(firstRoot, secondRoot, options, filter, outcomes);

        // Saved once, at the end: a run that fails mid-copy records nothing, so rerunning it
        // is always safe. A dry run reports what would happen but must not disturb the
        // persisted baseline.
        if (!options.DryRun)
        {
            _stateStore.Save(firstRoot, secondRoot, new SyncManifest(newBaseline));
        }

        return new SyncResult(outcomes)
        {
            TrackedFiles = trackedFiles,
            FoldersCreatedInFirst = folders.IntoFirst.Created,
            FoldersCreatedInSecond = folders.IntoSecond.Created,
            FoldersBlockedInFirst = folders.IntoFirst.Blocked,
            FoldersBlockedInSecond = folders.IntoSecond.Blocked,
        };
    }

    private bool IsNameClash(string relativePath, LiveFile? first, LiveFile? second, string firstRoot, string secondRoot) =>
        (first is not null && IsFileBlockedOn(secondRoot, relativePath))
        || (second is not null && IsFileBlockedOn(firstRoot, relativePath));

    // Whether a file at the relative path cannot exist under the root: a folder has its name,
    // or a file has the name of one of its folders.
    private bool IsFileBlockedOn(string root, string relativePath) =>
        _fileSystem.Directory.Exists(_fileSystem.Path.Combine(root, relativePath))
        || HasFileInAnyFolderOf(root, relativePath);

    // Whether a folder at the relative path cannot exist under the root: a file has its name,
    // or the name of one of its parent folders.
    private bool IsFolderBlockedOn(string root, string relativePath) =>
        _fileSystem.File.Exists(_fileSystem.Path.Combine(root, relativePath))
        || HasFileInAnyFolderOf(root, relativePath);

    private bool HasFileInAnyFolderOf(string root, string relativePath)
    {
        for (string? folder = _fileSystem.Path.GetDirectoryName(relativePath);
            !string.IsNullOrEmpty(folder);
            folder = _fileSystem.Path.GetDirectoryName(folder))
        {
            if (_fileSystem.File.Exists(_fileSystem.Path.Combine(root, folder)))
            {
                return true;
            }
        }

        return false;
    }

    private Reconciliation ReconcileTwoWay(
        string relativePath,
        LiveFile? first,
        LiveFile? second,
        FileState? baseEntry,
        string firstRoot,
        string secondRoot,
        SyncOptions options,
        DeletionBudget deletions)
    {
        Change firstChange = Classify(first, baseEntry, baseEntry?.FirstWriteTimeUtc, options.TimestampTolerance);
        Change secondChange = Classify(second, baseEntry, baseEntry?.SecondWriteTimeUtc, options.TimestampTolerance);

        // Every '!' below is safe: Classify returns Created, Modified or Unchanged only for a
        // live file, and each arm reads only the sides whose change is one of those - the
        // compiler cannot see that link between the change and the value.
        return (firstChange, secondChange) switch
        {
            (Change.Created, Change.Absent) =>
                CopyOutcome(options, first!.Value, relativePath, secondRoot, SyncAction.CopiedToSecond),
            (Change.Absent, Change.Created) =>
                CopyOutcome(options, second!.Value, relativePath, firstRoot, SyncAction.CopiedToFirst),
            (Change.Created, Change.Created) or (Change.Modified, Change.Modified) =>
                ReconcileBothPresent(relativePath, first!.Value, second!.Value, firstRoot, secondRoot, options),
            (Change.Modified, Change.Unchanged) =>
                PropagateChange(relativePath, first!.Value, second!.Value, secondRoot, SyncAction.CopiedToSecond, options),
            (Change.Unchanged, Change.Modified) =>
                PropagateChange(relativePath, second!.Value, first!.Value, firstRoot, SyncAction.CopiedToFirst, options),

            // Delete versus unchanged: propagate the deletion when asked to; otherwise the
            // sync stays additive and the survivor resurrects the file.
            (Change.Deleted, Change.Unchanged) => options.PropagateDeletions
                ? DeleteOutcome(second!.Value, relativePath, secondRoot, SyncAction.DeletedFromSecond, options, deletions)
                : CopyOutcome(options, second!.Value, relativePath, firstRoot, SyncAction.CopiedToFirst),
            (Change.Unchanged, Change.Deleted) => options.PropagateDeletions
                ? DeleteOutcome(first!.Value, relativePath, firstRoot, SyncAction.DeletedFromFirst, options, deletions)
                : CopyOutcome(options, first!.Value, relativePath, secondRoot, SyncAction.CopiedToSecond),

            // Edit versus delete: an edit is never lost to a delete, even with deletions on;
            // choosing the edit over the delete is a conflict resolution worth flagging.
            (Change.Modified, Change.Deleted) =>
                CopyOutcome(options, first!.Value, relativePath, secondRoot, SyncAction.CopiedToSecond, conflict: true),
            (Change.Deleted, Change.Modified) =>
                CopyOutcome(options, second!.Value, relativePath, firstRoot, SyncAction.CopiedToFirst, conflict: true),

            // Re-recorded rather than carried over, so a baseline from an older version picks
            // up each side's own timestamp. Unchanged is only ever classified for a live file,
            // so both values are present.
            (Change.Unchanged, Change.Unchanged) =>
                new Reconciliation(SyncAction.None, false, InSync(relativePath, first!.Value, second!.Value)),

            // Both absent or both deleted: the path simply ages out of the baseline.
            _ => new Reconciliation(SyncAction.None, false, null),
        };
    }

    // Only one side changed since the last sync, so the change wins even when it made the file
    // older - restoring an old save is how a rollback reaches the other machine. An older change
    // does overwrite a newer copy, though, so that copy is backed up and the choice flagged.
    private Reconciliation PropagateChange(
        string relativePath,
        LiveFile changed,
        LiveFile other,
        string otherRoot,
        SyncAction action,
        SyncOptions options)
    {
        bool overwritesNewer = other.LastWriteTimeUtc > changed.LastWriteTimeUtc
            && !WithinTolerance(other.LastWriteTimeUtc, changed.LastWriteTimeUtc, options.TimestampTolerance);
        if (!overwritesNewer)
        {
            return CopyOutcome(options, changed, relativePath, otherRoot, action);
        }

        Backup(options, otherRoot, relativePath, other);
        return CopyOutcome(options, changed, relativePath, otherRoot, action, conflict: true);
    }

    private Reconciliation ReconcileBothPresent(
        string relativePath,
        LiveFile first,
        LiveFile second,
        string firstRoot,
        string secondRoot,
        SyncOptions options)
    {
        if (WithinTolerance(first.LastWriteTimeUtc, second.LastWriteTimeUtc, options.TimestampTolerance)
            && first.Length == second.Length)
        {
            // Same moment, same size: treated as the same file. Content is never read - the
            // baseline exists precisely so routine cases stay this cheap.
            return new Reconciliation(SyncAction.None, false, InSync(relativePath, first, second));
        }

        // A genuine conflict: both copies exist and differ. The raw timestamps pick the
        // winner; an exact tie goes to the first (game) folder, since size says nothing
        // about recency. The loser is preserved in its own root's backups before the copy.
        if (first.LastWriteTimeUtc >= second.LastWriteTimeUtc)
        {
            Backup(options, secondRoot, relativePath, second);
            return CopyOutcome(options, first, relativePath, secondRoot, SyncAction.CopiedToSecond, conflict: true);
        }

        Backup(options, firstRoot, relativePath, first);
        return CopyOutcome(options, second, relativePath, firstRoot, SyncAction.CopiedToFirst, conflict: true);
    }

    private Reconciliation ReconcileOneWay(
        string relativePath,
        LiveFile? first,
        LiveFile? second,
        FileState? baseEntry,
        string firstRoot,
        string secondRoot,
        SyncOptions options,
        DeletionBudget deletions)
    {
        bool up = options.Mode == SyncMode.FirstToSecond;
        LiveFile? source = up ? first : second;
        LiveFile? destination = up ? second : first;
        string destinationRoot = up ? secondRoot : firstRoot;
        SyncAction copyAction = up ? SyncAction.CopiedToSecond : SyncAction.CopiedToFirst;
        SyncAction deleteAction = up ? SyncAction.DeletedFromSecond : SyncAction.DeletedFromFirst;

        // Whether the destination's own copy changed since the last sync decides whether
        // replacing or deleting it destroys something the baseline cannot explain.
        Change destinationChange = Classify(
            destination,
            baseEntry,
            up ? baseEntry?.SecondWriteTimeUtc : baseEntry?.FirstWriteTimeUtc,
            options.TimestampTolerance);

        if (source is not { } sourceFile)
        {
            // Source absent. If the baseline had it, the source side deleted it and the
            // deletion may propagate - unless the destination was edited since, because an
            // edit always outlives a delete; that refusal is flagged. Otherwise a
            // destination-only file is outside the source's authority and is left alone but
            // reported, so the run does not pretend the pair is in sync.
            if (baseEntry is not null && destination is { } deletedDestination && options.PropagateDeletions)
            {
                return destinationChange == Change.Unchanged
                    ? DeleteOutcome(deletedDestination, relativePath, destinationRoot, deleteAction, options, deletions)
                    : new Reconciliation(SyncAction.Skipped, true, baseEntry);
            }

            return destination is not null
                ? new Reconciliation(SyncAction.Skipped, false, baseEntry)
                : new Reconciliation(SyncAction.None, false, null);
        }

        if (destination is not { } destinationFile)
        {
            return CopyOutcome(options, sourceFile, relativePath, destinationRoot, copyAction);
        }

        if (WithinTolerance(sourceFile.LastWriteTimeUtc, destinationFile.LastWriteTimeUtc, options.TimestampTolerance))
        {
            // Same moment: same size means in sync; a size mismatch means the copies
            // diverged. The source is authoritative in a one-way run, but the timestamps
            // cannot justify the overwrite, so it is flagged as a conflict and the
            // destination copy is backed up first.
            if (sourceFile.Length == destinationFile.Length)
            {
                return new Reconciliation(
                    SyncAction.None,
                    false,
                    up
                        ? InSync(relativePath, sourceFile, destinationFile)
                        : InSync(relativePath, destinationFile, sourceFile));
            }

            Backup(options, destinationRoot, relativePath, destinationFile);
            return CopyOutcome(options, sourceFile, relativePath, destinationRoot, copyAction, conflict: true);
        }

        if (destinationFile.LastWriteTimeUtc >= sourceFile.LastWriteTimeUtc)
        {
            // The destination is newer but this direction may not touch the source, so the
            // pair stays out of sync - reported as skipped rather than blending into
            // up to date. The baseline still records the source's view of the file, and leaves
            // the destination's own timestamp unknown: it is not in sync, so a later overwrite
            // must still see it as changed.
            FileState sourceView = StateOf(relativePath, sourceFile);
            return new Reconciliation(
                SyncAction.Skipped,
                false,
                up
                    ? sourceView with { FirstWriteTimeUtc = sourceFile.LastWriteTimeUtc }
                    : sourceView with { SecondWriteTimeUtc = sourceFile.LastWriteTimeUtc });
        }

        if (destinationChange == Change.Unchanged)
        {
            return CopyOutcome(options, sourceFile, relativePath, destinationRoot, copyAction);
        }

        // The destination also changed since the last sync (or was never synced). The source
        // is authoritative, but this is the one-way counterpart of a two-way conflict: the
        // destination's copy is backed up before it is replaced, and the overwrite flagged.
        Backup(options, destinationRoot, relativePath, destinationFile);
        return CopyOutcome(options, sourceFile, relativePath, destinationRoot, copyAction, conflict: true);
    }

    // A side is compared with its own recorded timestamp exactly: the same file on the same file
    // system has no rounding to absorb, so any move is an edit. The tolerance applies only when
    // that timestamp is unknown and the shared one stands in for it.
    private static Change Classify(LiveFile? live, FileState? baseEntry, DateTime? recordedSideTime, TimeSpan tolerance)
    {
        if (live is not { } liveFile)
        {
            return baseEntry is null ? Change.Absent : Change.Deleted;
        }

        if (baseEntry is null)
        {
            return Change.Created;
        }

        bool sameMoment = recordedSideTime is { } sideTime
            ? liveFile.LastWriteTimeUtc == sideTime
            : WithinTolerance(liveFile.LastWriteTimeUtc, baseEntry.LastWriteTimeUtc, tolerance);
        bool differs = !sameMoment || liveFile.Length != baseEntry.Length;
        return differs ? Change.Modified : Change.Unchanged;
    }

    private static bool WithinTolerance(DateTime a, DateTime b, TimeSpan tolerance)
    {
        return (a - b).Duration() <= tolerance;
    }

    private static FileState StateOf(string relativePath, LiveFile file)
    {
        return new FileState(relativePath, file.LastWriteTimeUtc, file.Length);
    }

    private static FileState InSync(string relativePath, LiveFile first, LiveFile second)
    {
        return StateOf(relativePath, first) with
        {
            FirstWriteTimeUtc = first.LastWriteTimeUtc,
            SecondWriteTimeUtc = second.LastWriteTimeUtc,
        };
    }

    private Reconciliation CopyOutcome(
        SyncOptions options,
        LiveFile source,
        string relativePath,
        string destinationRoot,
        SyncAction action,
        bool conflict = false)
    {
        // The copy is stamped with the source's timestamp, but the destination's file system
        // may round it, so that side records what it actually holds.
        DateTime destinationTime = source.LastWriteTimeUtc;
        if (!options.DryRun)
        {
            string destinationPath = _fileSystem.Path.Combine(destinationRoot, relativePath);
            CopyFile(source, destinationPath);
            destinationTime = _fileSystem.File.GetLastWriteTimeUtc(destinationPath);
        }

        bool toSecond = action == SyncAction.CopiedToSecond;
        FileState entry = StateOf(relativePath, source) with
        {
            FirstWriteTimeUtc = toSecond ? source.LastWriteTimeUtc : destinationTime,
            SecondWriteTimeUtc = toSecond ? destinationTime : source.LastWriteTimeUtc,
        };
        return new Reconciliation(action, conflict, entry);
    }

    private Reconciliation DeleteOutcome(
        LiveFile victim,
        string relativePath,
        string victimRoot,
        SyncAction action,
        SyncOptions options,
        DeletionBudget deletions)
    {
        // Spent before anything is touched, so a run over its limit stops with every deletion
        // it did make within the limit and nothing half-done.
        deletions.Spend();
        Backup(options, victimRoot, relativePath, victim);
        if (!options.DryRun)
        {
            ClearReadOnly(victim.FullPath);
            _fileSystem.File.Delete(victim.FullPath);
        }

        // A propagated deletion is never a conflict, and the path drops out of the baseline
        // because it no longer exists anywhere.
        return new Reconciliation(action, false, null);
    }

    // Called only where something that exists is about to be destroyed: the loser of a
    // conflict overwrite, a newer copy overwritten by an older change, or the victim of a
    // propagated deletion. Routine copies and
    // edit-versus-delete conflicts destroy nothing the baseline cannot explain, so they must
    // NOT back up - resist centralizing this into CopyOutcome.
    private void Backup(SyncOptions options, string victimRoot, string relativePath, LiveFile victim)
    {
        if (options.DryRun || !options.CreateBackups || !_fileSystem.File.Exists(victim.FullPath))
        {
            return;
        }

        string backupPath = ResolveBackupPath(victimRoot, relativePath, victim);
        string? backupDirectory = _fileSystem.Path.GetDirectoryName(backupPath);
        if (!string.IsNullOrEmpty(backupDirectory))
        {
            _fileSystem.Directory.CreateDirectory(backupDirectory);
        }

        // A plain copy, not the staged one: a torn backup of an already-doomed file is
        // acceptable, and the backup tree is excluded from sync so a partial file there can
        // never propagate. The backup carries the victim's exact timestamp, which is how a
        // later run recognizes it as a backup of the same version - and a backup of the same
        // version is left as it is, which also spares one the user marked read-only.
        if (!_fileSystem.File.Exists(backupPath))
        {
            _fileSystem.File.Copy(victim.FullPath, backupPath);
            ClearReadOnly(backupPath);
            _fileSystem.File.SetLastWriteTimeUtc(backupPath, victim.LastWriteTimeUtc);
        }

        if (!string.IsNullOrEmpty(backupDirectory))
        {
            PruneBackups(backupDirectory, _fileSystem.Path.GetFileName(relativePath), options.KeepBackups, backupPath);
        }
    }

    // The stamp is the victim's own last write time, so backups need no clock and a second
    // backup of the same unchanged version simply replaces the first. A different version can
    // share the stamp (two saves within one second), and must not be overwritten: the new
    // backup then takes the next free second, which keeps the documented naming.
    private string ResolveBackupPath(string victimRoot, string relativePath, LiveFile victim)
    {
        for (DateTime stampTime = victim.LastWriteTimeUtc; ; stampTime = stampTime.AddSeconds(1))
        {
            string stamp = stampTime.ToString(BackupStampFormat, CultureInfo.InvariantCulture);
            string candidate = _fileSystem.Path.Combine(
                victimRoot, BackupsDirectoryName, $"{relativePath}.{stamp}{BackupFileExtension}");
            if (!_fileSystem.File.Exists(candidate) || IsBackupOf(candidate, victim))
            {
                return candidate;
            }
        }
    }

    private bool IsBackupOf(string backupPath, LiveFile victim)
    {
        return _fileSystem.File.GetLastWriteTimeUtc(backupPath) == victim.LastWriteTimeUtc
            && _fileSystem.FileInfo.New(backupPath).Length == victim.Length;
    }

    /// <summary>
    /// Removes the oldest backups of one file once more than <paramref name="keep"/> exist,
    /// never the one just written: it is the only copy of what this run destroyed, even when
    /// its stamp sorts below the others. A read-only backup is one the user chose to keep, so
    /// it is neither removed nor counted. Pruning is housekeeping: a backup it cannot remove,
    /// such as one another program holds open, is left for a later run rather than failing
    /// this one.
    /// </summary>
    private void PruneBackups(string backupDirectory, string subject, int keep, string justWritten)
    {
        if (keep <= 0 || string.IsNullOrEmpty(subject))
        {
            return;
        }

        string[] stale =
        [
            .. _fileSystem.Directory
                .EnumerateFiles(backupDirectory, $"{subject}.*{BackupFileExtension}")
                .Where(path => !PathComparer.Equals(path, justWritten))
                .Where(path => !_fileSystem.File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
                .Select(path => (Path: path, Stamp: StampOf(_fileSystem.Path.GetFileName(path), subject)))
                // A name whose stamp cannot be read is not one of ours, so it is not ours to
                // delete - the backups folder is the user's to keep other things in.
                .Where(candidate => candidate.Stamp is not null)
                // yyyyMMddHHmmss sorts lexicographically in chronological order, so ordering
                // newest-first needs no date parsing and no clock.
                .OrderByDescending(candidate => candidate.Stamp, StringComparer.Ordinal)
                .Skip(keep - 1)
                .Select(candidate => candidate.Path),
        ];

        foreach (string path in stale)
        {
            try
            {
                _fileSystem.File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    // Reads the timestamp out of '<subject>.<yyyyMMddHHmmss>.bak', or null if the name does
    // not have exactly that shape.
    private static string? StampOf(string fileName, string subject)
    {
        if (!fileName.StartsWith($"{subject}.", StringComparison.OrdinalIgnoreCase)
            || !fileName.EndsWith(BackupFileExtension, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        int start = subject.Length + 1;
        int length = fileName.Length - start - BackupFileExtension.Length;
        if (length != BackupStampFormat.Length)
        {
            return null;
        }

        string stamp = fileName.Substring(start, length);
        return stamp.All(char.IsAsciiDigit) ? stamp : null;
    }

    private void CopyFile(LiveFile source, string destinationPath)
    {
        string? destinationDirectory = _fileSystem.Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(destinationDirectory))
        {
            _fileSystem.Directory.CreateDirectory(destinationDirectory);
        }

        // The staging file sits beside the destination so the final move is a same-volume
        // rename: an interrupted run leaves either the old file or the new one, never a
        // truncated hybrid. The timestamp is stamped before the swap for the same reason - a
        // fresh mtime on a half-copied file would make it look newer than the intact source.
        // It is the timestamp seen when the source was scanned, never one re-read after the
        // copy: if the game saved mid-copy, the bytes may be stale, and only the older stamp
        // makes the next run notice and copy again.
        string stagingPath = destinationPath + StagingFileSuffix;
        try
        {
            _fileSystem.File.Copy(source.FullPath, stagingPath, overwrite: true);

            // File.Copy carries a read-only source's flag over, and Windows refuses to
            // replace or delete a read-only file, so the copy would block every later update.
            ClearReadOnly(stagingPath);
            _fileSystem.File.SetLastWriteTimeUtc(stagingPath, source.LastWriteTimeUtc);

            // A destination that is read-only already - left by an earlier version, or marked
            // by the user - is replaced all the same: whatever this run destroys was backed
            // up first, and a routine update replaces only the version last synced.
            if (_fileSystem.File.Exists(destinationPath))
            {
                ClearReadOnly(destinationPath);
            }

            _fileSystem.File.Move(stagingPath, destinationPath, overwrite: true);
        }
        catch
        {
            DiscardStagingFile(stagingPath);
            throw;
        }
    }

    private void ClearReadOnly(string path)
    {
        FileAttributes attributes = _fileSystem.File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReadOnly))
        {
            _fileSystem.File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        }
    }

    private void DiscardStagingFile(string stagingPath)
    {
        // Best effort only: cleanup must never mask the failure that brought us here.
        try
        {
            if (_fileSystem.File.Exists(stagingPath))
            {
                _fileSystem.File.Delete(stagingPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private FolderMirroring ReplicateEmptyDirectories(
        string firstRoot,
        string secondRoot,
        SyncOptions options,
        PathFilter filter,
        List<SyncedFile> outcomes)
    {
        var none = new MirroredFolders([], []);
        if (!options.ReplicateEmptyDirectories)
        {
            return new FolderMirroring(none, none);
        }

        // A folder whose files this run deleted from one side, because the other side deleted
        // them, was deleted on that other side: mirroring it back would undo the deletion.
        MirroredFolders intoSecond = options.Mode is SyncMode.Bidirectional or SyncMode.FirstToSecond
            ? ReplicateDirectories(
                firstRoot,
                secondRoot,
                filter,
                FoldersOf(outcomes, SyncAction.CopiedToSecond),
                FoldersOf(outcomes, SyncAction.DeletedFromFirst),
                options.DryRun)
            : none;
        MirroredFolders intoFirst = options.Mode is SyncMode.Bidirectional or SyncMode.SecondToFirst
            ? ReplicateDirectories(
                secondRoot,
                firstRoot,
                filter,
                FoldersOf(outcomes, SyncAction.CopiedToFirst),
                FoldersOf(outcomes, SyncAction.DeletedFromSecond),
                options.DryRun)
            : none;
        return new FolderMirroring(intoFirst, intoSecond);
    }

    // A propagated deletion removes files, not the folders they were in, so a folder the
    // other side deleted outright would be left behind here, empty. Such a folder is removed
    // too - deepest first, so a parent emptied by its child's removal goes as well - unless
    // the other side still has it, or it still holds something, such as an excluded file.
    // A folder that cannot be removed is left: it is empty, so nothing is lost.
    private void RemoveFoldersEmptiedByDeletions(string root, string otherRoot, HashSet<string> emptiedFolders)
    {
        foreach (string relativePath in emptiedFolders.OrderByDescending(path => path.Length))
        {
            string folder = _fileSystem.Path.Combine(root, relativePath);
            if (_fileSystem.Directory.Exists(_fileSystem.Path.Combine(otherRoot, relativePath))
                || !_fileSystem.Directory.Exists(folder)
                || _fileSystem.Directory.EnumerateFileSystemEntries(folder).Any())
            {
                continue;
            }

            try
            {
                _fileSystem.Directory.Delete(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    // Every folder holding a file the run acted on in the given way. After copies, such a
    // folder exists on the destination, so it is not an empty folder to mirror; a dry run made
    // no copies, so it needs telling. After deletions, it may have been emptied.
    private HashSet<string> FoldersOf(List<SyncedFile> outcomes, SyncAction action)
    {
        var folders = new HashSet<string>(PathComparer);
        foreach (SyncedFile file in outcomes.Where(f => f.Action == action))
        {
            for (string? folder = _fileSystem.Path.GetDirectoryName(file.RelativePath);
                !string.IsNullOrEmpty(folder);
                folder = _fileSystem.Path.GetDirectoryName(folder))
            {
                folders.Add(folder);
            }
        }

        return folders;
    }

    // Walks every folder, though only the ones missing from the destination - empty folders,
    // as the copies made the rest - are new. The list is collected before anything is created,
    // so the walk never meets its own output. Folders never enter the baseline. A dry run
    // reports the same folders without creating them. A folder a file is in the way of is
    // skipped and reported, with everything inside it: creating it would fail.
    private MirroredFolders ReplicateDirectories(
        string sourceRoot,
        string destinationRoot,
        PathFilter filter,
        HashSet<string> filledByCopies,
        HashSet<string> deletedAtDestination,
        bool dryRun)
    {
        var created = new List<string>();
        var blocked = new List<string>();

        // A dry run touches nothing, so a root may not exist yet.
        if (!_fileSystem.Directory.Exists(sourceRoot))
        {
            return new MirroredFolders(created, blocked);
        }

        string[] relativePaths =
        [
            .. _fileSystem.Directory.EnumerateDirectories(sourceRoot, "*", SearchOption.AllDirectories)
                .Select(directory => _fileSystem.Path.GetRelativePath(sourceRoot, directory))
                .Where(relativePath => !IsExcludedDirectory(relativePath, filter))
                .OrderBy(relativePath => relativePath, PathComparer),
        ];

        foreach (string relativePath in relativePaths)
        {
            string destination = _fileSystem.Path.Combine(destinationRoot, relativePath);
            if (filledByCopies.Contains(relativePath)
                || deletedAtDestination.Contains(relativePath)
                || _fileSystem.Directory.Exists(destination))
            {
                continue;
            }

            if (IsFolderBlockedOn(destinationRoot, relativePath))
            {
                // Path order puts a folder before its contents, so only the outermost is named.
                if (!blocked.Any(outer => IsInside(relativePath, outer)))
                {
                    blocked.Add(relativePath);
                }

                continue;
            }

            if (!dryRun)
            {
                _fileSystem.Directory.CreateDirectory(destination);
            }

            created.Add(relativePath);
        }

        return new MirroredFolders(created, blocked);
    }

    // Compares the normalized roots as text, case-insensitively like Windows. Containment is
    // tested on a separator boundary, so 'C:\game2' is a sibling of 'C:\game', not inside it.
    private FolderOverlap? OverlapOf(string firstRoot, string secondRoot)
    {
        if (PathComparer.Equals(firstRoot, secondRoot))
        {
            return FolderOverlap.SameFolder;
        }

        if (IsInside(secondRoot, firstRoot))
        {
            return FolderOverlap.SecondInsideFirst;
        }

        return IsInside(firstRoot, secondRoot) ? FolderOverlap.FirstInsideSecond : null;
    }

    private bool IsInside(string candidate, string container)
    {
        // A drive root already ends with a separator; any other trimmed root needs one added.
        string prefix = _fileSystem.Path.EndsInDirectorySeparator(container)
            ? container
            : container + _fileSystem.Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private Dictionary<string, string> EnumerateRelativeFiles(string root, PathFilter filter)
    {
        var map = new Dictionary<string, string>(PathComparer);
        if (!_fileSystem.Directory.Exists(root))
        {
            return map;
        }

        foreach (string fullPath in _fileSystem.Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string relativePath = _fileSystem.Path.GetRelativePath(root, fullPath);
            if (!IsExcludedFile(relativePath, filter))
            {
                map[relativePath] = fullPath;
            }
        }

        return map;
    }

    private IEnumerable<string> AllPaths(
        Dictionary<string, string> firstFiles,
        Dictionary<string, string> secondFiles,
        SyncManifest baseline,
        PathFilter filter)
    {
        var paths = new HashSet<string>(firstFiles.Keys, PathComparer);
        paths.UnionWith(secondFiles.Keys);
        foreach (FileState entry in baseline.Files)
        {
            // The live folders are already filtered; only the baseline can still carry a path
            // that is excluded today, and such a path must not be reconciled - it would look
            // deleted. Its record is carried over unchanged instead (see Synchronize).
            if (!IsExcludedFile(entry.RelativePath, filter))
            {
                paths.Add(entry.RelativePath);
            }
        }

        return paths.OrderBy(path => path, PathComparer);
    }

    // A file is skipped if it is one of GameKeeper's own working files - a backup or a staging
    // file left by an interrupted copy - or if the user's include/exclude patterns rule it out.
    private bool IsExcludedFile(string relativePath, PathFilter filter)
    {
        return IsInBackups(relativePath)
            || IsStagingFile(relativePath)
            || !filter.AllowsFile(relativePath);
    }

    // Directories answer to excludes only: an include list names files (say '*.sav'), which no
    // directory would ever match, so applying it here would filter every directory away.
    private bool IsExcludedDirectory(string relativePath, PathFilter filter)
    {
        return IsInBackups(relativePath) || !filter.AllowsDirectory(relativePath);
    }

    private static bool IsStagingFile(string relativePath)
    {
        return relativePath.EndsWith(StagingFileSuffix, StringComparison.OrdinalIgnoreCase);
    }

    private bool IsInBackups(string relativePath)
    {
        int separator = relativePath.IndexOfAny(
            [_fileSystem.Path.DirectorySeparatorChar, _fileSystem.Path.AltDirectorySeparatorChar]);
        string firstSegment = separator < 0 ? relativePath : relativePath[..separator];
        return string.Equals(firstSegment, BackupsDirectoryName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A file as found on disk during enumeration.</summary>
    private readonly record struct LiveFile(string FullPath, DateTime LastWriteTimeUtc, long Length);

    /// <summary>How one side of a pair changed relative to the recorded baseline.</summary>
    private enum Change
    {
        Absent,
        Created,
        Modified,
        Deleted,
        Unchanged,
    }

    /// <summary>One path's outcome: what was done and what the new baseline records for it.</summary>
    private readonly record struct Reconciliation(SyncAction Action, bool Conflict, FileState? Entry);

    private readonly record struct MirroredFolders(IReadOnlyList<string> Created, IReadOnlyList<string> Blocked);

    private readonly record struct FolderMirroring(MirroredFolders IntoFirst, MirroredFolders IntoSecond);

    /// <summary>Counts one run's deletions against its optional limit.</summary>
    private sealed class DeletionBudget(int? limit)
    {
        private int _spent;

        public void Spend()
        {
            if (_spent >= limit)
            {
                throw new DeletionLimitExceededException(limit.Value);
            }

            _spent++;
        }
    }

    private LiveFile? LiveFileAt(Dictionary<string, string> files, string relativePath)
    {
        if (!files.TryGetValue(relativePath, out string? fullPath))
        {
            return null;
        }

        return new LiveFile(
            fullPath,
            _fileSystem.File.GetLastWriteTimeUtc(fullPath),
            _fileSystem.FileInfo.New(fullPath).Length);
    }
}
