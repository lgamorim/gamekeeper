using System.IO.Abstractions.TestingHelpers;
using Xunit;

namespace GameKeeper.Core.UnitTests;

public sealed class JsonProfileStoreTests
{
    private const string ConfigPath = @"C:\config\config.json";

    private static readonly Dictionary<string, string> Variables = new(StringComparer.OrdinalIgnoreCase)
    {
        ["OneDrive"] = @"C:\Users\me\OneDrive",
        ["USERPROFILE"] = @"C:\Users\me",
    };

    private static PathTokenExpander NewExpander() =>
        new(name => Variables.TryGetValue(name, out string? value) ? value : null);

    [Fact]
    public void Should_ReturnNoProfiles_When_FileIsMissing()
    {
        var store = new JsonProfileStore(new MockFileSystem(), ConfigPath, NewExpander());

        Assert.Empty(store.LoadAll());
    }

    [Fact]
    public void Should_ExpandTokens_When_GameAndCloudPathsUseThem()
    {
        var store = StoreWith("""
            {
              "profiles": [
                {
                  "name": "Skyrim",
                  "game": "%USERPROFILE%\\Documents\\My Games\\Skyrim\\Saves",
                  "cloud": "%OneDrive%\\GameSaves\\Skyrim"
                }
              ]
            }
            """);

        SyncProfile profile = Assert.Single(store.LoadAll());

        Assert.Equal(@"C:\Users\me\Documents\My Games\Skyrim\Saves", profile.Game);
        Assert.Equal(@"C:\Users\me\OneDrive\GameSaves\Skyrim", profile.Cloud);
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

        SyncProfile profile = Assert.Single(store.LoadAll());

        Assert.Equal(@"D:\Games\A", profile.Game);
        Assert.Equal(@"E:\Cloud\A", profile.Cloud);
    }

    [Fact]
    public void Should_NameProfileAndField_When_ATokenIsUnknown()
    {
        // Passing '%NOPE%' through would have the cloud folder created under that literal name.
        var store = StoreWith("""
            {
              "profiles": [
                { "name": "Skyrim", "game": "C:\\g", "cloud": "%NOPE%\\Saves" }
              ]
            }
            """);

        var error = Assert.Throws<InvalidDataException>(() => store.LoadAll());

        Assert.Contains("NOPE", error.Message);
        Assert.Contains("Skyrim", error.Message);
        Assert.Contains("cloud", error.Message);
        Assert.Contains(ConfigPath, error.Message);
    }

    [Fact]
    public void Should_NotExpandTokens_When_TheyAppearInPatterns()
    {
        // Include and exclude are relative-path globs, not locations, so a '%' in one is
        // matched literally rather than treated as a token that must resolve.
        var store = StoreWith("""
            {
              "profiles": [
                { "name": "A", "game": "C:\\g", "cloud": "C:\\c", "exclude": [ "%NOPE%*" ] }
              ]
            }
            """);

        SyncProfile profile = Assert.Single(store.LoadAll());

        Assert.Equal(["%NOPE%*"], profile.Exclude);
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

        SyncProfile profile = Assert.Single(store.LoadAll());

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
    public void Should_KeepEveryBackup_When_KeepBackupsIsZero()
    {
        // Zero is a meaningful setting, not a missing one, so it must survive the default.
        var store = StoreWith("""
            { "profiles": [ { "name": "P", "game": "C:\\g", "cloud": "C:\\c", "keepBackups": 0 } ] }
            """);

        Assert.Equal(0, Assert.Single(store.LoadAll()).KeepBackups);
    }

    [Fact]
    public void Should_Throw_When_KeepBackupsIsNegative()
    {
        var store = StoreWith("""
            { "profiles": [ { "name": "P", "game": "C:\\g", "cloud": "C:\\c", "keepBackups": -1 } ] }
            """);

        var error = Assert.Throws<InvalidDataException>(() => store.LoadAll());

        Assert.Contains("keepBackups", error.Message);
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

        SyncProfile profile = Assert.Single(store.LoadAll());

        Assert.Empty(profile.Include);
    }

    [Fact]
    public void Should_UseDefaults_When_OptionalFieldsAreOmitted()
    {
        var store = StoreWith("""
            { "profiles": [ { "name": "Minimal", "game": "C:\\g", "cloud": "C:\\c" } ] }
            """);

        SyncProfile profile = Assert.Single(store.LoadAll());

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

        Assert.Equal("P", Assert.Single(store.LoadAll()).Name);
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

        Assert.Equal("P", Assert.Single(store.LoadAll()).Name);
    }

    [Fact]
    public void Should_ReturnNoProfiles_When_DocumentHasNoProfilesArray()
    {
        var store = StoreWith("{ }");

        Assert.Empty(store.LoadAll());
    }

    [Fact]
    public void Should_Throw_When_JsonIsMalformed()
    {
        var store = StoreWith("{ this is not json");

        var error = Assert.Throws<InvalidDataException>(() => store.LoadAll());

        Assert.Contains("not valid JSON", error.Message);
        Assert.Contains(ConfigPath, error.Message);
    }

    [Fact]
    public void Should_Throw_When_ProfileIsMissingARequiredField()
    {
        var store = StoreWith("""
            { "profiles": [ { "name": "NoGame", "cloud": "C:\\c" } ] }
            """);

        var error = Assert.Throws<InvalidDataException>(() => store.LoadAll());

        Assert.Contains("'game'", error.Message);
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

        Assert.Contains("sideways", error.Message);
    }

    [Fact]
    public void Should_Throw_When_ConstructorArgumentsAreInvalid()
    {
        var fileSystem = new MockFileSystem();

        Assert.Throws<ArgumentNullException>(() => new JsonProfileStore(null!, ConfigPath, NewExpander()));
        Assert.Throws<ArgumentException>(() => new JsonProfileStore(fileSystem, " ", NewExpander()));
        Assert.Throws<ArgumentNullException>(() => new JsonProfileStore(fileSystem, ConfigPath, null!));
    }

    private static JsonProfileStore StoreWith(string json)
    {
        var fileSystem = new MockFileSystem();
        fileSystem.AddFile(ConfigPath, new MockFileData(json));
        return new JsonProfileStore(fileSystem, ConfigPath, NewExpander());
    }
}
