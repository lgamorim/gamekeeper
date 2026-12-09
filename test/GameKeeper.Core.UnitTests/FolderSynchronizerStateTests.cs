using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using NSubstitute;
using Xunit;

namespace GameKeeper.Core.UnitTests;

/// <summary>
/// Pins the behaviors that only exist because a baseline is recorded between runs: telling a
/// deletion from a file that never existed, and telling a routine update from a divergence.
/// </summary>
public sealed class FolderSynchronizerStateTests
{
    private const string GameRoot = @"C:\game";
    private const string CloudRoot = @"C:\cloud";
    private const string StateDir = @"C:\state";
    private const string BackupsFolder = ".gamekeeper-backups";

    private static readonly DateTime T1 = new(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime T2 = new(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime T3 = new(2026, 1, 1, 11, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Should_CopyTheEditToTheGame_When_OnlyTheCloudChangedSinceTheLastSync()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\a.dat", "v1", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);
        WriteFile(fileSystem, @"C:\cloud\a.dat", "v2 from the cloud", T2);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal(1, result.CopiedToFirst);
        Assert.Equal(0, result.CopiedToSecond);
        Assert.Equal(0, result.Conflicts);
        Assert.Equal("v2 from the cloud", fileSystem.File.ReadAllText(@"C:\game\a.dat"));
        // A routine update replaces only the version last synced, so nothing is backed up.
        Assert.False(fileSystem.Directory.Exists($@"{GameRoot}\{BackupsFolder}"));
    }

    [Fact]
    public void Should_CopyBothWaysAndWriteTheManifest_When_FirstSyncRuns()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\a.dat", "from game", T1);
        WriteFile(fileSystem, @"C:\cloud\b.dat", "from cloud", T1);
        var synchronizer = CreateSynchronizer(fileSystem);

        synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.True(fileSystem.File.Exists(@"C:\cloud\a.dat"));
        Assert.True(fileSystem.File.Exists(@"C:\game\b.dat"));
        Assert.Contains(fileSystem.AllFiles, f =>
            f.Contains(@"\state\", StringComparison.OrdinalIgnoreCase)
            && f.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Should_ResurrectTheFile_When_OneSideDeletedIt()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "progress", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        fileSystem.File.Delete(@"C:\game\save.dat");
        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal("progress", fileSystem.File.ReadAllText(@"C:\game\save.dat"));
        Assert.Equal(1, result.CopiedToFirst);
        Assert.Equal(0, result.DeletedFromSecond);
    }

    [Fact]
    public void Should_DeleteTheCloudCopy_When_GameDeletedItAndDeletionsAreOn()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "keep-me", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        fileSystem.File.Delete(@"C:\game\save.dat");
        SyncResult result = synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { PropagateDeletions = true });

        Assert.False(fileSystem.File.Exists(@"C:\cloud\save.dat"));
        Assert.Equal(1, result.DeletedFromSecond);
        Assert.Equal(0, result.Conflicts);
        Assert.Contains(fileSystem.AllFiles, f =>
            IsBackup(f, CloudRoot) && fileSystem.File.ReadAllText(f) == "keep-me");
    }

    [Fact]
    public void Should_StillDeleteWithoutBackingUp_When_BackupsAreDisabled()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "keep-me", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        fileSystem.File.Delete(@"C:\game\save.dat");
        synchronizer.Synchronize(
            GameRoot, CloudRoot,
            new SyncOptions { PropagateDeletions = true, CreateBackups = false });

        Assert.False(fileSystem.File.Exists(@"C:\cloud\save.dat"));
        Assert.DoesNotContain(fileSystem.AllFiles, f => f.Contains(BackupsFolder));
    }

