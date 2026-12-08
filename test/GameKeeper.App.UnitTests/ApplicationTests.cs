using System.IO.Abstractions.TestingHelpers;
using GameKeeper.Core;
using NSubstitute;
using Xunit;

namespace GameKeeper.App.UnitTests;

public sealed class ApplicationTests
{
    private const string GameRoot = @"C:\game";
    private const string CloudRoot = @"C:\cloud";

    private readonly IFolderSynchronizer _synchronizer = Substitute.For<IFolderSynchronizer>();
    private readonly IProfileStore _profileStore = Substitute.For<IProfileStore>();
    private readonly PathTokenExpander _expander = new(_ => null);
    private readonly MockFileSystem _fileSystem = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public ApplicationTests()
    {
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([]));
    }

    private Application CreateApplication() =>
        new(_synchronizer, _fileSystem, _profileStore, _expander, _output, _error);

    [Fact]
    public void Should_Throw_When_SynchronizerIsNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => new Application(null!, _fileSystem, _profileStore, _expander, _output, _error));
    }

    [Fact]
    public void Should_Throw_When_FileSystemIsNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => new Application(_synchronizer, null!, _profileStore, _expander, _output, _error));
    }

    [Fact]
    public void Should_Throw_When_OutputIsNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => new Application(_synchronizer, _fileSystem, _profileStore, _expander, null!, _error));
    }

    [Fact]
    public void Should_Throw_When_ErrorIsNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => new Application(_synchronizer, _fileSystem, _profileStore, _expander, _output, null!));
    }

    [Fact]
    public void Should_Throw_When_ArgsIsNull()
    {
        Application application = CreateApplication();

        Assert.Throws<ArgumentNullException>(() => application.Run((string[])null!));
    }

    [Fact]
    public void Should_SayTheVersionShowsTheCommit_When_HelpRequested()
    {
        // The build stamps the commit into the version, and the help must promise exactly
        // what --version delivers.
        Application application = CreateApplication();

        application.Run(["--help"]);

        Assert.Contains("Show the version and commit, then exit.", _output.ToString());
    }

    [Fact]
    public void Should_SayTheChangedCopyWins_When_HelpRequested()
    {
        // A one-sided change wins even when it is older (a restored save), so "the newer copy
        // wins" would promise something the sync does not do.
        Application application = CreateApplication();

        application.Run(["--help"]);

        string output = _output.ToString();
        Assert.Contains("A copy changed since the last sync wins; when both changed, the newer", output);
        Assert.DoesNotContain("The newer copy of each file wins.", output);
    }

    [Fact]
    public void Should_Throw_When_ParseResultIsNull()
    {
        Application application = CreateApplication();

        Assert.Throws<ArgumentNullException>(() => application.Run((CommandLineParseResult)null!));
    }

    [Fact]
    public void Should_RunTheParsedCommandLine_When_GivenAParseResult()
    {
        // The composition root parses first (to honour --config/--state-dir) and hands the
        // result over; it must behave exactly like the raw-argument overload.
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        int exitCode = application.Run(CommandLineParser.Parse([GameRoot, CloudRoot]));

        Assert.Equal(Application.SuccessExitCode, exitCode);
        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Any<SyncOptions>());
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("/?")]
    public void Should_PrintUsageToOutputAndReturnUsageCode_When_HelpRequested(string helpFlag)
    {
        Application application = CreateApplication();

        int exitCode = application.Run([helpFlag]);

        Assert.Equal(Application.UsageExitCode, exitCode);
        Assert.Contains("Usage:", _output.ToString());
        Assert.Equal(string.Empty, _error.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Fact]
    public void Should_PrintTheVersionAndSucceed_When_VersionRequested()
    {
        Application application = CreateApplication();

        int exitCode = application.Run(["--version"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        Assert.StartsWith("GameKeeper ", _output.ToString());
        Assert.Equal(string.Empty, _error.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Fact]
    public void Should_WriteReasonAndUsageToError_When_ParseFails()
    {
        Application application = CreateApplication();

        int exitCode = application.Run(["--bogus", GameRoot, CloudRoot]);

        Assert.Equal(Application.UsageExitCode, exitCode);
        Assert.Contains("Unknown option: --bogus", _error.ToString());
        Assert.Contains("Usage:", _error.ToString());
        Assert.Equal(string.Empty, _output.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Theory]
    [InlineData]
    [InlineData(GameRoot)]
    [InlineData(GameRoot, CloudRoot, @"C:\extra")]
    public void Should_ReturnUsageCode_When_ArgumentCountIsWrong(params string[] args)
    {
        Application application = CreateApplication();

        int exitCode = application.Run(args);

        Assert.Equal(Application.UsageExitCode, exitCode);
        Assert.Contains("Usage:", _error.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Fact]
    public void Should_ReturnErrorCodeWithoutSyncing_When_GameFolderIsMissing()
    {
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains(@"Game folder not found: C:\game", _error.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Fact]
    public void Should_InvokeTheSynchronizerOnceAndSucceed_When_ArgumentsAreValid()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Any<SyncOptions?>());
        Assert.Equal(string.Empty, _error.ToString());
    }

    [Fact]
    public void Should_ResolveTheFolders_When_NamedOptionsAreUsed()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        application.Run(["--cloud", CloudRoot, "--game", GameRoot]);

        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Any<SyncOptions?>());
    }

    [Fact]
    public void Should_ForwardTheMode_When_ModeOptionIsGiven()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--mode", "up"]);

        _synchronizer.Received(1).Synchronize(
            GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => o.Mode == SyncMode.FirstToSecond));
    }

    [Fact]
    public void Should_ForwardDeletionPropagation_When_DeleteFlagIsGiven()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--delete"]);

        // A --delete run is previewed first by the mass-deletion guard, so match the real pass.
        _synchronizer.Received(1).Synchronize(
            GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => o.PropagateDeletions && !o.DryRun));
    }

    [Fact]
    public void Should_ReportDeletionAndConflictCounts_When_SummaryIsWritten()
    {
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult(
            [
                new SyncedFile("a", SyncAction.DeletedFromSecond),
                new SyncedFile("b", SyncAction.CopiedToSecond, Conflict: true),
            ]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot]);

        string output = _output.ToString();
        Assert.Contains("Deleted from cloud: 1", output);
        Assert.Contains("Conflicts: 1", output);
    }

    [Fact]
    public void Should_NameDeletedFiles_When_SummaryIsWritten()
    {
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult(
            [
                new SyncedFile(@"slots\gone.sav", SyncAction.DeletedFromSecond),
                new SyncedFile("stale.sav", SyncAction.DeletedFromFirst),
            ]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot]);

        string output = _output.ToString();
        Assert.Contains(@"slots\gone.sav", output);
        Assert.Contains("stale.sav", output);
    }

    [Fact]
    public void Should_NameConflictsAndTheWinningSide_When_SummaryIsWritten()
    {
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult(
            [
                new SyncedFile("autosave.sav", SyncAction.CopiedToSecond, Conflict: true),
                new SyncedFile("profile.cfg", SyncAction.CopiedToFirst, Conflict: true),
            ]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot]);

        string output = _output.ToString();
        Assert.Contains("autosave.sav (kept the game copy)", output);
        Assert.Contains("profile.cfg (kept the cloud copy)", output);
    }

    [Theory]
    [InlineData("down", "slot1.sav (kept the edited game copy; its deletion from the cloud was not applied)")]
    [InlineData("up", "slot1.sav (kept the edited cloud copy; its deletion from the game was not applied)")]
    public void Should_NameTheKeptCopy_When_AOneWayDeletionWasWithheldFromAnEdit(string mode, string expected)
    {
        _fileSystem.AddDirectory(GameRoot);
        _fileSystem.AddDirectory(CloudRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([new SyncedFile("slot1.sav", SyncAction.Skipped, Conflict: true)]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--mode", mode, "--delete", "--force"]);

        Assert.Contains(expected, _output.ToString());
    }

    [Theory]
    [InlineData(FolderOverlap.SameFolder, @"The game and cloud folders are the same folder: C:\game")]
    [InlineData(FolderOverlap.SecondInsideFirst, @"The cloud folder 'C:\game\cloud' is inside the game folder 'C:\game'")]
    [InlineData(FolderOverlap.FirstInsideSecond, @"The game folder 'C:\game\cloud' is inside the cloud folder 'C:\game'")]
    public void Should_FailNamingBothFolders_When_TheyOverlap(FolderOverlap overlap, string expected)
    {
        _fileSystem.AddDirectory(GameRoot);
        (string first, string second) = overlap switch
        {
            FolderOverlap.SameFolder => (GameRoot, GameRoot),
            FolderOverlap.SecondInsideFirst => (GameRoot, @"C:\game\cloud"),
            _ => (@"C:\game\cloud", GameRoot),
        };
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(_ => throw new OverlappingFoldersException(first, second, overlap));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains(expected, _error.ToString());
    }

    [Fact]
    public void Should_LeaveNoCloudFolderBehind_When_TheFoldersOverlap()
    {
        const string NestedCloud = @"C:\game\cloud";
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(_ => throw new OverlappingFoldersException(
                GameRoot, NestedCloud, FolderOverlap.SecondInsideFirst));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, NestedCloud]);

        // Creating a missing folder is the engine's job, after it has vetted the pair.
        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.False(_fileSystem.Directory.Exists(NestedCloud));
    }

    [Fact]
    public void Should_NotNameRoutineCopies_When_SummaryIsWritten()
    {
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([new SyncedFile("save1.sav", SyncAction.CopiedToSecond)]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot]);

        string output = _output.ToString();
        Assert.DoesNotContain("save1.sav", output);
        Assert.Contains("Copied to cloud: 1", output);
    }

    [Fact]
    public void Should_NameNothing_When_EverythingIsUpToDate()
    {
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([new SyncedFile("save1.sav", SyncAction.None)]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot]);

        Assert.DoesNotContain("save1.sav", _output.ToString());
    }

    [Fact]
    public void Should_DisableBackups_When_NoBackupFlagIsGiven()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--no-backup"]);

        _synchronizer.Received(1).Synchronize(
            GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => !o.CreateBackups));
    }

    [Fact]
    public void Should_ForwardTheBackupCount_When_KeepBackupsIsGiven()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--keep-backups", "3"]);

        _synchronizer.Received(1).Synchronize(
            GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => o.KeepBackups == 3));
    }

    [Fact]
    public void Should_UseTheEngineDefault_When_KeepBackupsIsAbsent()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot]);

        // Asserted against the engine default, never a literal, so the CLI can't drift.
        _synchronizer.Received(1).Synchronize(
            GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => o.KeepBackups == SyncOptions.Default.KeepBackups));
    }

    [Fact]
    public void Should_ForwardTheFilterPatterns_When_OptionsAreGiven()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        application.Run(
            [GameRoot, CloudRoot, "--include", "*.sav", "--include", "*.cfg", "--exclude", "*.log"]);

        _synchronizer.Received(1).Synchronize(
            GameRoot,
            CloudRoot,
            Arg.Is<SyncOptions>(o =>
                o.IncludePatterns.SequenceEqual(new[] { "*.sav", "*.cfg" })
                && o.ExcludePatterns.SequenceEqual(new[] { "*.log" })));
    }

    [Fact]
    public void Should_ForwardDryRun_When_FlagIsGiven()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--dry-run"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => o.DryRun));
    }

    [Fact]
    public void Should_NotCreateTheCloudFolder_When_RunIsDry()
    {
        _fileSystem.AddDirectory(GameRoot);
        // CloudRoot is intentionally absent: a preview must not bring it into being.
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--dry-run"]);

        Assert.False(_fileSystem.Directory.Exists(CloudRoot));
    }

    [Fact]
    public void Should_PrintTheBannerAndWouldSynchronize_When_RunIsDry()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--dry-run"]);

        string output = _output.ToString();
        Assert.Contains("Dry run:", output);
        Assert.Contains($"Would synchronize '{GameRoot}' <-> '{CloudRoot}'.", output);
        Assert.DoesNotContain("Synchronized '", output);
    }

    [Fact]
    public void Should_NameEveryCopy_When_RunIsDry()
    {
        // Checking a run before committing to it is the whole point of a preview, and counts
        // alone cannot be checked against anything.
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult(
            [
                new SyncedFile(@"slots\quick.sav", SyncAction.CopiedToSecond),
                new SyncedFile("from-cloud.sav", SyncAction.CopiedToFirst),
            ]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--dry-run"]);

        string output = _output.ToString();
        Assert.Contains(@"slots\quick.sav", output);
        Assert.Contains("from-cloud.sav", output);
    }

    [Fact]
    public void Should_NameAConflictedCopyExactlyOnce_When_RunIsDry()
    {
        // A conflict is also a copy; naming it in both sections would inflate what the
        // preview appears to be doing.
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult(
                [new SyncedFile("autosave.sav", SyncAction.CopiedToSecond, Conflict: true)]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--dry-run"]);

        string output = _output.ToString();
        Assert.Equal(1, output.Split("autosave.sav").Length - 1);
        Assert.Contains("autosave.sav (kept the game copy)", output);
    }

    [Theory]
    [InlineData("up")]
    [InlineData("down")]
    public void Should_NameSkippedFiles_When_DryRunIsOneWay(string mode)
    {
        _fileSystem.AddDirectory(GameRoot);
        _fileSystem.AddDirectory(CloudRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([new SyncedFile("newer-there.sav", SyncAction.Skipped)]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--mode", mode, "--dry-run"]);

        Assert.Contains("newer-there.sav", _output.ToString());
    }

    [Fact]
    public void Should_NameTheFoldersItWouldCreate_When_RunIsDry()
    {
        // A preview that left out the folders mirroring creates would not show the whole run.
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([])
            {
                FoldersCreatedInSecond = ["screenshots", @"mods\empty"],
                FoldersCreatedInFirst = ["photos"],
            });
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--dry-run"]);

        string output = _output.ToString();
        Assert.Contains("Folders created in cloud:" + Environment.NewLine + "  screenshots" + Environment.NewLine + @"  mods\empty", output);
        Assert.Contains("Folders created in game:" + Environment.NewLine + "  photos", output);
    }

    [Fact]
    public void Should_NameEachNameClashOnce_When_AFileAndAFolderShareAName()
    {
        // Only the user can resolve a clash, so it is named on every run, like a conflict.
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult(
            [
                new SyncedFile("X", SyncAction.Blocked),
                new SyncedFile(@"X\a.sav", SyncAction.Blocked),
                new SyncedFile("fine.sav", SyncAction.CopiedToSecond),
            ])
            {
                FoldersBlockedInSecond = ["X"],
                FoldersBlockedInFirst = ["Y"],
            });
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        string output = _output.ToString();
        Assert.Contains("Name clashes", output);
        Assert.Contains("rename", output);
        string nl = Environment.NewLine;
        Assert.Contains($"{nl}  X{nl}  X\\a.sav{nl}  Y{nl}", output);
        Assert.DoesNotContain("fine.sav", output);
    }

    [Theory]
    [InlineData("--include", @"C:\Game\*.sav")]
    [InlineData("--exclude", @"\logs")]
    [InlineData("--exclude", "/logs")]
    public void Should_WarnThatItCanNeverMatch_When_APatternIsAFullPath(string option, string pattern)
    {
        // Patterns are matched against paths inside the folders, so a full path matches nothing.
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([new SyncedFile("a.sav", SyncAction.None)]));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, option, pattern]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        string message = _error.ToString();
        Assert.Contains("Warning:", message);
        Assert.Contains($"'{pattern}'", message);
        Assert.Contains("full path", message);
    }

    [Fact]
    public void Should_WarnThatNothingWasSynced_When_TheIncludeListMatchesNothing()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--include", "*.sav"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        Assert.Contains("Warning:", _error.ToString());
        Assert.Contains("matches the include patterns", _error.ToString());
    }

    [Theory]
    [InlineData("--include", "*.sav")]      // something matched
    [InlineData("--exclude", "*.log")]      // no include list to match
    public void Should_NotWarn_When_ThePatternsAreFine(string option, string pattern)
    {
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([new SyncedFile("a.sav", SyncAction.CopiedToSecond)]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, option, pattern]);

        Assert.Empty(_error.ToString());
    }

    [Fact]
    public void Should_NotNameMirroredFolders_When_RunIsReal()
    {
        // Like routine copies, these are routine: a real run names only what may need acting on.
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([]) { FoldersCreatedInSecond = ["screenshots"] });
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot]);

        Assert.DoesNotContain("screenshots", _output.ToString());
    }

    [Fact]
    public void Should_NotNameRoutineCopies_When_RunIsReal()
    {
        // The counts still report them, and --dry-run still lists them; a real run names only
        // what the user may need to act on.
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([new SyncedFile("save1.sav", SyncAction.CopiedToSecond)]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot]);

        Assert.DoesNotContain("save1.sav", _output.ToString());
    }

    [Theory]
    [InlineData("--dry-run")]
    [InlineData("--mode", "up")]
    [InlineData("--delete")]
    public void Should_FailWithoutSyncing_When_TheCloudFolderIsAFile(params string[] extraArgs)
    {
        _fileSystem.AddDirectory(GameRoot);
        _fileSystem.AddFile(CloudRoot, new MockFileData("not a folder"));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, .. extraArgs]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains(@"Cloud folder is a file, not a folder: C:\cloud", _error.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
        Assert.True(_fileSystem.File.Exists(CloudRoot));
    }

    [Fact]
    public void Should_FailWithoutSyncing_When_ModeIsDownAndTheCloudFolderIsMissing()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--mode", "down"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains(@"Cloud folder not found: C:\cloud", _error.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
        Assert.False(_fileSystem.Directory.Exists(CloudRoot));
    }

    [Fact]
    public void Should_SyncWithoutCreatingTheGameFolder_When_ModeIsDownAndTheGameFolderIsMissing()
    {
        _fileSystem.AddDirectory(CloudRoot);
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, "--mode", "down"]);

        // Creating the missing game folder is the engine's job, inside its error handling.
        Assert.Equal(Application.SuccessExitCode, exitCode);
        _synchronizer.Received(1).Synchronize(
            GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => o.Mode == SyncMode.SecondToFirst));
        Assert.False(_fileSystem.Directory.Exists(GameRoot));
        Assert.Equal(string.Empty, _error.ToString());
    }

    [Theory]
    [InlineData("--mode", "down")]
    [InlineData("--mode", "down", "--dry-run")]
    public void Should_FailWithoutSyncing_When_ModeIsDownAndTheGameFolderIsAFile(params string[] extraArgs)
    {
        _fileSystem.AddFile(GameRoot, new MockFileData("not a folder"));
        _fileSystem.AddDirectory(CloudRoot);
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot, .. extraArgs]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains(@"Game folder is a file, not a folder: C:\game", _error.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Fact]
    public void Should_ReturnErrorAndExplain_When_SynchronizerThrowsIOException()
    {
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(_ => throw new IOException("disk full"));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains("Sync failed", _error.ToString());
        Assert.Contains("disk full", _error.ToString());
        Assert.Contains("safe to run again", _error.ToString());
    }

    [Fact]
    public void Should_ReturnErrorAndExplain_When_SynchronizerThrowsUnauthorizedAccess()
    {
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(_ => throw new UnauthorizedAccessException("save.dat is locked"));
        Application application = CreateApplication();

        int exitCode = application.Run([GameRoot, CloudRoot]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains("save.dat is locked", _error.ToString());
    }

    [Fact]
    public void Should_IncludeTheCounts_When_SummaryIsWritten()
    {
        _fileSystem.AddDirectory(GameRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult(
            [
                new SyncedFile("to-cloud.dat", SyncAction.CopiedToSecond),
                new SyncedFile("to-game.dat", SyncAction.CopiedToFirst),
                new SyncedFile("same.dat", SyncAction.None),
            ]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot]);

        string output = _output.ToString();
        Assert.Contains("Copied to cloud: 1", output);
        Assert.Contains("Copied to game:  1", output);
        Assert.Contains("Already in sync: 1", output);
    }

    [Theory]
    [InlineData("up")]
    [InlineData("down")]
    public void Should_IncludeTheSkippedCount_When_ModeIsOneWay(string mode)
    {
        _fileSystem.AddDirectory(GameRoot);
        _fileSystem.AddDirectory(CloudRoot);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([new SyncedFile("held-back.dat", SyncAction.Skipped)]));
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--mode", mode]);

        Assert.Contains("Skipped (one-way): 1", _output.ToString());
    }

    [Fact]
    public void Should_OmitTheSkippedLine_When_ModeIsTwoWay()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot]);

        Assert.DoesNotContain("Skipped", _output.ToString());
    }

    [Theory]
    [InlineData("both", "<->")]
    [InlineData("up", "->")]
    [InlineData("down", "<-")]
    public void Should_ReflectTheMode_When_SummaryArrowIsWritten(string mode, string expectedArrow)
    {
        _fileSystem.AddDirectory(GameRoot);
        _fileSystem.AddDirectory(CloudRoot);
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot, "--mode", mode]);

        Assert.Contains($"Synchronized '{GameRoot}' {expectedArrow} '{CloudRoot}'.", _output.ToString());
    }

    [Fact]
    public void Should_UseTheTwoWayArrow_When_ModeIsAbsent()
    {
        _fileSystem.AddDirectory(GameRoot);
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot]);

        Assert.Contains(@"Synchronized 'C:\game' <-> 'C:\cloud'.", _output.ToString());
    }
}
