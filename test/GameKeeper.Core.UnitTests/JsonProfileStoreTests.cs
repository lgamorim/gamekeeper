using System.IO.Abstractions.TestingHelpers;
using Xunit;

namespace GameKeeper.Core.UnitTests;

public sealed class JsonProfileStoreTests
{
    private const string ConfigPath = @"C:\config\config.json";

    [Fact]
    public void Should_ReturnNoProfiles_When_FileIsMissing()
    {
        var store = new JsonProfileStore(new MockFileSystem(), ConfigPath);

        Assert.Empty(store.LoadAll().Profiles);
    }

    [Fact]
    public void Should_ThrowFileNotFound_When_AFileThatMustExistIsMissing()
    {
        // A config path the user named (--config) that is missing is a typo or an unplugged
        // drive, not "no profiles": a scheduled --all would otherwise succeed and sync nothing.
        var store = new JsonProfileStore(new MockFileSystem(), ConfigPath, requireFile: true);

        var error = Assert.Throws<FileNotFoundException>(() => store.LoadAll());

        Assert.Contains(ConfigPath, error.Message);
    }

    [Fact]
    public void Should_ReportTheConfigPath_When_AskedForItsLocation()
    {
        var store = new JsonProfileStore(new MockFileSystem(), ConfigPath);

        Assert.Equal(ConfigPath, store.Location);
    }

    [Fact]
    public void Should_LeaveTokensForTheRunToExpand_When_PathsUseThem()
    {
        // A token may be set on one PC and not another, so expanding it is the run's job: one
        // profile's machine-specific token must not stop the file from loading.
        var store = StoreWith("""
            {
              "profiles": [
                {
                  "name": "Work",
                  "game": "%USERPROFILE%\\Documents\\My Games\\Skyrim\\Saves",
                  "cloud": "%OneDriveCommercial%\\GameSaves\\Skyrim"
                }
              ]
            }
            """);

        SyncProfile profile = Assert.Single(store.LoadAll().Profiles);

        Assert.Equal(@"%USERPROFILE%\Documents\My Games\Skyrim\Saves", profile.Game);
        Assert.Equal(@"%OneDriveCommercial%\GameSaves\Skyrim", profile.Cloud);
    }

    [Fact]
    public void Should_LeavePathsUnchanged_When_TheyHaveNoTokens()
    {
        var store = StoreWith("""
            {
              "profiles": [
                { "name": "A", "game": "D:\\Games\\A", "cloud": "E:\\Cloud\\A" }
              ]
            }
            """);

        SyncProfile profile = Assert.Single(store.LoadAll().Profiles);

        Assert.Equal(@"D:\Games\A", profile.Game);
        Assert.Equal(@"E:\Cloud\A", profile.Cloud);
    }

    [Fact]
    public void Should_ReadEveryField_When_AllAreSet()
    {
        var store = StoreWith("""
            {
              "profiles": [
                {
                  "name": "Witcher3",
                  "game": "C:\\Games\\Witcher3\\saves",
                  "cloud": "C:\\Cloud\\Witcher3",
                  "mode": "up",
                  "delete": true,
                  "backup": false,
                  "keepBackups": 3,
                  "include": [ "*.sav" ],
                  "exclude": [ "*.log", "cache*" ]
                }
              ]
            }
            """);

        SyncProfile profile = Assert.Single(store.LoadAll().Profiles);

        Assert.Equal("Witcher3", profile.Name);
        Assert.Equal(@"C:\Games\Witcher3\saves", profile.Game);
        Assert.Equal(@"C:\Cloud\Witcher3", profile.Cloud);
        Assert.Equal(SyncMode.FirstToSecond, profile.Mode);
        Assert.True(profile.PropagateDeletions);
        Assert.False(profile.CreateBackups);
        Assert.Equal(3, profile.KeepBackups);
        Assert.Equal(["*.sav"], profile.Include);
        Assert.Equal(["*.log", "cache*"], profile.Exclude);
    }

