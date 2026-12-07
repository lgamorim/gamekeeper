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
    private const string ConfigPath = @"C:\cfg\config.json";

    // The environment of the PC the profile runs on; only these tokens are set.
    private readonly Dictionary<string, string> _variables = new(StringComparer.OrdinalIgnoreCase)
    {
        ["OneDrive"] = @"C:\Users\me\OneDrive",
        ["USERPROFILE"] = @"C:\Users\me",
    };

    private readonly IFolderSynchronizer _synchronizer = Substitute.For<IFolderSynchronizer>();
    private readonly IProfileStore _profileStore = Substitute.For<IProfileStore>();
    private readonly PathTokenExpander _expander;
    private readonly MockFileSystem _fileSystem = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public ApplicationProfileTests()
    {
        _expander = new PathTokenExpander(name => _variables.TryGetValue(name, out string? value) ? value : null);
        _synchronizer
            .Synchronize(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SyncOptions?>())
            .Returns(new SyncResult([]));
        _profileStore.Location.Returns(ConfigPath);
        _fileSystem.AddDirectory(GameRoot);
        _fileSystem.AddDirectory(SecondGame);
    }

    private Application CreateApplication() =>
        new(_synchronizer, _fileSystem, _profileStore, _expander, _output, _error);

    private void Configure(params SyncProfile[] profiles) =>
        _profileStore.LoadAll().Returns(new ProfileConfiguration(profiles, []));

    [Fact]
    public void Should_ShowTheConfigWarningsAndStillRun_When_TheStoreReportsSome()
    {
        _profileStore.LoadAll().Returns(
            new ProfileConfiguration([Profile("Skyrim")], ["Profile 'Skyrim' has an unknown setting 'keep-backups'."]));
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Skyrim"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        Assert.Contains("Warning: Profile 'Skyrim' has an unknown setting 'keep-backups'.", _error.ToString());
        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Any<SyncOptions>());
    }

    [Fact]
    public void Should_RefuseToGuess_When_TheNamedProfileIsDuplicated()
    {
        // Picking the first silently made the second copy impossible to choose by name.
        Configure(Profile("Skyrim"), Profile("skyrim", SecondGame, SecondCloud));
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "SKYRIM"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        string message = _error.ToString();
        Assert.Contains("2 profiles are named 'Skyrim'", message);
        Assert.Contains("rename", message);
        Assert.Contains(ConfigPath, message);
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Fact]
    public void Should_WarnAndRunEach_When_DuplicateNamesRunUnderAll()
    {
        Configure(Profile("Skyrim"), Profile("skyrim", SecondGame, SecondCloud));
        Application application = CreateApplication();

        int exitCode = application.Run(["--all"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        Assert.Contains("Warning: 2 profiles are named 'Skyrim'", _error.ToString());
        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Any<SyncOptions>());
        _synchronizer.Received(1).Synchronize(SecondGame, SecondCloud, Arg.Any<SyncOptions>());
    }

    [Fact]
    public void Should_WarnButRunTheNamedProfile_When_OtherProfilesShareAName()
    {
        Configure(Profile("Skyrim"), Profile("Skyrim", SecondGame, SecondCloud), Profile("Home", SecondGame, CloudRoot));
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Home"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        Assert.Contains("Warning: 2 profiles are named 'Skyrim'", _error.ToString());
        _synchronizer.Received(1).Synchronize(SecondGame, CloudRoot, Arg.Any<SyncOptions>());
    }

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
        Configure(DeletingProfile("Skyrim"));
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
        Configure(DeletingProfile("Witcher 3"), Profile("B", SecondGame, SecondCloud));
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
        Configure(DeletingProfile("Witcher 3"));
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
            () => new Application(_synchronizer, _fileSystem, null!, _expander, _output, _error));
    }

    [Fact]
    public void Should_Throw_When_ExpanderIsNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => new Application(_synchronizer, _fileSystem, _profileStore, null!, _output, _error));
    }

    [Fact]
    public void Should_SyncTheExpandedFolders_When_AProfileUsesTokens()
    {
        _fileSystem.AddDirectory(@"C:\Users\me\Saved Games\Skyrim");
        Configure(Profile("Skyrim", @"%USERPROFILE%\Saved Games\Skyrim", @"%OneDrive%\GameSaves\Skyrim"));
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Skyrim"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        _synchronizer.Received(1).Synchronize(
            @"C:\Users\me\Saved Games\Skyrim", @"C:\Users\me\OneDrive\GameSaves\Skyrim", Arg.Any<SyncOptions>());
    }

    [Theory]
    [InlineData(@"..\CloudSaves\Skyrim")]
    [InlineData(@"CloudSaves")]
    [InlineData(@"\CloudSaves")]     // rooted, but on whichever drive is current
    [InlineData(@"C:CloudSaves")]    // that drive's current folder
    public void Should_RefuseTheProfile_When_AFolderIsNotAFullPath(string cloud)
    {
        // A relative folder resolves against wherever GameKeeper is started - C:\Windows\System32
        // for a scheduled task - and a missing cloud folder would then be created there.
        Configure(Profile("Skyrim", GameRoot, cloud));
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Skyrim"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        string message = _error.ToString();
        Assert.Contains("Profile 'Skyrim'", message);
        Assert.Contains("'cloud'", message);
        Assert.Contains(cloud, message);
        Assert.Contains("full path", message);
        Assert.Contains(ConfigPath, message);
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Fact]
    public void Should_RefuseTheProfile_When_ATokenExpandsToARelativeFolder()
    {
        _variables["RELATIVE_SAVES"] = @"Saves\Here";
        Configure(Profile("Skyrim", @"%RELATIVE_SAVES%\Skyrim", CloudRoot));
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Skyrim"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains("'game'", _error.ToString());
        Assert.Contains("full path", _error.ToString());
    }

    [Fact]
    public void Should_RunTheNamedProfile_When_AnotherProfileUsesATokenNotSetHere()
    {
        // A work profile's %OneDriveCommercial% is unset on the home PC; that is no reason
        // to refuse the home profile.
        Configure(Profile("Work", GameRoot, @"%OneDriveCommercial%\Saves"), Profile("Home"));
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Home"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Any<SyncOptions>());
        Assert.Empty(_error.ToString());
    }

    [Fact]
    public void Should_ReportThatProfileAndRunTheRest_When_ATokenIsNotSetUnderAll()
    {
        Configure(Profile("Work", GameRoot, @"%OneDriveCommercial%\Saves"), Profile("Home", SecondGame, SecondCloud));
        Application application = CreateApplication();

        int exitCode = application.Run(["--all"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        string message = _error.ToString();
        Assert.Contains("Profile 'Work'", message);
        Assert.Contains("%OneDriveCommercial%", message);
        Assert.Contains("'cloud'", message);
        Assert.Contains(ConfigPath, message);
        _synchronizer.Received(1).Synchronize(SecondGame, SecondCloud, Arg.Any<SyncOptions>());
        _synchronizer.DidNotReceive().Synchronize(GameRoot, Arg.Any<string>(), Arg.Any<SyncOptions?>());
    }

    [Fact]
    public void Should_SyncWithTheProfileSettings_When_ProfileNamed()
    {
        Configure(new SyncProfile("Skyrim", GameRoot, CloudRoot, SyncMode.FirstToSecond, true, false, 4, ["*.sav"], ["*.log"]));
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
        Configure(Profile("Skyrim"));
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
        Configure(Profile("Skyrim"));
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Skyrim", "--dry-run", "--force"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        _synchronizer.Received(1).Synchronize(GameRoot, CloudRoot, Arg.Is<SyncOptions>(o => o.DryRun));
        Assert.Contains("Would synchronize", _output.ToString());
    }

    [Fact]
    public void Should_NotCreateTheCloudFolder_When_ProfileRunIsADryRun()
    {
        Configure(Profile("Skyrim"));
        Application application = CreateApplication();

        application.Run(["--profile", "Skyrim", "--dry-run"]);

        Assert.False(_fileSystem.Directory.Exists(CloudRoot));
    }

    [Fact]
    public void Should_RunEveryProfileInOrder_When_AllGiven()
    {
        Configure(Profile("A"), Profile("B", SecondGame, SecondCloud));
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
        Configure(Profile("A"), Profile("B", SecondGame, SecondCloud));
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
        Configure(Profile("Gone", @"C:\missing", CloudRoot));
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
        Configure();
        Application application = CreateApplication();

        int exitCode = application.Run(["--all"]);

        Assert.Equal(Application.SuccessExitCode, exitCode);
        Assert.Contains($"No profiles are configured in {ConfigPath}", _output.ToString());
        _synchronizer.DidNotReceiveWithAnyArgs().Synchronize(default!, default!, default);
    }

    [Fact]
    public void Should_ReturnErrorAndNotSync_When_ProfileIsUnknown()
    {
        Configure(Profile("Skyrim"));
        Application application = CreateApplication();

        int exitCode = application.Run(["--profile", "Witcher"]);

        Assert.Equal(Application.ErrorExitCode, exitCode);
        Assert.Contains("Profile not found: Witcher", _error.ToString());
        // Naming the file shows at once when GameKeeper is reading a different one than meant.
        Assert.Contains(ConfigPath, _error.ToString());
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
