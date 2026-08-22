using System.IO.Abstractions.TestingHelpers;
using Xunit;

namespace GameKeeper.App.UnitTests;

public sealed class DataLocationsTests
{
    private const string ExeDirectory = @"C:\tools\gamekeeper";
    private const string AppData = @"C:\Users\me\AppData\Roaming";
    private const string LocalAppData = @"C:\Users\me\AppData\Local";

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
        Assert.Equal(@"C:\tools\gamekeeper\GameKeeper-data\state", locations.StateDirectory);
    }

    [Fact]
    public void Should_OverrideOnlyTheConfigPath_When_ExplicitConfigGiven()
    {
        var fileSystem = new MockFileSystem();
        fileSystem.Directory.CreateDirectory(@"C:\tools\gamekeeper\GameKeeper-data");

        DataLocations locations = Resolve(fileSystem, configOverride: @"D:\saves\my-config.json");

        Assert.Equal(@"D:\saves\my-config.json", locations.ConfigPath);
        // The state directory is independent: it still follows the portable folder.
        Assert.Equal(@"C:\tools\gamekeeper\GameKeeper-data\state", locations.StateDirectory);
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
            () => DataLocations.Resolve(null!, ExeDirectory, AppData, LocalAppData, null, null));
    }

    [Theory]
    [InlineData(" ", AppData, LocalAppData)]
    [InlineData(ExeDirectory, "", LocalAppData)]
    [InlineData(ExeDirectory, AppData, " ")]
    public void Should_Throw_When_ABaseDirectoryIsBlank(string exe, string appData, string localAppData)
    {
        var fileSystem = new MockFileSystem();

        Assert.Throws<ArgumentException>(
            () => DataLocations.Resolve(fileSystem, exe, appData, localAppData, null, null));
    }

    private static DataLocations Resolve(
        MockFileSystem fileSystem,
        string? configOverride = null,
        string? stateOverride = null) =>
        DataLocations.Resolve(fileSystem, ExeDirectory, AppData, LocalAppData, configOverride, stateOverride);
}
