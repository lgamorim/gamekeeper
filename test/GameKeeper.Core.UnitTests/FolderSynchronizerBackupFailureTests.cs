using System.IO.Abstractions.TestingHelpers;
using Xunit;

namespace GameKeeper.Core.UnitTests;

/// <summary>
/// A backup is written before anything is destroyed, so a backup that cannot be written must
/// stop the run with the file still in place.
/// </summary>
public sealed class FolderSynchronizerBackupFailureTests
{
    private const string GameRoot = @"C:\game";
    private const string CloudRoot = @"C:\cloud";
    private const string StateDir = @"C:\state";

    // A file where the backup folder for 'slots\' must go, so creating that folder fails.
    private const string BackupFolderBlocker = @"C:\cloud\.gamekeeper-backups\slots";

    private static readonly DateTime Older = new(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Newer = new(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Should_LeaveTheLosingCopyInPlace_When_ItsBackupCannotBeWritten()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\slots\a.sav", "game wins", Newer);
        WriteFile(fileSystem, @"C:\cloud\slots\a.sav", "cloud loses", Older);
        WriteFile(fileSystem, BackupFolderBlocker, "in the way", Older);
        var synchronizer = CreateSynchronizer(fileSystem);

        Assert.ThrowsAny<IOException>(() => synchronizer.Synchronize(GameRoot, CloudRoot));

        Assert.Equal("cloud loses", fileSystem.File.ReadAllText(@"C:\cloud\slots\a.sav"));
    }

    [Fact]
    public void Should_KeepTheFile_When_ItsBackupCannotBeWrittenBeforeADeletion()
    {
        var fileSystem = new MockFileSystem();
        WriteFile(fileSystem, @"C:\game\slots\a.sav", "save", Older);
        fileSystem.AddDirectory(CloudRoot);
        var synchronizer = CreateSynchronizer(fileSystem);
        synchronizer.Synchronize(GameRoot, CloudRoot);
        fileSystem.File.Delete(@"C:\game\slots\a.sav");
        WriteFile(fileSystem, BackupFolderBlocker, "in the way", Older);

        Assert.ThrowsAny<IOException>(() => synchronizer.Synchronize(
            GameRoot, CloudRoot, new SyncOptions { PropagateDeletions = true }));

        Assert.Equal("save", fileSystem.File.ReadAllText(@"C:\cloud\slots\a.sav"));
    }

    private static FolderSynchronizer CreateSynchronizer(MockFileSystem fileSystem)
    {
        return new FolderSynchronizer(fileSystem, new JsonSyncStateStore(fileSystem, StateDir));
    }

    private static void WriteFile(MockFileSystem fileSystem, string path, string content, DateTime lastWriteUtc)
    {
        fileSystem.AddFile(path, new MockFileData(content) { LastWriteTime = lastWriteUtc });
    }
}