    [Fact]
    public void Should_DeleteTheGameCopy_When_CloudDeletedItAndDeletionsAreOn()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "keep-me", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        fileSystem.File.Delete(@"C:\cloud\save.dat");
        SyncResult result = synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { PropagateDeletions = true });

        Assert.False(fileSystem.File.Exists(@"C:\game\save.dat"));
        Assert.Equal(1, result.DeletedFromFirst);
        Assert.Equal(0, result.DeletedFromSecond);
    }

    [Fact]
    public void Should_ForgetThePath_When_ADeletionWasPropagated()
    {
        // Once propagated, the file must not reappear or be re-deleted on the next run.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "keep-me", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        fileSystem.File.Delete(@"C:\game\save.dat");
        synchronizer.Synchronize(GameRoot, CloudRoot, new SyncOptions { PropagateDeletions = true });
        SyncResult third = synchronizer.Synchronize(GameRoot, CloudRoot, new SyncOptions { PropagateDeletions = true });

        Assert.Empty(third.Files);
        Assert.False(fileSystem.File.Exists(@"C:\game\save.dat"));
        Assert.False(fileSystem.File.Exists(@"C:\cloud\save.dat"));
    }

    [Fact]
    public void Should_ReportAllUpToDate_When_SecondRunHasNoChanges()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\a.dat", "from game", T1);
        WriteFile(fileSystem, @"C:\cloud\b.dat", "from cloud", T1);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        SyncResult second = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal(0, second.CopiedToFirst);
        Assert.Equal(0, second.CopiedToSecond);
        Assert.Equal(2, second.UpToDate);
    }

    [Fact]
    public void Should_NotTouchTheFile_When_ItLivesInTheBackupsFolder()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "progress", T1);
        WriteFile(fileSystem, @"C:\game\.gamekeeper-backups\old.bak", "stale", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.True(fileSystem.File.Exists(@"C:\cloud\save.dat"));
        Assert.False(fileSystem.File.Exists(@"C:\cloud\.gamekeeper-backups\old.bak"));
        SyncedFile file = Assert.Single(result.Files);
        Assert.Equal("save.dat", file.RelativePath);
    }

    [Fact]
    public void Should_CopyTheNewerSide_When_BothSidesChangedSinceTheBaseline()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "orig", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        WriteFile(fileSystem, @"C:\game\save.dat", "GAME-WINS", T3);
        WriteFile(fileSystem, @"C:\cloud\save.dat", "cloud-loses", T2);
        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal("GAME-WINS", fileSystem.File.ReadAllText(@"C:\cloud\save.dat"));
        Assert.Equal(1, result.CopiedToSecond);
        Assert.Equal(1, result.Conflicts);

        // The losing cloud copy survives in the cloud folder's backups, stamped with its own
        // last write time (T2), not the moment the backup was taken.
        Assert.Equal("cloud-loses", fileSystem.File.ReadAllText(
            @"C:\cloud\.gamekeeper-backups\save.dat.20260101100000.bak"));
    }

    [Fact]
    public void Should_LetTheGameWin_When_BothChangedToTheSameTimestampWithDifferentLengths()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "orig", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        WriteFile(fileSystem, @"C:\game\save.dat", "GAME-IS-LONGER", T2);
        WriteFile(fileSystem, @"C:\cloud\save.dat", "cloud", T2);
        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal("GAME-IS-LONGER", fileSystem.File.ReadAllText(@"C:\cloud\save.dat"));
        Assert.Equal(1, result.CopiedToSecond);
        Assert.Equal(1, result.Conflicts);
        Assert.Contains(fileSystem.AllFiles, f =>
            IsBackup(f, CloudRoot) && fileSystem.File.ReadAllText(f) == "cloud");
    }

    [Fact]
    public void Should_BackUpTheLoserOnItsOwnRoot_When_TheGameSideLosesAConflict()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "orig", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        WriteFile(fileSystem, @"C:\game\save.dat", "game-loses", T2);
        WriteFile(fileSystem, @"C:\cloud\save.dat", "CLOUD-WINS", T3);
        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal("CLOUD-WINS", fileSystem.File.ReadAllText(@"C:\game\save.dat"));
        Assert.Equal(1, result.Conflicts);
        Assert.Contains(fileSystem.AllFiles, f =>
            IsBackup(f, GameRoot) && fileSystem.File.ReadAllText(f) == "game-loses");
        Assert.DoesNotContain(fileSystem.AllFiles, f => IsBackup(f, CloudRoot));
    }

    [Fact]
    public void Should_CreateTheBackupSubfolder_When_TheConflictedFileIsNested()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\slots\a.sav", "orig", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        WriteFile(fileSystem, @"C:\game\slots\a.sav", "GAME-WINS", T3);
        WriteFile(fileSystem, @"C:\cloud\slots\a.sav", "cloud-loses", T2);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal("cloud-loses", fileSystem.File.ReadAllText(
            @"C:\cloud\.gamekeeper-backups\slots\a.sav.20260101100000.bak"));
    }

    [Fact]
    public void Should_NotBackUp_When_TheOverwriteIsRoutine()
    {
        // Only conflicts and deletions destroy something the baseline cannot explain; a
        // routine update of the unchanged side is the sync working as intended.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "orig", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        WriteFile(fileSystem, @"C:\game\save.dat", "updated", T2);
        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal(1, result.CopiedToSecond);
        Assert.Equal(0, result.Conflicts);
        Assert.DoesNotContain(fileSystem.AllFiles, f => f.Contains(BackupsFolder));
    }

    [Fact]
    public void Should_BackUpTheCloudCopy_When_OneWayOverwritesASameTimeDivergence()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "GAME-IS-LONGER", T1);
        WriteFile(fileSystem, @"C:\cloud\save.dat", "cloud", T1.AddSeconds(1));
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult result = synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { Mode = SyncMode.FirstToSecond });

        Assert.Equal("GAME-IS-LONGER", fileSystem.File.ReadAllText(@"C:\cloud\save.dat"));
        Assert.Equal(1, result.Conflicts);
        Assert.Contains(fileSystem.AllFiles, f =>
            IsBackup(f, CloudRoot) && fileSystem.File.ReadAllText(f) == "cloud");
    }

    [Fact]
    public void Should_ConvergeToUpToDate_When_RunFollowsAResolvedDivergence()
    {
        // No baseline, timestamps within tolerance, different lengths: the first run copies
        // the raw-newer side across; the next run must then see the pair as in sync.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "GAME-IS-LONGER", T2.AddSeconds(1));
        WriteFile(fileSystem, @"C:\cloud\save.dat", "cloud", T2);
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult first = synchronizer.Synchronize(GameRoot, CloudRoot);
        SyncResult second = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal("GAME-IS-LONGER", fileSystem.File.ReadAllText(@"C:\cloud\save.dat"));
        Assert.Equal(1, first.CopiedToSecond);
        Assert.Equal(1, first.Conflicts);
        Assert.Equal(0, second.CopiedToFirst);
        Assert.Equal(0, second.CopiedToSecond);
        Assert.Equal(0, second.Conflicts);
        Assert.Equal(1, second.UpToDate);
    }

    [Fact]
    public void Should_KeepTheEdit_When_TheOtherSideDeletedTheFile()
    {
        // Even with deletions on, an edit is never lost to a delete - but resolving the
        // collision that way is flagged as a conflict.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "orig", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        WriteFile(fileSystem, @"C:\game\save.dat", "edited", T2);
        fileSystem.File.Delete(@"C:\cloud\save.dat");
        SyncResult result = synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { PropagateDeletions = true });

        Assert.Equal("edited", fileSystem.File.ReadAllText(@"C:\cloud\save.dat"));
        Assert.Equal(1, result.CopiedToSecond);
        Assert.Equal(1, result.Conflicts);
        Assert.Equal(0, result.DeletedFromFirst);

        // The deleted side left nothing behind to preserve, so no backup is written.
        Assert.DoesNotContain(fileSystem.AllFiles, f => f.Contains(BackupsFolder));
    }

    [Fact]
    public void Should_DropThePathSilently_When_BothSidesDeletedIt()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "progress", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        fileSystem.File.Delete(@"C:\game\save.dat");
        fileSystem.File.Delete(@"C:\cloud\save.dat");
        SyncResult result = synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { PropagateDeletions = true });

        Assert.Empty(result.Files);
        Assert.Equal(0, result.DeletedFromFirst);
        Assert.Equal(0, result.DeletedFromSecond);
        Assert.False(fileSystem.File.Exists(@"C:\game\save.dat"));
        Assert.False(fileSystem.File.Exists(@"C:\cloud\save.dat"));
    }

    [Fact]
    public void Should_OnlyDeleteFromTheCloud_When_ModeIsUpAndDeletionsAreOn()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\keep.dat", "keep", T1);
        WriteFile(fileSystem, @"C:\game\gone.dat", "gone", T1);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        fileSystem.File.Delete(@"C:\game\gone.dat");
        SyncResult result = synchronizer.Synchronize(
            GameRoot, CloudRoot,
            new SyncOptions { Mode = SyncMode.FirstToSecond, PropagateDeletions = true });

        Assert.False(fileSystem.File.Exists(@"C:\cloud\gone.dat"));
        Assert.True(fileSystem.File.Exists(@"C:\cloud\keep.dat"));
        Assert.Equal(1, result.DeletedFromSecond);
        Assert.Equal(0, result.DeletedFromFirst);
    }

    [Fact]
    public void Should_NotDeleteAnything_When_ModeIsUpAndDeletionsAreOff()
    {
        // One-way with deletions off leaves the orphaned destination file alone, reported as
        // skipped: it is out of the source's authority, not deleted.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\gone.dat", "gone", T1);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        fileSystem.File.Delete(@"C:\game\gone.dat");
        SyncResult result = synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { Mode = SyncMode.FirstToSecond });

        Assert.True(fileSystem.File.Exists(@"C:\cloud\gone.dat"));
        Assert.Equal(0, result.DeletedFromSecond);
        Assert.Equal(1, result.Skipped);
    }

    [Fact]
    public void Should_CopyTheRewrite_When_ASameSizeSaveChangesWithinTheTolerance()
    {
        // The tolerance absorbs rounding between the two file systems; a side compared with its
        // own recorded timestamp has no rounding to absorb, so any move is a real edit.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\slot.sav", "AAAA", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        WriteFile(fileSystem, @"C:\game\slot.sav", "BBBB", T1.AddSeconds(1.5));
        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal(1, result.CopiedToSecond);
        Assert.Equal("BBBB", fileSystem.File.ReadAllText(@"C:\cloud\slot.sav"));
    }

    [Fact]
    public void Should_StayInSync_When_TheDestinationRoundedTheCopiedTimestamp()
    {
        // FAT and exFAT keep timestamps to two seconds; the copy's real timestamp is what the
        // baseline must remember for that side, or the next run would see an edit that is not.
        var inner = new MockFileSystem();
        WriteFile(inner, @"C:\game\slot.sav", "AAAA", T1.AddSeconds(0.5));
        inner.AddDirectory(CloudRoot);
        var synchronizer = new FolderSynchronizer(
            FileSystemThatRoundsTimestamps(inner), new JsonSyncStateStore(inner, StateDir));
        synchronizer.Synchronize(GameRoot, CloudRoot);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.NotEqual(T1.AddSeconds(0.5), inner.File.GetLastWriteTimeUtc(@"C:\cloud\slot.sav"));
        Assert.Equal(1, result.UpToDate);
        Assert.Equal(0, result.CopiedToFirst + result.CopiedToSecond);
    }

    [Fact]
    public void Should_StillTolerateRounding_When_TheBaselineHasNoSideTimestamps()
    {
        // A baseline from an older version records one timestamp for both sides, so a side's
        // rounded copy can only be recognized within the tolerance.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\slot.sav", "AAAA", T1);
        WriteFile(fileSystem, @"C:\cloud\slot.sav", "AAAA", T1.AddSeconds(1));
        var store = new JsonSyncStateStore(fileSystem, StateDir);
        store.Save(GameRoot, CloudRoot, new SyncManifest([new FileState("slot.sav", T1, 4)]));

        SyncResult result = new FolderSynchronizer(fileSystem, store).Synchronize(GameRoot, CloudRoot);

        Assert.Equal(1, result.UpToDate);
    }

    [Fact]
    public void Should_PropagateTheRestoreButBackUpTheNewerCopy_When_GameRestoredAnOlderSave()
    {
        // Restoring an old save is a deliberate change, so it still reaches the other side; but
        // it overwrites a newer copy, so that copy is kept and the choice is flagged.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "latest", T2);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        WriteFile(fileSystem, @"C:\game\save.dat", "restored", T1);
        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal("restored", fileSystem.File.ReadAllText(@"C:\cloud\save.dat"));
        Assert.Equal(1, result.CopiedToSecond);
        Assert.Equal(1, result.Conflicts);
        Assert.Contains(fileSystem.AllFiles, f =>
            IsBackup(f, CloudRoot) && fileSystem.File.ReadAllText(f) == "latest");
    }

    [Fact]
    public void Should_PropagateTheRestoreButBackUpTheNewerCopy_When_CloudRestoredAnOlderSave()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "latest", T2);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        WriteFile(fileSystem, @"C:\cloud\save.dat", "restored", T1);
        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal("restored", fileSystem.File.ReadAllText(@"C:\game\save.dat"));
        Assert.Equal(1, result.CopiedToFirst);
        Assert.Equal(1, result.Conflicts);
        Assert.Contains(fileSystem.AllFiles, f =>
            IsBackup(f, GameRoot) && fileSystem.File.ReadAllText(f) == "latest");
    }

    [Fact]
    public void Should_KeepTheEditedDestination_When_ModeIsDownAndTheCloudDeletedTheFile()
    {
        // An edit outlives a delete in one-way mode too: the game copy changed since the last
        // sync, so the cloud's deletion is not applied to it, and the refusal is flagged.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\slot1.sav", "old", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        fileSystem.File.Delete(@"C:\cloud\slot1.sav");
        WriteFile(fileSystem, @"C:\game\slot1.sav", "new progress", T2);
        SyncResult result = synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { Mode = SyncMode.SecondToFirst, PropagateDeletions = true });

        Assert.Equal("new progress", fileSystem.File.ReadAllText(@"C:\game\slot1.sav"));
        Assert.Equal(0, result.DeletedFromFirst);
        SyncedFile file = Assert.Single(result.Files);
        Assert.Equal(SyncAction.Skipped, file.Action);
        Assert.True(file.Conflict);
    }

    [Fact]
    public void Should_StillDeleteTheUnchangedDestination_When_ModeIsDownAndTheCloudDeletedTheFile()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\slot1.sav", "old", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        fileSystem.File.Delete(@"C:\cloud\slot1.sav");
        SyncResult result = synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { Mode = SyncMode.SecondToFirst, PropagateDeletions = true });

        Assert.False(fileSystem.File.Exists(@"C:\game\slot1.sav"));
        Assert.Equal(1, result.DeletedFromFirst);
        Assert.Equal(0, result.Conflicts);
    }

    [Fact]
    public void Should_BackUpAndFlagTheOverwrite_When_ModeIsUpAndTheCloudCopyAlsoChanged()
    {
        // Both sides changed since the last sync. The source still wins in one-way mode, but
        // the cloud's own progress is destroyed by it, exactly as in a two-way conflict.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "base", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        WriteFile(fileSystem, @"C:\cloud\save.dat", "cloud progress", T2);
        WriteFile(fileSystem, @"C:\game\save.dat", "game progress", T3);
        SyncResult result = synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { Mode = SyncMode.FirstToSecond });

        Assert.Equal("game progress", fileSystem.File.ReadAllText(@"C:\cloud\save.dat"));
        Assert.Equal(1, result.CopiedToSecond);
        Assert.Equal(1, result.Conflicts);
        Assert.Contains(fileSystem.AllFiles, f =>
            IsBackup(f, CloudRoot) && fileSystem.File.ReadAllText(f) == "cloud progress");
    }

    [Fact]
    public void Should_BackUpTheOverwrite_When_ModeIsDownAndAnEarlierRunSkippedTheGameCopy()
    {
        // A copy an earlier one-way run held back as newer was never in sync, so a later
        // overwrite still destroys something the baseline cannot explain.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "base", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);
        WriteFile(fileSystem, @"C:\game\save.dat", "offline progress", T2);
        var down = new SyncOptions { Mode = SyncMode.SecondToFirst };
        Assert.Equal(1, synchronizer.Synchronize(GameRoot, CloudRoot, down).Skipped);

        WriteFile(fileSystem, @"C:\cloud\save.dat", "other machine", T3);
        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot, down);

        Assert.Equal("other machine", fileSystem.File.ReadAllText(@"C:\game\save.dat"));
        Assert.Equal(1, result.Conflicts);
        Assert.Contains(fileSystem.AllFiles, f =>
            IsBackup(f, GameRoot) && fileSystem.File.ReadAllText(f) == "offline progress");
    }

    [Fact]
    public void Should_NotBackUp_When_ModeIsUpAndOnlyTheGameCopyChanged()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "base", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        WriteFile(fileSystem, @"C:\game\save.dat", "progress", T2);
        SyncResult result = synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { Mode = SyncMode.FirstToSecond });

        Assert.Equal(1, result.CopiedToSecond);
        Assert.Equal(0, result.Conflicts);
        Assert.DoesNotContain(fileSystem.AllFiles, f => f.Contains(BackupsFolder));
    }

    [Fact]
    public void Should_ReportHowManyFilesTheBaselineTracked_When_NewFilesAppear()
    {
        // New files were never tracked, so they must not count toward what a run "keeps".
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\a.sav", "a", T1);
        WriteFile(fileSystem, @"C:\game\b.sav", "b", T1);
        WriteFile(fileSystem, @"C:\game\c.sav", "c", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        WriteFile(fileSystem, @"C:\game\d.sav", "d", T2);
        WriteFile(fileSystem, @"C:\game\e.sav", "e", T2);
        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal(3, result.TrackedFiles);
        Assert.Equal(5, result.Files.Count);
    }

    [Fact]
    public void Should_StopBeforeExceedingTheDeletionLimit_When_MoreFilesVanishedThanAllowed()
    {
        // The limit is what the user's preview approved; anything beyond it means the folders
        // changed in between, so the run stops before the first extra deletion.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\a.sav", "a", T1);
        WriteFile(fileSystem, @"C:\game\b.sav", "b", T1);
        WriteFile(fileSystem, @"C:\game\c.sav", "c", T1);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);

        fileSystem.Directory.Delete(GameRoot, recursive: true);
        fileSystem.AddDirectory(GameRoot);

        Assert.Throws<DeletionLimitExceededException>(() => synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { PropagateDeletions = true, DeletionLimit = 1 }));
        Assert.Equal(2, fileSystem.Directory.GetFiles(CloudRoot).Length);
    }

    private static FolderSynchronizer CreateSynchronizer(MockFileSystem fileSystem)
    {
        return new FolderSynchronizer(fileSystem, new JsonSyncStateStore(fileSystem, StateDir));
    }

    // A file system that behaves like the mock except that every timestamp it is asked to set is
    // rounded up to the next even second, as FAT and exFAT store them.
    private static IFileSystem FileSystemThatRoundsTimestamps(MockFileSystem inner)
    {
        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.Path.Returns(inner.Path);
        fileSystem.Directory.Returns(inner.Directory);
        fileSystem.FileInfo.Returns(inner.FileInfo);

        var file = Substitute.For<IFile>();
        file.Exists(Arg.Any<string>()).Returns(call => inner.File.Exists(call.Arg<string>()));
        file.GetLastWriteTimeUtc(Arg.Any<string>())
            .Returns(call => inner.File.GetLastWriteTimeUtc(call.Arg<string>()));
        file.When(f => f.Copy(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>()))
            .Do(call => inner.File.Copy(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<bool>(2)));
        file.When(f => f.SetLastWriteTimeUtc(Arg.Any<string>(), Arg.Any<DateTime>()))
            .Do(call =>
            {
                long twoSeconds = TimeSpan.FromSeconds(2).Ticks;
                long ticks = call.ArgAt<DateTime>(1).Ticks;
                var rounded = new DateTime((ticks + twoSeconds - 1) / twoSeconds * twoSeconds, DateTimeKind.Utc);
                inner.File.SetLastWriteTimeUtc(call.ArgAt<string>(0), rounded);
            });
        file.When(f => f.Delete(Arg.Any<string>()))
            .Do(call => inner.File.Delete(call.Arg<string>()));
        file.When(f => f.Move(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>()))
            .Do(call => inner.File.Move(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<bool>(2)));
        fileSystem.File.Returns(file);

        return fileSystem;
    }

    private static bool IsBackup(string fullPath, string root)
    {
        return fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            && fullPath.Contains(BackupsFolder);
    }

    private static void WriteFile(MockFileSystem fileSystem, string path, string content, DateTime lastWriteUtc)
    {
        fileSystem.AddFile(path, new MockFileData(content) { LastWriteTime = lastWriteUtc });
    }
}