    [Fact]
    public void Should_NotWarn_When_EverySettingIsKnown()
    {
        var store = StoreWith("""
            {
              "profiles": [
                {
                  "name": "P", "game": "C:\\g", "cloud": "C:\\c", "mode": "up", "delete": true,
                  "backup": false, "keepBackups": 3, "include": [ "*.sav" ], "exclude": [ "*.log" ]
                }
              ]
            }
            """);

        Assert.Empty(store.LoadAll().Warnings);
    }

    [Fact]
    public void Should_WarnAndUseTheDefault_When_AProfileHasAnUnknownSetting()
    {
        // A misspelt key used to vanish silently: 'keep-backups': 0 kept 10 backups, not all.
        var store = StoreWith("""
            { "profiles": [ { "name": "Skyrim", "game": "C:\\g", "cloud": "C:\\c", "keep-backups": 0 } ] }
            """);

        ProfileConfiguration configuration = store.LoadAll();

        Assert.Equal(SyncOptions.Default.KeepBackups, Assert.Single(configuration.Profiles).KeepBackups);
        string warning = Assert.Single(configuration.Warnings);
        Assert.Contains("'Skyrim'", warning);
        Assert.Contains("'keep-backups'", warning);
        Assert.Contains("keepBackups", warning);    // the list of settings it may have meant
        Assert.Contains(ConfigPath, warning);
    }

    [Fact]
    public void Should_Warn_When_TheFileHasAnUnknownTopLevelSetting()
    {
        var store = StoreWith("""
            { "profile": [ ], "profiles": [ { "name": "P", "game": "C:\\g", "cloud": "C:\\c" } ] }
            """);

        ProfileConfiguration configuration = store.LoadAll();

        Assert.Single(configuration.Profiles);
        string warning = Assert.Single(configuration.Warnings);
        Assert.Contains("'profile'", warning);
        Assert.Contains("'profiles'", warning);
        Assert.Contains(ConfigPath, warning);
    }

    [Fact]
    public void Should_KeepEveryBackup_When_KeepBackupsIsZero()
    {
        // Zero is a meaningful setting, not a missing one, so it must survive the default.
        var store = StoreWith("""
            { "profiles": [ { "name": "P", "game": "C:\\g", "cloud": "C:\\c", "keepBackups": 0 } ] }
            """);

        Assert.Equal(0, Assert.Single(store.LoadAll().Profiles).KeepBackups);
    }

    [Fact]
    public void Should_Throw_When_KeepBackupsIsNegative()
    {
        var store = StoreWith("""
            { "profiles": [ { "name": "P", "game": "C:\\g", "cloud": "C:\\c", "keepBackups": -1 } ] }
            """);

        var error = Assert.Throws<InvalidDataException>(() => store.LoadAll());

        Assert.Contains("Profile 'P'", error.Message);
        Assert.Contains("keepBackups", error.Message);
        Assert.Contains(ConfigPath, error.Message);
    }

    [Fact]
    public void Should_MeanEveryFile_When_IncludeIsOmitted()
    {
        var store = StoreWith("""
            {
              "profiles": [
                { "name": "A", "game": "C:\\g", "cloud": "C:\\c" }
              ]
            }
            """);

        SyncProfile profile = Assert.Single(store.LoadAll().Profiles);

        Assert.Empty(profile.Include);
    }

    [Fact]
    public void Should_UseDefaults_When_OptionalFieldsAreOmitted()
    {
        var store = StoreWith("""
            { "profiles": [ { "name": "Minimal", "game": "C:\\g", "cloud": "C:\\c" } ] }
            """);

        SyncProfile profile = Assert.Single(store.LoadAll().Profiles);

        Assert.Equal(SyncMode.Bidirectional, profile.Mode);
        Assert.False(profile.PropagateDeletions);
        Assert.True(profile.CreateBackups);
        Assert.Equal(SyncOptions.Default.KeepBackups, profile.KeepBackups);
        Assert.Empty(profile.Exclude);
    }

    [Fact]
    public void Should_MatchPropertyNames_When_OnlyTheCaseDiffers()
    {
        var store = StoreWith("""
            { "Profiles": [ { "Name": "P", "Game": "C:\\g", "Cloud": "C:\\c" } ] }
            """);

        Assert.Equal("P", Assert.Single(store.LoadAll().Profiles).Name);
    }

