using System.IO.Abstractions.TestingHelpers;
using GameKeeper.Core;
using NSubstitute;
using Xunit;

namespace GameKeeper.App.UnitTests;

/// <summary>
/// The mass-deletion guard: a --delete run is previewed first and refused when it would wipe
/// out most of the tracked files, since that is the signature of a moved or half-downloaded
/// folder rather than a deliberate clear-out.
/// </summary>
public sealed class ApplicationGuardTests
{
    private const string GameRoot = @"C:\game";
    private const string CloudRoot = @"C:\cloud";

    private readonly IFolderSynchronizer _synchronizer = Substitute.For<IFolderSynchronizer>();
    private readonly MockFileSystem _fileSystem = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public ApplicationGuardTests()
    {
        _fileSystem.AddDirectory(GameRoot);
    }

    [Fact]
    public void Should_Refuse_When_TheRunWouldWipeEverything()
    {
        SetupPreview(Preview(deletions: 50, untouched: 0));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--delete"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains("50", _error.ToString());
        AssertNothingWasSynchronizedForReal();
    }

    [Fact]
    public void Should_Refuse_When_TheRunWouldDeleteMostFiles()
    {
        // A cloud folder that has only partly finished downloading looks like mass deletion.
        SetupPreview(Preview(deletions: 47, untouched: 3));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--delete"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        AssertNothingWasSynchronizedForReal();
    }

    [Fact]
    public void Should_Refuse_When_DeletionsAreJustOverHalf()
    {
        SetupPreview(Preview(deletions: 6, untouched: 4));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--delete"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        AssertNothingWasSynchronizedForReal();
    }

    [Fact]
    public void Should_Proceed_When_DeletionsAreExactlyHalf()
    {
        // The rule is "more than half", so an even split proceeds.
        SetupPreview(Preview(deletions: 5, untouched: 5));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--delete"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => !o.DryRun));
    }

    [Fact]
    public void Should_Proceed_When_ASingleFileIsDeleted()
    {
        SetupPreview(Preview(deletions: 1, untouched: 4));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--delete"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => !o.DryRun));
    }

    [Fact]
    public void Should_Proceed_When_DeletionsAreBelowTheFloor()
    {
        // Two of three is a majority, but too small to be the "folder vanished" signature.
        SetupPreview(Preview(deletions: 2, untouched: 1));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--delete"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => !o.DryRun));
    }

