using System.IO.Abstractions.TestingHelpers;
using GameKeeper.Core;
using NSubstitute;
using Xunit;

namespace GameKeeper.App.UnitTests;

/// <summary>
/// Running by profile: the folders and per-pairing settings come from the configured profile,
/// the command line contributes only the preview and guard override, and --all runs every
/// profile in turn without one failure stopping the rest.
/// </summary>
public sealed class ApplicationProfileTests
{
    private const string GameRoot = @"C:\game";
    private const string CloudRoot = @"C:\cloud";
    private const string SecondGame = @"C:\game2";
    private const string SecondCloud = @"C:\cloud2";

    private readonly IFolderSynchronizer _synchronizer = Substitute.For<IFolderSynchronizer>();
    private readonly IProfileStore _profileStore = Substitute.For<IProfileStore>();
    private readonly MockFileSystem _fileSystem = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public ApplicationProfileTests()
    {
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([]));
        _fileSystem.AddDirectory(GameRoot);
        _fileSystem.AddDirectory(SecondGame);
    }

    private Application CreateApplication() =>
        new(_synchronizer, _fileSystem, _profileStore, _output, _error);

    private static SyncProfile Profile(string name, string game = GameRoot, string cloud = CloudRoot) =>
        new(name, game, cloud, SyncMode.Bidirectional, false, true, SyncOptions.Default.KeepBackups, [], []);

    private static SyncProfile DeletingProfile(string name, string game = GameRoot, string cloud = CloudRoot) =>
        new(name, game, cloud, SyncMode.SecondToFirst, true, true, SyncOptions.Default.KeepBackups, [], ["*.log"]);

    // Every tracked file deleted: the preview the mass-deletion guard refuses.
    private void PreviewAMassDeletionFor(string gameFolder)
    {
        _fileSystem.AddDirectory(CloudRoot);
        _synchronizer
            .Synchronize(gameFolder, Arg.Any<string>(), Arg.Is<SyncOptions>(o => o.DryRun))
            .Returns(new SyncResult(
                [.. Enumerable.Range(0, 5).Select(i => new SyncedFile($"gone{i}.sav", SyncAction.DeletedFromFirst))])
            { TrackedFiles = 5 });
    }

    [Fact]
    public void Should_SuggestAddingToTheSameCommand_When_ANamedProfileIsRefused()
    {
        _profileStore.LoadAll().Returns([DeletingProfile("Skyrim")]);
        PreviewAMassDeletionFor(GameRoot);
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Skyrim"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        string message = _error.ToString();
        Assert.Contains("run the same command again with --dry-run added", message);
        Assert.Contains("run it again with --force added", message);
    }

    [Fact]
    public void Should_SuggestRunningThatProfileAlone_When_ItIsRefusedUnderAll()
    {
        // Forcing --all would force every profile, not just the one that was refused.
        _profileStore.LoadAll().Returns([DeletingProfile("Witcher 3"), Profile("B", SecondGame, SecondCloud)]);
        PreviewAMassDeletionFor(GameRoot);
        Application application = CreateApplication();

        int exitCode = application.Run(["--all"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        string message = _error.ToString();
        Assert.Contains("replace --all with --profile \"Witcher 3\" and add --dry-run", message);
        Assert.Contains("replace --all with --profile \"Witcher 3\" and add --force", message);
        Assert.DoesNotContain("same command", message);
    }

    [Fact]
    public void Should_SuggestRunningThatProfileAlone_When_WarningUnderAllOnADryRun()
    {
        _profileStore.LoadAll().Returns([DeletingProfile("Witcher 3")]);
        PreviewAMassDeletionFor(GameRoot);
        Application application = CreateApplication();

        application.Run(["--all", "--dry-run"]);

        string message = _output.ToString();
        Assert.Contains("replace --all with --profile \"Witcher 3\", drop --dry-run, and add --force", message);
        Assert.DoesNotContain("same command", message);
    }

    [Fact]
    public void Should_Throw_When_ProfileStoreIsNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => new Application(_synchronizer, _fileSystem, null!, _output, _error));
    }

    [Fact]
    public void Should_SyncWithTheProfileSettings_When_ProfileNamed()
    {
        _profileStore.LoadAll().Returns(
            [new SyncProfile("Skyrim", GameRoot, CloudRoot, SyncMode.FirstToSecond, true, false, 4, ["*.sav"], ["*.log"])]);
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Skyrim"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        // This profile sets delete, so the guard previews first; match the real pass.
        _synchronizer.Received(1).Synchronize(
            GameRoot,
            CloudRoot,
            Arg.Is<SyncOptions>(o =>
                o.Mode == SyncMode.FirstToSecond
                && o.PropagateDeletions
                && !o.CreateBackups
                && o.KeepBackups == 4
                && !o.DryRun
                && o.IncludePatterns.SequenceEqual(new[] { "*.sav" })
                && o.ExcludePatterns.SequenceEqual(new[] { "*.log" })));
        Assert.Contains("Profile 'Skyrim':", _output.ToString());
    }

    [Fact]
    public void Should_MatchTheProfile_When_OnlyTheCaseDiffers()
    {
        _profileStore.LoadAll().Returns([Profile("Skyrim")]);
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "skyrim"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Any<SyncOptions>());
        // The header uses the profile's own spelling, not the one typed.
        Assert.Contains("Profile 'Skyrim':", _output.ToString());
    }

    [Fact]
    public void Should_PassDryRunAndForceThrough_When_GivenWithAProfile()
    {
        _profileStore.LoadAll().Returns([Profile("Skyrim")]);
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Skyrim", "--dry-run", "--force"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => o.DryRun));
        Assert.Contains("Would synchronize", _output.ToString());
    }

    [Fact]
    public void Should_NotCreateTheCloudFolder_When_ProfileRunIsADryRun()
    {
        _profileStore.LoadAll().Returns([Profile("Skyrim")]);
        Application application = CreateApplication();

        application.Run(["--profile", "Skyrim", "--dry-run"]);

        Assert.False(_fileSystem.Directory.Exists(CloudRoot));
    }

    [Fact]
    public void Should_RunEveryProfileInOrder_When_AllGiven()
    {
        _profileStore.LoadAll().Returns([Profile("A"), Profile("B", SecondGame, SecondCloud)]);
        Application application = CreateApplication();

        int exitCode = application.Run(["--all"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        Received.InOrder(() =>
        {
            _synchronizer.Synchronize(GameRoot, CloudRoot, Arg.Any<SyncOptions>());
            _synchronizer.Synchronize(SecondGame, SecondCloud, Arg.Any<SyncOptions>());
        });
        string text = _output.ToString();
        Assert.True(text.IndexOf("Profile 'A':", StringComparison.Ordinal) < text.IndexOf("Profile 'B':", StringComparison.Ordinal));
    }

    [Fact]
    public void Should_ContinueWithTheRestAndReturnError_When_OneProfileFailsUnderAll()
    {
        _profileStore.LoadAll().Returns([Profile("A"), Profile("B", SecondGame, SecondCloud)]);
        // The first profile's sync fails mid-run; the second must still be attempted.
        _synchronizer
            .Synchronize(GameRoot, CloudRoot, Arg.Any<SyncOptions>())
            .Returns(_ => throw new IOException("save file is in use"));
        Application application = CreateApplication();

        int exitCode = application.Run(["--all"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains("save file is in use", _error.ToString());
        _synchronizer.Received(1).Synchronize(SecondGame, SecondCloud, Arg.Any<SyncOptions>());
    }

    [Fact]
    public void Should_ReportTheMissingFolderUnderItsProfile_When_GameFolderIsAbsent()
    {
        _profileStore.LoadAll().Returns([Profile("Gone", @"C:\missing", CloudRoot)]);
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Gone"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains("Profile 'Gone':", _output.ToString());
        Assert.Contains(@"Game folder not found: C:\missing", _error.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Fact]
    public void Should_SayNoneConfiguredAndSucceed_When_AllGivenWithNoProfiles()
    {
        _profileStore.LoadAll().Returns([]);
        Application application = CreateApplication();

        int exitCode = application.Run(["--all"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        Assert.Contains("No profiles are configured.", _output.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Fact]
    public void Should_ReturnErrorAndNotSync_When_ProfileIsUnknown()
    {
        _profileStore.LoadAll().Returns([Profile("Skyrim")]);
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Witcher"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains("Profile not found: Witcher", _error.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Fact]
    public void Should_ReturnErrorAndNotSync_When_ConfigIsInvalid()
    {
        _profileStore.LoadAll().Returns(_ => throw new InvalidDataException("bad config file"));
        Application application = CreateApplication();

        int exitCode = application.Run(["--all"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains("bad config file", _error.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Should_ReturnErrorAndNotSync_When_TheConfigCannotBeRead(bool accessDenied)
    {
        const string Reason = @"The process cannot access the file 'C:\cfg\config.json'.";
        Exception failure = accessDenied ? new UnauthorizedAccessException(Reason) : new IOException(Reason);
        _profileStore.LoadAll().Returns(_ => throw failure);
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Skyrim"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains("Could not read the GameKeeper configuration file", _error.ToString());
        Assert.Contains(Reason, _error.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Fact]
    public void Should_NotTouchTheProfileStore_When_FoldersGiven()
    {
        Application application = CreateApplication();

        application.Run([GameRoot, CloudRoot]);

        _profileStore.DidNotReceive().LoadAll();
    }

    [Fact]
    public void Should_ListProfileOptions_When_HelpRequested()
    {
        Application application = CreateApplication();

        application.Run(["--help"]);

        string text = _output.ToString();
        Assert.Contains("-p, --profile <name>", text);
        Assert.Contains("--all", text);
        Assert.Contains("--config <path>", text);
        Assert.Contains("--state-dir <path>", text);
        Assert.Contains(DataLocations.PortableDirectoryName, text);
    }
}
