using System.IO.Abstractions.TestingHelpers;
using Xunit;

namespace GameKeeper.Core.UnitTests;

/// <summary>
/// Folder mirroring: empty folders on one side are recreated on the other, and what that does
/// is reported - on a dry run too, so the preview shows the whole run.
/// </summary>
public sealed class FolderSynchronizerFolderTests
{
    private const string GameRoot = @"C:\game";
    private const string CloudRoot = @"C:\cloud";
    private const string StateDir = @"C:\state";

    private static readonly DateTime T1 = new(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Should_ReportTheEmptyFolderMirrored_When_OnlyOneSideHasIt(bool dryRun)
    {
        var fileSystem = new MockFileSystem();
        fileSystem.AddDirectory(@"C:\game\screenshots");
        fileSystem.AddDirectory(@"C:\cloud\photos");
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot, new SyncOptions { DryRun = dryRun });

        Assert.Equal(["screenshots"], result.FoldersCreatedInSecond);
        Assert.Equal(["photos"], result.FoldersCreatedInFirst);
        Assert.Equal(!dryRun, fileSystem.Directory.Exists(@"C:\cloud\screenshots"));
        Assert.Equal(!dryRun, fileSystem.Directory.Exists(@"C:\game\photos"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Should_NotReportAFolder_When_ACopyCreatesItAnyway(bool dryRun)
    {
        // The copy into slots\ makes the folder; it is not an empty folder being mirrored, so
        // the preview and the real run agree on leaving it out.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\slots\deep\a.sav", "a");
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot, new SyncOptions { DryRun = dryRun });

        Assert.Empty(result.FoldersCreatedInSecond);
        Assert.Empty(result.FoldersCreatedInFirst);
    }

    [Fact]
    public void Should_NotReportAFolder_When_BothSidesAlreadyHaveIt()
    {
        var fileSystem = new MockFileSystem();
        fileSystem.AddDirectory(@"C:\game\screenshots");
        fileSystem.AddDirectory(@"C:\cloud\screenshots");
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Empty(result.FoldersCreatedInSecond);
        Assert.Empty(result.FoldersCreatedInFirst);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Should_ReportEachNewFolderInPathOrder_When_EmptyFoldersAreNested(bool dryRun)
    {
        var fileSystem = new MockFileSystem();
        fileSystem.AddDirectory(@"C:\game\b\inner");
        fileSystem.AddDirectory(@"C:\game\a");
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot, new SyncOptions { DryRun = dryRun });

        Assert.Equal(["a", "b", @"b\inner"], result.FoldersCreatedInSecond);
    }

    [Fact]
    public void Should_ReportOnlyTheForwardDirection_When_ModeIsOneWay()
    {
        var fileSystem = new MockFileSystem();
        fileSystem.AddDirectory(@"C:\game\game-only");
        fileSystem.AddDirectory(@"C:\cloud\cloud-only");
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult result = synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { Mode = SyncMode.FirstToSecond, DryRun = true });

        Assert.Equal(["game-only"], result.FoldersCreatedInSecond);
        Assert.Empty(result.FoldersCreatedInFirst);
    }

    [Fact]
    public void Should_ReportNothing_When_ADryRunsFoldersDoNotExistYet()
    {
        var fileSystem = new MockFileSystem();
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot, new SyncOptions { DryRun = true });

        Assert.Empty(result.FoldersCreatedInSecond);
        Assert.Empty(result.FoldersCreatedInFirst);
    }

    [Theory]
    [InlineData(SyncMode.Bidirectional, false)]
    [InlineData(SyncMode.Bidirectional, true)]
    [InlineData(SyncMode.FirstToSecond, false)]
    public void Should_ReportTheClashAndSyncTheRest_When_AFolderAndAFileShareAName(SyncMode mode, bool dryRun)
    {
        // Creating either one over the other fails, and used to fail the whole run - every
        // run - before the baseline was saved.
        var fileSystem = new MockFileSystem();
        fileSystem.AddDirectory(@"C:\game\X");
        WriteFile(fileSystem, @"C:\game\keep.sav", "keep");
        WriteFile(fileSystem, @"C:\cloud\X", "a file");
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot, new SyncOptions { Mode = mode, DryRun = dryRun });