    [Fact]
    public void Should_AcceptCommentsAndTrailingCommas_When_HandEdited()
    {
        var store = StoreWith("""
            {
              // Hand-written config files tend to pick up both of these.
              "profiles": [
                { "name": "P", "game": "C:\\g", "cloud": "C:\\c", },
              ],
            }
            """);

        Assert.Equal("P", Assert.Single(store.LoadAll().Profiles).Name);
    }

    [Fact]
    public void Should_ReturnNoProfiles_When_DocumentHasNoProfilesArray()
    {
        var store = StoreWith("{ }");

        Assert.Empty(store.LoadAll().Profiles);
    }

    [Fact]
    public void Should_Throw_When_JsonIsMalformed()
    {
        var store = StoreWith("{ this is not json");

        var error = Assert.Throws<InvalidDataException>(() => store.LoadAll());

        Assert.Contains("line 1", error.Message);
        Assert.Contains(ConfigPath, error.Message);
    }

    [Fact]
    public void Should_NameTheLineAndValue_When_AValueHasTheWrongType()
    {
        // The JSON is well formed; the value is text where a list of patterns belongs.
        var store = StoreWith("""
            {
              "profiles": [
                { "name": "P", "game": "C:\\g", "cloud": "C:\\c", "include": "*.sav" }
              ]
            }
            """);

        var error = Assert.Throws<InvalidDataException>(() => store.LoadAll());

        Assert.Contains("line 3", error.Message);
        Assert.Contains("$.profiles[0].include", error.Message);
        Assert.Contains("wrong type", error.Message);
        Assert.Contains(ConfigPath, error.Message);
    }

    [Fact]
    public void Should_Throw_When_ProfileIsMissingARequiredField()
    {
        var store = StoreWith("""
            { "profiles": [ { "name": "NoGame", "cloud": "C:\\c" } ] }
            """);

        var error = Assert.Throws<InvalidDataException>(() => store.LoadAll());

        Assert.Contains("Profile 'NoGame'", error.Message);
        Assert.Contains("'game'", error.Message);
        Assert.Contains(ConfigPath, error.Message);
    }

    [Fact]
    public void Should_NameTheEntryByPosition_When_AProfileHasNoName()
    {
        var store = StoreWith("""
            { "profiles": [ { "name": "A", "game": "C:\\g", "cloud": "C:\\c" }, { "game": "C:\\g", "cloud": "C:\\c" } ] }
            """);

        var error = Assert.Throws<InvalidDataException>(() => store.LoadAll());

        Assert.Contains("Profile entry 2", error.Message);
        Assert.Contains("'name'", error.Message);
        Assert.Contains(ConfigPath, error.Message);
    }

    [Fact]
    public void Should_ThrowNamingTheEntry_When_AProfileEntryIsNull()
    {
        var store = StoreWith("""
            { "profiles": [ { "name": "P", "game": "C:\\g", "cloud": "C:\\c" }, null ] }
            """);

        var error = Assert.Throws<InvalidDataException>(() => store.LoadAll());

        Assert.Contains("entry 2", error.Message);
        Assert.Contains(ConfigPath, error.Message);
    }

    [Fact]
    public void Should_Throw_When_ModeIsUnknown()
    {
        var store = StoreWith("""
            { "profiles": [ { "name": "P", "game": "C:\\g", "cloud": "C:\\c", "mode": "sideways" } ] }
            """);

        var error = Assert.Throws<InvalidDataException>(() => store.LoadAll());

        Assert.Contains("Profile 'P'", error.Message);
        Assert.Contains("'mode'", error.Message);
        Assert.Contains("sideways", error.Message);
        Assert.Contains(ConfigPath, error.Message);
    }

    [Fact]
    public void Should_Throw_When_ConstructorArgumentsAreInvalid()
    {
        var fileSystem = new MockFileSystem();

        Assert.Throws<ArgumentNullException>(() => new JsonProfileStore(null!, ConfigPath));
        Assert.Throws<ArgumentException>(() => new JsonProfileStore(fileSystem, " "));
    }

    private static JsonProfileStore StoreWith(string json)
    {
        var fileSystem = new MockFileSystem();
        fileSystem.AddFile(ConfigPath, new MockFileData(json));
        return new JsonProfileStore(fileSystem, ConfigPath);
    }
}
