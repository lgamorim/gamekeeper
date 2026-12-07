using System.IO.Abstractions.TestingHelpers;
using Xunit;

namespace GameKeeper.App.UnitTests;

public sealed class DataLocationsTests
{
    private const string ExeDirectory = @"C:\tools\gamekeeper";
    private const string AppData = @"C:\Users\me\AppData\Roaming";
    private const string LocalAppData = @"C:\Users\me\AppData\Local";
    private const string MachineName = "PC-ONE";

    [Fact]
    public void Should_UseAppDataPaths_When_NoPortableFolderExists()
    {
        var fileSystem = new MockFileSystem();

        DataLocations locations = Resolve(fileSystem);

        Assert.Equal(@"C:\Users\me\AppData\Roaming\GameKeeper\config.json", locations.ConfigPath);
        Assert.Equal(@"C:\Users\me\AppData\Local\GameKeeper\state", locations.StateDirectory);
    }

    [Fact]
    public void Should_UsePortablePaths_When_PortableFolderExists()
    {
        var fileSystem = new MockFileSystem();
        fileSystem.Directory.CreateDirectory(@"C:\tools\gamekeeper\GameKeeper-data");

        DataLocations locations = Resolve(fileSystem);

        Assert.Equal(@"C:\tools\gamekeeper\GameKeeper-data\config.json", locations.ConfigPath);
        Assert.Equal(@"C:\tools\gamekeeper\GameKeeper-data\state\PC-ONE", locations.StateDirectory);
    }

    [Fact]
    public void Should_KeepEachPcsStateApart_When_ThePortableFolderMovesBetweenThem()
    {
        // Sync state records what one PC last saw. Shared through a USB stick, a baseline from
        // another PC would make files this PC never had look deleted.
        var fileSystem = new MockFileSystem();
        fileSystem.Directory.CreateDirectory(@"C:\tools\gamekeeper\GameKeeper-data");

        DataLocations first = Resolve(fileSystem, machineName: "PC-ONE");
        DataLocations second = Resolve(fileSystem, machineName: "PC-TWO");

        Assert.Equal(first.ConfigPath, second.ConfigPath);
        Assert.Equal(@"C:\tools\gamekeeper\GameKeeper-data\state\PC-ONE", first.StateDirectory);
        Assert.Equal(@"C:\tools\gamekeeper\GameKeeper-data\state\PC-TWO", second.StateDirectory);
    }

    [Fact]
    public void Should_OverrideOnlyTheConfigPath_When_ExplicitConfigGiven()
    {
        var fileSystem = new MockFileSystem();
        fileSystem.Directory.CreateDirectory(@"C:\tools\gamekeeper\GameKeeper-data");

        DataLocations locations = Resolve(fileSystem, configOverride: @"D:\saves\my-config.json");

        Assert.Equal(@"D:\saves\my-config.json", locations.ConfigPath);
        // The state directory is independent: it still follows the portable folder.
        Assert.Equal(@"C:\tools\gamekeeper\GameKeeper-data\state\PC-ONE", locations.StateDirectory);
    }

    [Fact]
    public void Should_OverrideOnlyTheStateDirectory_When_ExplicitStateDirGiven()
    {
        var fileSystem = new MockFileSystem();

        DataLocations locations = Resolve(fileSystem, stateOverride: @"D:\saves\state");

        Assert.Equal(@"D:\saves\state", locations.StateDirectory);
        Assert.Equal(@"C:\Users\me\AppData\Roaming\GameKeeper\config.json", locations.ConfigPath);
    }

    [Fact]
    public void Should_IgnorePortableAndAppData_When_BothOverridesGiven()
    {
        var fileSystem = new MockFileSystem();
        fileSystem.Directory.CreateDirectory(@"C:\tools\gamekeeper\GameKeeper-data");

        DataLocations locations = Resolve(
            fileSystem, configOverride: @"D:\cfg.json", stateOverride: @"D:\state");

        Assert.Equal(@"D:\cfg.json", locations.ConfigPath);
        Assert.Equal(@"D:\state", locations.StateDirectory);
    }