    [Fact]
    public void Should_ProceedWithoutAnyPreview_When_ForceIsGiven()
    {
        SetupPreview(Preview(deletions: 50, untouched: 0));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--delete", "--force"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        _synchronizer.DidNotReceive().Synchronize(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Is<SyncOptions>(o => o.DryRun));
        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => !o.DryRun));
    }

    [Fact]
    public void Should_RunNoPreview_When_DeletionsAreNotRequested()
    {
        // Nothing can be deleted, so the extra pass would be pure cost.
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot]);

        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Any<SyncOptions?>());
    }

    [Fact]
    public void Should_ExplainTheLikelyCauseAndBothWaysForward_When_Refusing()
    {
        SetupPreview(Preview(deletions: 50, untouched: 0));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--delete"]);

        string message = _error.ToString();
        Assert.Contains("Nothing has been changed", message);
        Assert.Contains("--dry-run", message);
        Assert.Contains("--force", message);
        Assert.Equal(string.Empty, _output.ToString());
    }

    [Fact]
    public void Should_SayWhatToAddRatherThanRebuildACommand_When_Refusing()
    {
        // A rebuilt command would drop whatever it failed to echo (here the mode and filter)
        // and so suggest a broader forced run than the one refused.
        SetupPreview(Preview(deletions: 50, untouched: 0));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--delete", "--mode", "up", "--include", @"Slot1\*"]);

        string message = _error.ToString();
        Assert.Contains("run the same command again with --dry-run added", message);
        Assert.Contains("run it again with --force added", message);
        Assert.DoesNotContain(CloudRoot, message);
    }

    [Fact]
    public void Should_WarnInsteadOfBlocking_When_ADryRunWouldBeRefused()
    {
        // A preview is already harmless; blocking it would hide the very information the user
        // asked for. Warn that the real run would be refused.
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(Preview(deletions: 50, untouched: 0));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--delete", "--dry-run"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        Assert.Contains("--force", _output.ToString());
        Assert.Equal(string.Empty, _error.ToString());
    }

    [Fact]
    public void Should_SayToDropTheDryRun_When_WarningThatARealRunWouldBeRefused()
    {
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(Preview(deletions: 50, untouched: 0));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--delete", "--dry-run"]);

        Assert.Contains("run the same command again without --dry-run and with --force added", _output.ToString());
    }

    [Fact]
    public void Should_NotWarn_When_ADryRunAlreadyHasForce()
    {
        // With --force the real run would not be refused, so the warning would be false.
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(Preview(deletions: 50, untouched: 0));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--delete", "--force", "--dry-run"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        Assert.DoesNotContain("would be refused", _output.ToString());
    }

    [Fact]
    public void Should_Refuse_When_NewFilesWouldOtherwiseHideTheMassDeletion()
    {
        // A reinstalled game: every tracked save is gone and fresh files took their place. The
        // new files were never tracked, so they cannot dilute the share being deleted.
        var preview = new SyncResult(
        [
            .. Enumerable.Range(0, 4).Select(i => new SyncedFile($"gone{i}.sav", SyncAction.DeletedFromSecond)),
            .. Enumerable.Range(0, 5).Select(i => new SyncedFile($"fresh{i}.sav", SyncAction.CopiedToSecond)),
        ])
        { TrackedFiles = 4 };
        SetupPreview(preview);
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--delete"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains("delete 4 of the 4 files", _error.ToString());
        AssertNothingWasSynchronizedForReal();
    }

    [Fact]
    public void Should_LimitTheRealRunToThePreviewedDeletions_When_TheGuardPasses()
    {
        SetupPreview(Preview(deletions: 1, untouched: 4));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--delete"]);

        _synchronizer.Received(1).Synchronize(
            GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => !o.DryRun && o.DeletionLimit == 1));
    }

    [Fact]
    public void Should_NotLimitTheRun_When_ForceIsGiven()
    {
        SetupPreview(Preview(deletions: 50, untouched: 0));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--delete", "--force"]);

        _synchronizer.Received(1).Synchronize(
            GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => !o.DryRun && o.DeletionLimit == null));
    }

    [Fact]
    public void Should_FailSafely_When_TheRealRunWouldDeleteMoreThanThePreview()
    {
        SetupPreview(Preview(deletions: 1, untouched: 4));
        _synchronizer
            .Synchronize(GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => !o.DryRun))
            .Returns(_ => throw new DeletionLimitExceededException(1));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--delete"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        string message = _error.ToString();
        Assert.Contains("Sync failed", message);
        Assert.Contains("changed", message);
        Assert.Contains("safe to run again", message);
    }

    [Fact]
    public void Should_CountOnlyTrackedFiles_When_WarningOnADryRun()
    {
        var preview = new SyncResult(
        [
            .. Enumerable.Range(0, 4).Select(i => new SyncedFile($"gone{i}.sav", SyncAction.DeletedFromSecond)),
            .. Enumerable.Range(0, 5).Select(i => new SyncedFile($"fresh{i}.sav", SyncAction.CopiedToSecond)),
        ])
        { TrackedFiles = 4 };
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(preview);
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--delete", "--dry-run"]);

        Assert.Contains("4 of the 4 tracked files", _output.ToString());
    }

    private Application CreateApplication() =>
        new(_synchronizer, _fileSystem, Substitute.For<IProfileStore>(), new PathTokenExpander(_ => null), _output, _error);

    /// <summary>
    /// A preview result describing <paramref name="deletions"/> deletions out of
    /// <paramref name="deletions"/> + <paramref name="untouched"/> tracked files.
    /// </summary>
    private static SyncResult Preview(int deletions, int untouched) =>
        new(
        [
            .. Enumerable.Range(0, deletions)
                .Select(i => new SyncedFile($"gone{i}.sav", SyncAction.DeletedFromSecond)),
            .. Enumerable.Range(0, untouched)
                .Select(i => new SyncedFile($"kept{i}.sav", SyncAction.None)),
        ])
        { TrackedFiles = deletions + untouched };

    // Both branches are configured explicitly: a test that forgot the real-pass branch would
    // otherwise silently get a default and could mask a wrong-path bug.
    private void SetupPreview(SyncResult preview)
    {
        _synchronizer
            .Synchronize(GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => o.DryRun))
            .Returns(preview);
        _synchronizer
            .Synchronize(GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => !o.DryRun))
            .Returns(new SyncResult([]));
    }

    private void AssertNothingWasSynchronizedForReal()
    {
        _synchronizer.DidNotReceive().Synchronize(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Is<SyncOptions>(o => !o.DryRun));
    }
}
