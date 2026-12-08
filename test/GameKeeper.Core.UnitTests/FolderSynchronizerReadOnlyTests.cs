using System.IO.Abstractions.TestingHelpers;
using Xunit;

namespace GameKeeper.Core.UnitTests;

/// <summary>
/// Read-only files: Windows refuses to replace or delete one, so a copy that carried the flag
/// over used to make every later run fail.
/// </summary>
public sealed class FolderSynchronizerReadOnlyTests
{
    private const string GameRoot = @"C:\game";
    private const string CloudRoot = @"C:\cloud";
    private const string StateDir = @"C:\state";
    private const string CloudBackups = @"C:\cloud\.gamekeeper-backups";

    private static readonly DateTime T1 = new(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime T2 = new(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Should_WriteTheCopyWithoutTheReadOnlyFlag_When_TheSourceIsReadOnly()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "v1", T1);
        MakeReadOnly(fileSystem, @"C:\game\save.dat");
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);

        synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.False(IsReadOnly(fileSystem, @"C:\cloud\save.dat"));
        Assert.True(IsReadOnly(fileSystem, @"C:\game\save.dat"));
    }

    [Fact]
    public void Should_UpdateTheCopy_When_ItIsReadOnly()
    {
        // A copy an earlier version left read-only, or one the user marked read-only.
        MockFileSystem fileSystem = SyncedOnce();
        MakeReadOnly(fileSystem, @"C:\cloud\save.dat");
        WriteFile(fileSystem, @"C:\game\save.dat", "v2", T2);
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal(1, result.CopiedToSecond);
        Assert.Equal("v2", fileSystem.File.ReadAllText(@"C:\cloud\save.dat"));
        Assert.False(IsReadOnly(fileSystem, @"C:\cloud\save.dat"));
    }

    [Fact]
    public void Should_DeleteTheCopy_When_ItIsReadOnlyAndDeletionsPropagate()
    {
        MockFileSystem fileSystem = SyncedOnce();
        MakeReadOnly(fileSystem, @"C:\cloud\save.dat");
        fileSystem.File.Delete(@"C:\game\save.dat");
        var synchronizer = CreateSynchronizer(fileSystem);

        SyncResult result = synchronizer.Synchronize(GameRoot, CloudRoot, new SyncOptions { PropagateDeletions = true });

        Assert.Equal(1, result.DeletedFromSecond);
        Assert.False(fileSystem.File.Exists(@"C:\cloud\save.dat"));
    }

    [Fact]
    public void Should_BackUpAndReplaceTheLoser_When_AConflictsLoserIsReadOnly()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "game wins", T2);
        WriteFile(fileSystem, @"C:\cloud\save.dat", "cloud loses", T1);
        MakeReadOnly(fileSystem, @"C:\cloud\save.dat");
        var synchronizer = CreateSynchronizer(fileSystem);

        synchronizer.Synchronize(GameRoot, CloudRoot);

        Assert.Equal("game wins", fileSystem.File.ReadAllText(@"C:\cloud\save.dat"));
        string backup = Assert.Single(fileSystem.Directory.EnumerateFiles(CloudBackups));
        Assert.Equal("cloud loses", fileSystem.File.ReadAllText(backup));
        Assert.False(IsReadOnly(fileSystem, backup));
    }

    private static MockFileSystem SyncedOnce()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\save.dat", "v1", T1);
        fileSystem.AddDirectory(CloudRoot);
        CreateSynchronizer(fileSystem).Synchronize(GameRoot, CloudRoot);
        return fileSystem;
    }

    private static bool IsReadOnly(MockFileSystem fileSystem, string path) =>
        fileSystem.File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly);

    private static void MakeReadOnly(MockFileSystem fileSystem, string path) =>
        fileSystem.File.SetAttributes(path, fileSystem.File.GetAttributes(path) | FileAttributes.ReadOnly);

    private static FolderSynchronizer CreateSynchronizer(MockFileSystem fileSystem)
    {
        return new FolderSynchronizer(fileSystem, new JsonSyncStateStore(fileSystem, StateDir));
    }

    private static void WriteFile(MockFileSystem fileSystem, string path, string content, DateTime lastWriteUtc)
    {
        fileSystem.AddFile(path, new MockFileData(content) { LastWriteTime = lastWriteUtc });
    }
}
