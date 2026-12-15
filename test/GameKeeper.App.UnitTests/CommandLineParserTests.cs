using GameKeeper.Core;
using Xunit;

namespace GameKeeper.App.UnitTests;

public sealed class CommandLineParserTests
{
    [Fact]
    public void Should_AssignGameThenCloud_When_TwoPositionalsGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud"]);

        Assert.False(result.HasError);
        Assert.Equal(@"C:\game", result.GameFolder);
        Assert.Equal(@"C:\cloud", result.CloudFolder);
    }

    [Theory]
    [InlineData("--game", @"C:\game", "--cloud", @"C:\cloud")]
    [InlineData("--cloud", @"C:\cloud", "--game", @"C:\game")]
    [InlineData("-g", @"C:\game", "-c", @"C:\cloud")]
    [InlineData(@"--game=C:\game", @"--cloud=C:\cloud")]
    [InlineData(@"-g=C:\game", @"-c=C:\cloud")]
    public void Should_ResolveNamedOptions_When_GivenInAnyOrderOrSyntax(params string[] args)
    {
        CommandLineParseResult result = CommandLineParser.Parse(args);

        Assert.False(result.HasError);
        Assert.Equal(@"C:\game", result.GameFolder);
        Assert.Equal(@"C:\cloud", result.CloudFolder);
    }

    [Theory]
    [InlineData("--game", @"C:\game", @"C:\cloud")]   // cloud positional
    [InlineData(@"C:\game", "--cloud", @"C:\cloud")]  // game positional
    public void Should_FillRemainingSlot_When_PositionalAndNamedAreMixed(params string[] args)
    {
        CommandLineParseResult result = CommandLineParser.Parse(args);

        Assert.False(result.HasError);
        Assert.Equal(@"C:\game", result.GameFolder);
        Assert.Equal(@"C:\cloud", result.CloudFolder);
    }

    [Fact]
    public void Should_RecognizeOptionNames_When_CasedDifferently()
    {
        CommandLineParseResult result = CommandLineParser.Parse(["--GAME", @"C:\game", "--Cloud", @"C:\cloud"]);

        Assert.False(result.HasError);
        Assert.Equal(@"C:\game", result.GameFolder);
        Assert.Equal(@"C:\cloud", result.CloudFolder);
    }

    [Fact]
    public void Should_Fail_When_TooManyPositionalsGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", @"C:\extra"]);

        Assert.True(result.HasError);
        Assert.Contains("Too many", result.ErrorMessage);
    }

    [Theory]
    [InlineData]                          // no arguments at all
    [InlineData(@"C:\game")]
    [InlineData("--game", @"C:\game")]
    public void Should_Fail_When_RequiredFolderIsMissing(params string[] args)
    {
        CommandLineParseResult result = CommandLineParser.Parse(args);

        Assert.True(result.HasError);
        Assert.Contains("required", result.ErrorMessage);
    }

    [Fact]
    public void Should_Fail_When_GameFolderSpecifiedTwice()
    {
        CommandLineParseResult result = CommandLineParser.Parse(
            ["--game", @"C:\one", "-g", @"C:\two", "--cloud", @"C:\cloud"]);

        Assert.True(result.HasError);
        Assert.Contains("game folder was specified more than once", result.ErrorMessage);
    }

    [Fact]
    public void Should_Fail_When_CloudFolderSpecifiedTwice()
    {
        CommandLineParseResult result = CommandLineParser.Parse(
            ["--cloud", @"C:\one", "-c", @"C:\two", "--game", @"C:\game"]);

        Assert.True(result.HasError);
        Assert.Contains("cloud folder was specified more than once", result.ErrorMessage);
    }

    [Fact]
    public void Should_Fail_When_OptionIsUnknown()
    {
        CommandLineParseResult result = CommandLineParser.Parse(["--bogus", @"C:\game", @"C:\cloud"]);

        Assert.True(result.HasError);
        Assert.Contains("Unknown option: --bogus", result.ErrorMessage);
        Assert.DoesNotContain(@".\", result.ErrorMessage);
    }

    [Fact]
    public void Should_SuggestHowToNameTheFolder_When_AFolderStartsWithADash()
    {
        CommandLineParseResult result = CommandLineParser.Parse(["-Saves", @"C:\cloud"]);

        Assert.True(result.HasError);
        Assert.StartsWith("Unknown option: -Saves.", result.ErrorMessage);
        Assert.Contains(@"If -Saves is a folder, give it as .\-Saves or as a full path.", result.ErrorMessage);
    }

    [Fact]
    public void Should_AcceptTheFolder_When_ADashFolderIsGivenRelativeToTheCurrentOne()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@".\-Saves", @"C:\cloud"]);

        Assert.False(result.HasError);
        Assert.Equal(@".\-Saves", result.GameFolder);
    }

    [Theory]
    [InlineData("--game")]                     // no following value
    [InlineData("--game", "--cloud", @"C:\c")] // value looks like another option
    [InlineData("--game=")]                    // empty inline value
    public void Should_Fail_When_OptionValueIsMissing(params string[] args)
    {
        CommandLineParseResult result = CommandLineParser.Parse(args);

        Assert.True(result.HasError);
        Assert.Contains("Missing value for --game", result.ErrorMessage);
    }

    [Theory]
    [InlineData(@"C:\game", "--cloud")]           // no following value
    [InlineData("-c", "--game", @"C:\game")]      // value looks like another option
    [InlineData(@"C:\game", "-c=")]               // empty short inline value
    public void Should_Fail_When_CloudOptionValueIsMissing(params string[] args)
    {
        CommandLineParseResult result = CommandLineParser.Parse(args);

        Assert.True(result.HasError);
        Assert.Contains("Missing value for --cloud", result.ErrorMessage);
    }

    [Fact]
    public void Should_ExplainTheTrailingBackslash_When_AQuotedFolderSwallowedTheNextArgument()
    {
        // What Windows passes for "C:\Saved Games\" D:\Cloud, as PowerShell tab completion
        // writes it: '\"' is a literal quote, so both folders arrive as one argument.
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\Saved Games"" D:\Cloud"]);

        Assert.True(result.HasError);
        Assert.Contains(@"The folder argument contains a quote (""): C:\Saved Games"" D:\Cloud.", result.ErrorMessage);
        Assert.Contains("trailing backslash", result.ErrorMessage);
        Assert.DoesNotContain("are required", result.ErrorMessage);
    }

    [Theory]
    [InlineData("game folder", "--game", @"C:\Saves"" --cloud", @"D:\Cloud")]
    [InlineData("game folder", @"--game=C:\Saves"" D:\Cloud")]
    [InlineData("cloud folder", @"C:\game", "-c", @"D:\Cloud"" --dry-run")]
    [InlineData("config path", "--config", @"D:\gk\config.json"" --all")]
    [InlineData("state directory", @"C:\game", @"C:\cloud", "--state-dir", @"D:\state"" --dry-run")]
    public void Should_RefuseTheValue_When_APathOptionContainsAQuote(string label, params string[] args)
    {
        CommandLineParseResult result = CommandLineParser.Parse(args);

        Assert.True(result.HasError);
        Assert.StartsWith($@"The {label} contains a quote ("")", result.ErrorMessage);
    }

    [Theory]
    [InlineData(@"C:\saves=old", @"C:\cloud")]        // '=' in a positional
    [InlineData(@"--game=C:\saves=old", @"C:\cloud")] // '=' inside an inline value
    public void Should_KeepAnEqualsSignInTheFolder_When_ThePathContainsOne(params string[] args)
    {
        CommandLineParseResult result = CommandLineParser.Parse(args);

        Assert.False(result.HasError);
        Assert.Equal(@"C:\saves=old", result.GameFolder);
        Assert.Equal(@"C:\cloud", result.CloudFolder);
    }

    [Theory]
    [InlineData("game", "", @"C:\cloud")]                 // empty positional
    [InlineData("game", "   ", @"C:\cloud")]              // blank positional
    [InlineData("game", "--game", "", @"C:\cloud")]       // empty separate value
    [InlineData("cloud", @"C:\game", "")]                 // empty second positional
    [InlineData("cloud", @"C:\game", "--cloud", "  ")]    // blank separate value
    [InlineData("cloud", @"C:\game", "--cloud=")]         // empty inline value
    [InlineData("game", "-g=", @"C:\cloud")]              // empty short inline value
    [InlineData("game", "--game=   ", @"C:\cloud")]       // blank inline value
    [InlineData("cloud", @"C:\game", "-c=  ")]            // blank short inline value
    public void Should_Fail_When_AFolderIsEmpty(string folder, params string[] args)
    {
        // An empty path is never a folder; letting it through only fails later, less clearly.
        CommandLineParseResult result = CommandLineParser.Parse(args);

        Assert.True(result.HasError);
        Assert.Contains(folder, result.ErrorMessage);
    }

    [Fact]
    public void Should_Throw_When_ArgsIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => CommandLineParser.Parse(null!));
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("/?")]
    public void Should_RequestHelp_When_HelpFlagGivenAnywhere(string helpFlag)
    {
        CommandLineParseResult result = CommandLineParser.Parse([helpFlag, @"C:\game", @"C:\cloud"]);

        Assert.True(result.HelpRequested);
        Assert.False(result.HasError);
    }

    [Fact]
    public void Should_RequestHelp_When_HelpFollowsInvalidOptions()
    {
        CommandLineParseResult result = CommandLineParser.Parse(["--bogus", "--help"]);

        Assert.True(result.HelpRequested);
        Assert.False(result.HasError);
    }

    [Fact]
    public void Should_RequestVersion_When_VersionFlagGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse(["--version"]);

        Assert.True(result.VersionRequested);
        Assert.False(result.HasError);
    }

    [Fact]
    public void Should_RequestVersion_When_VersionAppearsAnywhere()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", "--version", "--nonsense"]);

        Assert.True(result.VersionRequested);
        Assert.False(result.HasError);
    }

    [Fact]
    public void Should_PreferHelp_When_HelpAndVersionGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse(["--version", "--help"]);

        Assert.True(result.HelpRequested);
        Assert.False(result.VersionRequested);
    }

    [Fact]
    public void Should_NotRequestVersion_When_VersionFlagAbsent()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud"]);

        Assert.False(result.VersionRequested);
    }

    [Fact]
    public void Should_DefaultToTwoWayMode_When_ModeOptionAbsent()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud"]);

        Assert.False(result.HasError);
        Assert.Equal(SyncMode.Bidirectional, result.Mode);
    }

    [Theory]
    [InlineData("both", SyncMode.Bidirectional)]
    [InlineData("up", SyncMode.FirstToSecond)]
    [InlineData("down", SyncMode.SecondToFirst)]
    [InlineData("BOTH", SyncMode.Bidirectional)]
    [InlineData("UP", SyncMode.FirstToSecond)]
    [InlineData("Down", SyncMode.SecondToFirst)]
    public void Should_MapModeValue_When_ModeOptionGiven(string value, SyncMode expected)
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", "--mode", value]);

        Assert.False(result.HasError);
        Assert.Equal(expected, result.Mode);
    }

    [Theory]
    [InlineData("-m", "up")]
    [InlineData("--mode=up")]
    public void Should_MapModeValue_When_AliasOrInlineSyntaxUsed(params string[] modeArgs)
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", .. modeArgs]);

        Assert.False(result.HasError);
        Assert.Equal(SyncMode.FirstToSecond, result.Mode);
    }

    [Fact]
    public void Should_Fail_When_ModeValueIsUnknown()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", "--mode", "sideways"]);

        Assert.True(result.HasError);
        Assert.Contains("Unknown sync mode: sideways", result.ErrorMessage);
        Assert.Contains("'both', 'up', or 'down'", result.ErrorMessage);
    }

    [Fact]
    public void Should_Fail_When_ModeSpecifiedTwice()
    {
        CommandLineParseResult result = CommandLineParser.Parse(
            [@"C:\game", @"C:\cloud", "--mode", "up", "-m", "down"]);

        Assert.True(result.HasError);
        Assert.Contains("sync mode was specified more than once", result.ErrorMessage);
    }

    [Theory]
    [InlineData(@"C:\game", @"C:\cloud", "--mode")]
    [InlineData(@"C:\game", @"C:\cloud", "--mode=")]
    [InlineData("--mode", "--game", @"C:\game")]
    public void Should_Fail_When_ModeValueIsMissing(params string[] args)
    {
        CommandLineParseResult result = CommandLineParser.Parse(args);

        Assert.True(result.HasError);
        Assert.Contains("Missing value for --mode", result.ErrorMessage);
    }

    [Fact]
    public void Should_LeaveDeletionsOff_When_DeleteFlagAbsent()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud"]);

        Assert.False(result.HasError);
        Assert.False(result.PropagateDeletions);
    }

    [Fact]
    public void Should_EnableDeletionPropagation_When_DeleteFlagGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", "--delete"]);

        Assert.False(result.HasError);
        Assert.True(result.PropagateDeletions);
    }

    [Fact]
    public void Should_CombineFlagsAndNamedOptions_When_GivenTogether()
    {
        CommandLineParseResult result = CommandLineParser.Parse(
            ["--game", @"C:\game", "--cloud", @"C:\cloud", "--mode", "up", "--delete", "--no-backup"]);

        Assert.False(result.HasError);
        Assert.Equal(SyncMode.FirstToSecond, result.Mode);
        Assert.True(result.PropagateDeletions);
        Assert.False(result.CreateBackups);
    }

    [Fact]
    public void Should_KeepBackupsOnAndForceOff_When_NoFlagsGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud"]);

        Assert.True(result.CreateBackups);
        Assert.False(result.Force);
    }

    [Fact]
    public void Should_DisableBackups_When_NoBackupFlagGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", "--no-backup"]);

        Assert.False(result.HasError);
        Assert.False(result.CreateBackups);
    }

    [Fact]
    public void Should_CaptureForce_When_ForceFlagGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse(
            [@"C:\game", @"C:\cloud", "--delete", "--force"]);

        Assert.False(result.HasError);
        Assert.True(result.Force);
    }

    [Fact]
    public void Should_LeaveKeepBackupsUnset_When_OptionAbsent()
    {
        // Unset means "use the engine default" rather than a number duplicated in the parser.
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud"]);

        Assert.False(result.HasError);
        Assert.Null(result.KeepBackups);
    }

    [Theory]
    [InlineData("--keep-backups", "3")]
    [InlineData("--keep-backups=3")]
    public void Should_CaptureKeepBackups_When_OptionGiven(params string[] keepArgs)
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", .. keepArgs]);

        Assert.False(result.HasError);
        Assert.Equal(3, result.KeepBackups);
    }

    [Fact]
    public void Should_CaptureZeroKeepBackups_When_GivenInline()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", "--keep-backups=0"]);

        Assert.False(result.HasError);
        Assert.Equal(0, result.KeepBackups);
    }

    [Fact]
    public void Should_Fail_When_KeepBackupsIsNegativeInline()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", "--keep-backups=-1"]);

        Assert.True(result.HasError);
        Assert.Contains("Invalid value for --keep-backups: -1", result.ErrorMessage);
    }

    [Fact]
    public void Should_Fail_When_KeepBackupsValueLooksLikeAnOption()
    {
        // The lookahead treats a following token starting with '-' as a missing value, so a
        // space-separated negative number lands here rather than in the numeric check.
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", "--keep-backups", "-1"]);

        Assert.True(result.HasError);
        Assert.Contains("Missing value for --keep-backups", result.ErrorMessage);
    }

    [Fact]
    public void Should_Fail_When_KeepBackupsIsNotANumber()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", "--keep-backups", "many"]);

        Assert.True(result.HasError);
        Assert.Contains("keep-backups", result.ErrorMessage);
    }

    [Fact]
    public void Should_Fail_When_KeepBackupsSpecifiedTwice()
    {
        CommandLineParseResult result = CommandLineParser.Parse(
            [@"C:\game", @"C:\cloud", "--keep-backups", "3", "--keep-backups", "4"]);

        Assert.True(result.HasError);
        Assert.Contains("backup count was specified more than once", result.ErrorMessage);
    }

    [Fact]
    public void Should_Fail_When_KeepBackupsValueIsMissing()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", "--keep-backups"]);

        Assert.True(result.HasError);
        Assert.Contains("Missing value for --keep-backups", result.ErrorMessage);
    }

    [Fact]
    public void Should_LeaveThePatternListsEmpty_When_NoFilterOptionsGiven()
    {
        // Empty means every file, not no files.
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud"]);

        Assert.Empty(result.IncludePatterns);
        Assert.Empty(result.ExcludePatterns);
    }

    [Theory]
    [InlineData("--exclude")]
    [InlineData("-x")]
    public void Should_CollectTheExcludePattern_When_OptionGiven(string token)
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", token, "*.log"]);

        Assert.False(result.HasError);
        Assert.Equal(["*.log"], result.ExcludePatterns);
    }

    [Fact]
    public void Should_CollectEveryExcludePattern_When_Repeated()
    {
        CommandLineParseResult result = CommandLineParser.Parse(
            [@"C:\game", @"C:\cloud", "--exclude", "*.log", "-x", "*.tmp", @"--exclude=cache\*"]);

        Assert.False(result.HasError);
        Assert.Equal(["*.log", "*.tmp", @"cache\*"], result.ExcludePatterns);
    }

    [Theory]
    [InlineData("--exclude")]
    [InlineData("--exclude=")]
    public void Should_Fail_When_ExcludeValueIsMissing(params string[] excludeArgs)
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", .. excludeArgs]);

        Assert.True(result.HasError);
        Assert.Contains("Missing value for --exclude", result.ErrorMessage);
    }

    [Theory]
    [InlineData("--include")]
    [InlineData("-i")]
    public void Should_CollectTheIncludePattern_When_OptionGiven(string token)
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", token, "*.sav"]);

        Assert.False(result.HasError);
        Assert.Equal(["*.sav"], result.IncludePatterns);
    }

    [Fact]
    public void Should_CollectEveryIncludePattern_When_Repeated()
    {
        CommandLineParseResult result = CommandLineParser.Parse(
            [@"C:\game", @"C:\cloud", "--include", "*.sav", "--include", "*.cfg"]);

        Assert.Equal(["*.sav", "*.cfg"], result.IncludePatterns);
    }

    [Fact]
    public void Should_CaptureBothLists_When_IncludeAndExcludeAreCombined()
    {
        CommandLineParseResult result = CommandLineParser.Parse(
            [@"C:\game", @"C:\cloud", "--include", "*.sav", "--exclude", @"backup\*"]);

        Assert.Equal(["*.sav"], result.IncludePatterns);
        Assert.Equal([@"backup\*"], result.ExcludePatterns);
    }

    [Fact]
    public void Should_Fail_When_IncludeValueIsMissing()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", "--include"]);

        Assert.True(result.HasError);
        Assert.Contains("Missing value for --include", result.ErrorMessage);
    }

    [Fact]
    public void Should_LeaveDryRunOff_When_FlagAbsent()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud"]);

        Assert.False(result.DryRun);
    }

    [Theory]
    [InlineData("--dry-run")]
    [InlineData("-n")]
    public void Should_EnableDryRun_When_FlagGiven(string flag)
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", flag]);

        Assert.True(result.DryRun);
        Assert.False(result.HasError);
    }

    [Fact]
    public void Should_NotUseProfiles_When_FoldersGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud"]);

        Assert.False(result.UsesProfiles);
        Assert.Null(result.ProfileName);
        Assert.False(result.RunAllProfiles);
    }

    [Theory]
    [InlineData("--profile", "Skyrim")]
    [InlineData("-p", "Skyrim")]
    [InlineData("--profile=Skyrim")]
    public void Should_SelectProfile_When_ProfileOptionGiven(params string[] args)
    {
        CommandLineParseResult result = CommandLineParser.Parse(args);

        Assert.False(result.HasError);
        Assert.Equal("Skyrim", result.ProfileName);
        Assert.True(result.UsesProfiles);
        Assert.Null(result.GameFolder);
        Assert.Null(result.CloudFolder);
    }

    [Fact]
    public void Should_SelectAllProfiles_When_AllFlagGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse(["--all"]);

        Assert.False(result.HasError);
        Assert.True(result.RunAllProfiles);
        Assert.True(result.UsesProfiles);
    }

    [Fact]
    public void Should_AllowDryRun_When_ProfileGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse(["--profile", "Skyrim", "--dry-run"]);

        Assert.False(result.HasError);
        Assert.Equal("Skyrim", result.ProfileName);
        Assert.True(result.DryRun);
    }

    [Fact]
    public void Should_AllowForce_When_ProfileGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse(["--profile", "Skyrim", "--force"]);

        Assert.False(result.HasError);
        Assert.True(result.Force);
        Assert.Equal("Skyrim", result.ProfileName);
    }

    [Fact]
    public void Should_Fail_When_ProfileAndAllAreBothGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse(["--profile", "Skyrim", "--all"]);

        Assert.True(result.HasError);
        Assert.Contains("either a profile name or --all", result.ErrorMessage);
    }

    [Theory]
    [InlineData("--profile", "Skyrim", @"C:\game", @"C:\cloud")]  // folder positionals
    [InlineData("--all", "--game", @"C:\game")]                    // named folder option
    [InlineData("--all", "--cloud", @"C:\cloud")]
    [InlineData("--all", "--mode", "up")]                          // mode option
    [InlineData("--all", "--exclude", "*.log")]                    // exclude option
    [InlineData("--profile", "Skyrim", "--include", "*.sav")]      // include option
    [InlineData("--all", "--delete")]                              // delete flag
    [InlineData("--all", "--no-backup")]                           // backup flag
    [InlineData("--profile", "Skyrim", "--keep-backups", "3")]     // backup count
    [InlineData("--all", "--keep-backups", "3")]
    public void Should_Fail_When_ProfileCombinedWithFolderOptions(params string[] args)
    {
        // A profile owns every per-pairing setting, so accepting one here would silently
        // override whatever the profile said.
        CommandLineParseResult result = CommandLineParser.Parse(args);

        Assert.True(result.HasError);
        Assert.Contains("Profile options cannot be combined with folder options", result.ErrorMessage);
    }

    [Fact]
    public void Should_Fail_When_ProfileSpecifiedTwice()
    {
        CommandLineParseResult result = CommandLineParser.Parse(["--profile", "A", "--profile", "B"]);

        Assert.True(result.HasError);
        Assert.Contains("profile was specified more than once", result.ErrorMessage);
    }

    [Theory]
    [InlineData("--profile")]
    [InlineData("-p")]
    [InlineData("--profile=")]
    [InlineData("--profile", "--all")]
    public void Should_Fail_When_ProfileValueIsMissing(params string[] args)
    {
        CommandLineParseResult result = CommandLineParser.Parse(args);

        Assert.True(result.HasError);
        Assert.Contains("Missing value for --profile", result.ErrorMessage);
    }

    [Fact]
    public void Should_LeaveDataLocationsUnset_When_OptionsAbsent()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud"]);

        Assert.Null(result.ConfigPath);
        Assert.Null(result.StateDirectory);
    }

    [Fact]
    public void Should_CaptureConfigAndStateDirectory_When_GivenWithFolders()
    {
        CommandLineParseResult result = CommandLineParser.Parse(
            [@"C:\game", @"C:\cloud", "--config", @"D:\cfg.json", "--state-dir", @"D:\state"]);

        Assert.False(result.HasError);
        Assert.Equal(@"C:\game", result.GameFolder);
        Assert.Equal(@"D:\cfg.json", result.ConfigPath);
        Assert.Equal(@"D:\state", result.StateDirectory);
    }

    [Fact]
    public void Should_CaptureConfig_When_GivenInline()
    {
        CommandLineParseResult result = CommandLineParser.Parse(
            [@"C:\game", @"C:\cloud", @"--config=D:\cfg.json"]);

        Assert.Equal(@"D:\cfg.json", result.ConfigPath);
    }

    [Fact]
    public void Should_AllowDataLocationOptions_When_ProfileGiven()
    {
        // Unlike folder options, these are global: they say where the profile file itself
        // lives, so they must be usable alongside --profile and --all.
        CommandLineParseResult result = CommandLineParser.Parse(
            ["--profile", "Skyrim", "--config", @"D:\cfg.json", "--state-dir", @"D:\state"]);

        Assert.False(result.HasError);
        Assert.Equal("Skyrim", result.ProfileName);
        Assert.Equal(@"D:\cfg.json", result.ConfigPath);
        Assert.Equal(@"D:\state", result.StateDirectory);
    }

    [Fact]
    public void Should_AllowDataLocationOptions_When_AllGiven()
    {
        CommandLineParseResult result = CommandLineParser.Parse(["--all", "--config", @"D:\cfg.json"]);

        Assert.False(result.HasError);
        Assert.True(result.RunAllProfiles);
        Assert.Equal(@"D:\cfg.json", result.ConfigPath);
    }

    [Fact]
    public void Should_Fail_When_ConfigSpecifiedTwice()
    {
        CommandLineParseResult result = CommandLineParser.Parse(
            [@"C:\game", @"C:\cloud", "--config", "a.json", "--config", "b.json"]);

        Assert.True(result.HasError);
        Assert.Contains("config path was specified more than once", result.ErrorMessage);
    }

    [Fact]
    public void Should_Fail_When_StateDirectorySpecifiedTwice()
    {
        CommandLineParseResult result = CommandLineParser.Parse(
            [@"C:\game", @"C:\cloud", "--state-dir", "a", "--state-dir", "b"]);

        Assert.True(result.HasError);
        Assert.Contains("state directory was specified more than once", result.ErrorMessage);
    }

    [Theory]
    [InlineData("--config")]
    [InlineData("--config=")]
    public void Should_Fail_When_ConfigValueIsMissing(params string[] configArgs)
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", .. configArgs]);

        Assert.True(result.HasError);
        Assert.Contains("Missing value for --config", result.ErrorMessage);
    }

    [Fact]
    public void Should_Fail_When_StateDirectoryValueIsMissing()
    {
        CommandLineParseResult result = CommandLineParser.Parse([@"C:\game", @"C:\cloud", "--state-dir"]);

        Assert.True(result.HasError);
        Assert.Contains("Missing value for --state-dir", result.ErrorMessage);
    }

    [Fact]
    public void Should_TreatShortConfigAsCloud_When_DashCGiven()
    {
        // --config deliberately has no short form: -c is the cloud folder.
        CommandLineParseResult result = CommandLineParser.Parse(["-g", @"C:\game", "-c", @"C:\cloud"]);

        Assert.False(result.HasError);
        Assert.Equal(@"C:\cloud", result.CloudFolder);
        Assert.Null(result.ConfigPath);
    }
}