    [Fact]
    public void Should_FallBackToAppData_When_PortableNameIsAFile()
    {
        // A stray file of the same name must not be mistaken for the portable folder.
        var fileSystem = new MockFileSystem();
        fileSystem.AddFile(@"C:\tools\gamekeeper\GameKeeper-data", new MockFileData("not a folder"));

        DataLocations locations = Resolve(fileSystem);

        Assert.Equal(@"C:\Users\me\AppData\Roaming\GameKeeper\config.json", locations.ConfigPath);
        Assert.Equal(@"C:\Users\me\AppData\Local\GameKeeper\state", locations.StateDirectory);
    }

    [Fact]
    public void Should_TreatBlankOverridesAsAbsent_When_Resolving()
    {
        var fileSystem = new MockFileSystem();

        DataLocations locations = Resolve(fileSystem, configOverride: "   ", stateOverride: "");

        Assert.Equal(@"C:\Users\me\AppData\Roaming\GameKeeper\config.json", locations.ConfigPath);
        Assert.Equal(@"C:\Users\me\AppData\Local\GameKeeper\state", locations.StateDirectory);
    }

    [Fact]
    public void Should_CreateNothing_When_Resolving()
    {
        var fileSystem = new MockFileSystem();

        Resolve(fileSystem);

        Assert.False(fileSystem.Directory.Exists(@"C:\Users\me\AppData\Roaming\GameKeeper"));
        Assert.False(fileSystem.Directory.Exists(@"C:\Users\me\AppData\Local\GameKeeper"));
    }

    [Fact]
    public void Should_Throw_When_FileSystemIsNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => DataLocations.TryResolve(null!, ExeDirectory, MachineName, AppData, LocalAppData, null, null, out _, out _));
    }

    [Fact]
    public void Should_Throw_When_TheExecutableDirectoryIsBlank()
    {
        var fileSystem = new MockFileSystem();

        Assert.Throws<ArgumentException>(
            () => DataLocations.TryResolve(fileSystem, " ", MachineName, AppData, LocalAppData, null, null, out _, out _));
    }

    [Fact]
    public void Should_Throw_When_TheMachineNameIsBlank()
    {
        var fileSystem = new MockFileSystem();

        Assert.Throws<ArgumentException>(
            () => DataLocations.TryResolve(fileSystem, ExeDirectory, " ", AppData, LocalAppData, null, null, out _, out _));
    }

    [Theory]
    [InlineData(true, null, null)]                       // portable folder covers both
    [InlineData(false, @"D:\cfg.json", @"D:\state")]    // overrides cover both
    public void Should_Resolve_When_TheAppDataFoldersAreUnknownButNotNeeded(
        bool portable, string? configOverride, string? stateOverride)
    {
        var fileSystem = new MockFileSystem();
        if (portable)
        {
            fileSystem.Directory.CreateDirectory(@"C:\tools\gamekeeper\GameKeeper-data");
        }

        bool resolved = DataLocations.TryResolve(
            fileSystem, ExeDirectory, MachineName, "", " ", configOverride, stateOverride, out DataLocations? locations, out _);

        Assert.True(resolved);
        Assert.NotNull(locations);
    }

    [Theory]
    [InlineData("", LocalAppData, null)]                 // config falls back to an unknown roaming folder
    [InlineData(AppData, " ", null)]                     // state falls back to an unknown local folder
    [InlineData("", "", @"D:\cfg.json")]                 // the config override does not cover the state
    public void Should_FailExplainingTheWayOut_When_ANeededAppDataFolderIsUnknown(
        string appData, string localAppData, string? configOverride)
    {
        var fileSystem = new MockFileSystem();

        bool resolved = DataLocations.TryResolve(
            fileSystem, ExeDirectory, MachineName, appData, localAppData, configOverride, null, out _, out string? problem);

        Assert.False(resolved);
        Assert.NotNull(problem);
        Assert.Contains("GameKeeper-data", problem);
        Assert.Contains("--config", problem);
        Assert.Contains("--state-dir", problem);
    }

    private static DataLocations Resolve(
        MockFileSystem fileSystem,
        string? configOverride = null,
        string? stateOverride = null,
        string machineName = MachineName)
    {
        bool resolved = DataLocations.TryResolve(
            fileSystem, ExeDirectory, machineName, AppData, LocalAppData, configOverride, stateOverride,
            out DataLocations? locations, out string? problem);
        Assert.True(resolved, problem);

        // A successful TryResolve always sets the locations; the assertion above guarantees it.
        return locations!;
    }
}