        Assert.Equal(["X"], result.FoldersBlockedInSecond);
        Assert.Contains(result.Files, f => f.RelativePath == "X" && f.Action == SyncAction.Blocked);
        Assert.Contains(result.Files, f => f.RelativePath == "keep.sav" && f.Action == SyncAction.CopiedToSecond);
        Assert.True(fileSystem.Directory.Exists(@"C:\game\X"));
        Assert.Equal("a file", fileSystem.File.ReadAllText(@"C:\cloud\X"));
    }

    [Fact]
    public void Should_SaveTheBaseline_When_ARunMeetsANameClash()
    {
        var fileSystem = new MockFileSystem();
        fileSystem.AddDirectory(@"C:\game\X");
        WriteFile(fileSystem, @"C:\game\keep.sav", "keep");
        WriteFile(fileSystem, @"C:\cloud\X", "a file");
        var synchronizer = CreateSynchronizer(fileSystem);

        synchronizer.Synchronize(GameRoot, CloudRoot);
        SyncResult second = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Contains(second.Files, f => f.RelativePath == "keep.sav" && f.Action == SyncAction.None);
    }

    [Fact]
    public void Should_BlockAFile_When_OneOfItsFoldersIsAFileOnTheOtherSide()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\X\a.sav", "a");
        WriteFile(fileSystem, @"C:\cloud\X", "a file");
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Contains(result.Files, f => f.RelativePath == @"X\a.sav" && f.Action == SyncAction.Blocked);
        Assert.Contains(result.Files, f => f.RelativePath == "X" && f.Action == SyncAction.Blocked);
        Assert.Equal("a file", fileSystem.File.ReadAllText(@"C:\cloud\X"));
        Assert.False(fileSystem.File.Exists(@"C:\game\X\X"));
    }

    [Fact]
    public void Should_MirrorNothingInsideIt_When_AFolderIsBlocked()
    {
        var fileSystem = new MockFileSystem();
        fileSystem.AddDirectory(@"C:\game\X\inner\deeper");
        WriteFile(fileSystem, @"C:\cloud\X", "a file");
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot, new SyncOptions { Mode = SyncMode.FirstToSecond });

        Assert.Equal(["X"], result.FoldersBlockedInSecond);
        Assert.Empty(result.FoldersCreatedInSecond);
    }

    [Fact]
    public void Should_KeepTheFilesBaselineRecord_When_AClashBlocksIt()
    {
        // The game copy of X was replaced by a folder. Until that is sorted out, X's history
        // is kept, so the next run after a rename still knows what was synced.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\X", "x");
        fileSystem.AddDirectory(CloudRoot);
        var store = new JsonSyncStateStore(fileSystem, StateDir);
        var synchronizer = new FolderSynchronizer(fileSystem, store);
        synchronizer.Synchronize(GameRoot, CloudRoot);
        fileSystem.File.Delete(@"C:\game\X");
        fileSystem.AddDirectory(@"C:\game\X");

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot, new SyncOptions { PropagateDeletions = true });

        Assert.Contains(result.Files, f => f.RelativePath == "X" && f.Action == SyncAction.Blocked);
        Assert.True(store.Load(GameRoot, CloudRoot).TryGet("X", out _));
        Assert.Equal("x", fileSystem.File.ReadAllText(@"C:\cloud\X"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Should_NotBringBackAFolder_When_ItWasDeletedWithItsFiles(bool dryRun)
    {
        // Deleting the files on the cloud side used to leave cloud\Slot3 behind, empty, and
        // mirroring then recreated game\Slot3: a folder deletion never stuck.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\Slot3\a.sav", "a");
        WriteFile(fileSystem, @"C:\game\Slot3\sub\b.sav", "b");
        WriteFile(fileSystem, @"C:\game\keep.sav", "keep");
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);
        fileSystem.Directory.Delete(@"C:\game\Slot3", recursive: true);

        SyncResult result = synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { PropagateDeletions = true, DryRun = dryRun });

        Assert.Equal(2, result.DeletedFromSecond);
        Assert.Empty(result.FoldersCreatedInFirst);
        Assert.False(fileSystem.Directory.Exists(@"C:\game\Slot3"));
        Assert.Equal(dryRun, fileSystem.Directory.Exists(@"C:\cloud\Slot3"));
    }

    [Fact]
    public void Should_KeepTheFolder_When_ItStillHoldsAFileOutsideTheSync()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\Slot3\a.sav", "a");
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        var options = new SyncOptions { PropagateDeletions = true, ExcludePatterns = ["*.log"] };
        synchronizer.Synchronize(GameRoot, CloudRoot, options);
        WriteFile(fileSystem, @"C:\cloud\Slot3\debug.log", "log");
        fileSystem.Directory.Delete(@"C:\game\Slot3", recursive: true);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot, options);

        Assert.Equal(1, result.DeletedFromSecond);
        Assert.True(fileSystem.File.Exists(@"C:\cloud\Slot3\debug.log"));
        Assert.False(fileSystem.Directory.Exists(@"C:\game\Slot3"));
    }

    [Fact]
    public void Should_KeepTheEmptiedFolder_When_TheDeletingSideKeptItToo()
    {
        // Only the file was deleted; the folder survives on both sides, as before.
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\Slot3\a.sav", "a");
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);
        fileSystem.File.Delete(@"C:\game\Slot3\a.sav");

        synchronizer.Synchronize(GameRoot, CloudRoot, new SyncOptions { PropagateDeletions = true });

        Assert.True(fileSystem.Directory.Exists(@"C:\game\Slot3"));
        Assert.True(fileSystem.Directory.Exists(@"C:\cloud\Slot3"));
        Assert.False(fileSystem.File.Exists(@"C:\cloud\Slot3\a.sav"));
    }

    [Fact]
    public void Should_RemoveTheEmptiedFolder_When_AOneWayRunDeletesItsFiles()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\Slot3\a.sav", "a");
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        var options = new SyncOptions { Mode = SyncMode.FirstToSecond, PropagateDeletions = true };
        synchronizer.Synchronize(GameRoot, CloudRoot, options);
        fileSystem.Directory.Delete(@"C:\game\Slot3", recursive: true);

        synchronizer.Synchronize(GameRoot, CloudRoot, options);

        Assert.False(fileSystem.Directory.Exists(@"C:\cloud\Slot3"));
    }

    private static FolderSynchronizer CreateSynchronizer(MockFileSystem fileSystem) =>
        new(fileSystem, new JsonSyncStateStore(fileSystem, StateDir));

    private static void WriteFile(MockFileSystem fileSystem, string path, string content) =>
        fileSystem.AddFile(path, new MockFileData(content) { LastWriteTime = T1 });
}
