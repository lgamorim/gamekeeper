using Xunit;

namespace GameKeeper.Core.UnitTests;

public sealed class PathFilterTests
{
    [Fact]
    public void Should_AllowEverything_When_NoPatternsGiven()
    {
        var filter = new PathFilter([], []);

        Assert.True(filter.AllowsFile("save.dat"));
        Assert.True(filter.AllowsFile(@"slots\quick.sav"));
        Assert.True(filter.AllowsDirectory("slots"));
    }

    [Fact]
    public void Should_BlockMatchingFiles_When_OnlyExcludesGiven()
    {
        var filter = new PathFilter([], ["*.log"]);

        Assert.False(filter.AllowsFile("debug.log"));
        Assert.False(filter.AllowsFile(@"logs\verbose.log"));
        Assert.True(filter.AllowsFile("save.dat"));
    }

    [Fact]
    public void Should_AllowNothingElse_When_IncludesGiven()
    {
        var filter = new PathFilter(["*.sav"], []);

        Assert.True(filter.AllowsFile("save.sav"));
        Assert.True(filter.AllowsFile(@"slots\quick.sav"));
        Assert.False(filter.AllowsFile("config.ini"));
        Assert.False(filter.AllowsFile("debug.log"));
    }

    [Fact]
    public void Should_AllowAnyOfThem_When_SeveralIncludesGiven()
    {
        var filter = new PathFilter(["*.sav", "*.cfg"], []);

        Assert.True(filter.AllowsFile("a.sav"));
        Assert.True(filter.AllowsFile("b.cfg"));
        Assert.False(filter.AllowsFile("c.log"));
    }

    [Fact]
    public void Should_LetTheExcludeWin_When_BothListsMatch()
    {
        // Narrow with includes, then carve an exception out with an exclude.
        var filter = new PathFilter(["*.sav"], [@"backup\*"]);

        Assert.True(filter.AllowsFile("quick.sav"));
        Assert.False(filter.AllowsFile(@"backup\old.sav"));
    }

    [Fact]
    public void Should_NotApplyIncludesToDirectories_When_Deciding()
    {
        // A directory is a container, not a file: requiring it to match '*.sav' would filter
        // out every directory and silently stop empty folders being replicated.
        var filter = new PathFilter(["*.sav"], []);

        Assert.True(filter.AllowsDirectory("slots"));
        Assert.True(filter.AllowsDirectory(@"slots\autosave"));
    }

    [Fact]
    public void Should_StillApplyExcludesToDirectories_When_Deciding()
    {
        var filter = new PathFilter(["*.sav"], ["cache*"]);

        Assert.False(filter.AllowsDirectory("cache"));
        Assert.True(filter.AllowsDirectory("slots"));
    }

    [Theory]
    [InlineData("Logs")]
    [InlineData(@"Logs\")]
    [InlineData("Logs/")]
    [InlineData("logs")]
    public void Should_ExcludeEverythingInside_When_AnExcludeNamesAFolder(string pattern)
    {
        // The pattern matched only the folder's own path, so its files - the point of
        // excluding it - still synced.
        var filter = new PathFilter([], [pattern]);

        Assert.False(filter.AllowsFile(@"Logs\a.txt"));
        Assert.False(filter.AllowsFile(@"Logs\deep\b.txt"));
        Assert.False(filter.AllowsDirectory("Logs"));
        Assert.False(filter.AllowsDirectory(@"Logs\sub"));
    }

    [Theory]
    [InlineData("Logs.txt")]
    [InlineData("LogsArchive.sav")]
    [InlineData(@"OtherLogs\a.txt")]
    [InlineData(@"saves\Logs\a.txt")]    // the pattern names the top-level folder only
    public void Should_LeaveOtherPathsAlone_When_AnExcludeNamesAFolder(string path)
    {
        var filter = new PathFilter([], ["Logs"]);

        Assert.True(filter.AllowsFile(path));
    }

    [Fact]
    public void Should_ExcludeTheFolderAtAnyDepth_When_ThePatternStartsWithAWildcard()
    {
        var filter = new PathFilter([], [@"*\Logs"]);

        Assert.False(filter.AllowsFile(@"saves\Logs\a.txt"));
        Assert.False(filter.AllowsFile(@"a\b\Logs\c\d.txt"));
        Assert.True(filter.AllowsFile(@"saves\Logs.txt"));
    }

    [Fact]
    public void Should_NotIncludeAFoldersContents_When_AnIncludeNamesTheFolder()
    {
        // Includes name files. Widening one to a folder's contents would widen what --delete
        // can reach, so only excludes take a folder's contents with them.
        var filter = new PathFilter(["slots"], []);

        Assert.False(filter.AllowsFile(@"slots\a.sav"));
    }

    [Fact]
    public void Should_IgnoreBlankPatterns_When_Constructed()
    {
        // A blank include must not be read as "include nothing".
        var filter = new PathFilter(["   ", ""], []);

        Assert.True(filter.AllowsFile("anything.dat"));
    }

    [Fact]
    public void Should_Throw_When_PatternListsAreNull()
    {
        Assert.Throws<ArgumentNullException>(() => new PathFilter(null!, []));
        Assert.Throws<ArgumentNullException>(() => new PathFilter([], null!));
    }

    [Fact]
    public void Should_Throw_When_PathIsNull()
    {
        var filter = new PathFilter([], []);

        Assert.Throws<ArgumentNullException>(() => filter.AllowsFile(null!));
        Assert.Throws<ArgumentNullException>(() => filter.AllowsDirectory(null!));
    }
}
