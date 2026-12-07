using Xunit;

namespace GameKeeper.Core.UnitTests;

public sealed class PathTokenExpanderTests
{
    private static readonly Dictionary<string, string> Variables = new(StringComparer.OrdinalIgnoreCase)
    {
        ["APPDATA"] = @"C:\Users\me\AppData\Roaming",
        ["USERPROFILE"] = @"C:\Users\me",
        ["OneDrive"] = @"C:\Users\me\OneDrive",
    };

    private static PathTokenExpander NewExpander() =>
        new(name => Variables.TryGetValue(name, out string? value) ? value : null);

    private static string Expand(string value)
    {
        Assert.True(NewExpander().TryExpand(value, out string expanded, out _));
        return expanded;
    }

    [Fact]
    public void Should_LeavePathUnchanged_When_ItHasNoTokens()
    {
        Assert.Equal(@"C:\Games\Skyrim\saves", Expand(@"C:\Games\Skyrim\saves"));
    }

    [Fact]
    public void Should_ExpandToken_When_AtTheStart()
    {
        Assert.Equal(@"C:\Users\me\OneDrive\Saves", Expand(@"%OneDrive%\Saves"));
    }

    [Fact]
    public void Should_ExpandToken_When_InTheMiddle()
    {
        Assert.Equal(@"D:\C:\Users\me\end", Expand(@"D:\%USERPROFILE%\end"));
    }

    [Fact]
    public void Should_ExpandEveryToken_When_SeveralArePresent()
    {
        Assert.Equal(
            @"C:\Users\me\AppData\Roaming and C:\Users\me",
            Expand(@"%APPDATA% and %USERPROFILE%"));
    }

    [Fact]
    public void Should_MatchTokenName_When_OnlyTheCaseDiffers()
    {
        // Windows environment variables are case-insensitive, and the lookup inherits that.
        Assert.Equal(@"C:\Users\me\OneDrive\Saves", Expand(@"%onedrive%\Saves"));
    }

    [Fact]
    public void Should_ReportTokenAndNotExpand_When_ItIsUnknown()
    {
        // Left unexpanded, '%NOPE%' would be treated as a folder name and the cloud folder
        // would be created under that literal name.
        bool ok = NewExpander().TryExpand(@"%NOPE%\Saves", out string expanded, out string? unresolved);

        Assert.False(ok);
        Assert.Equal("NOPE", unresolved);
        Assert.Equal(@"%NOPE%\Saves", expanded);
    }

    [Fact]
    public void Should_ReportTheFirstUnknownToken_When_SeveralAreUnknown()
    {
        NewExpander().TryExpand(@"%NOPE%\%ALSOBAD%", out _, out string? unresolved);

        Assert.Equal("NOPE", unresolved);
    }

    [Fact]
    public void Should_CountAsUnresolved_When_VariableIsSetToBlank()
    {
        var expander = new PathTokenExpander(_ => "   ");

        Assert.False(expander.TryExpand(@"%SOMETHING%\Saves", out _, out string? unresolved));
        Assert.Equal("SOMETHING", unresolved);
    }

    [Fact]
    public void Should_LeaveLonePercentAlone_When_NoTokenCloses()
    {
        // A single '%' opens no token, so a folder legitimately containing one still works.
        Assert.Equal(@"C:\100%\saves", Expand(@"C:\100%\saves"));
    }

    [Theory]
    [InlineData(@"D:\Saves 50%\Run 100%")]      // a path separator between the two
    [InlineData(@"D:\Saves\50% off 100% fun")]  // whitespace between the two
    [InlineData(@"D:\Saves\a%b:c%d")]           // a colon between the two
    [InlineData(@"D:\Saves\a%b/c%d")]
    public void Should_KeepPercentSignsLiteral_When_WhatTheyEncloseCannotBeAName(string path)
    {
        // Variable names never hold these characters, but a path between two literal percent
        // signs almost always does, so such a pair is not taken for a token that must resolve.
        Assert.Equal(path, Expand(path));
    }

    [Fact]
    public void Should_StillExpandALaterToken_When_AnEarlierPercentIsLiteral()
    {
        Assert.Equal(@"D:\100%\C:\Users\me\OneDrive", Expand(@"D:\100%\%OneDrive%"));
    }

    [Fact]
    public void Should_ExpandNamesWithParentheses_When_WindowsDefinesThem()
    {
        var expander = new PathTokenExpander(name => name == "ProgramFiles(x86)" ? @"C:\Program Files (x86)" : null);

        Assert.True(expander.TryExpand(@"%ProgramFiles(x86)%\Game", out string expanded, out _));
        Assert.Equal(@"C:\Program Files (x86)\Game", expanded);
    }

    [Fact]
    public void Should_LeaveEmptyMarkerAlone_When_TwoPercentsAreAdjacent()
    {
        Assert.Equal(@"C:\a%%b", Expand(@"C:\a%%b"));
    }

    [Fact]
    public void Should_Throw_When_ValueIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => NewExpander().TryExpand(null!, out _, out _));
    }

    [Fact]
    public void Should_Throw_When_LookupIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => new PathTokenExpander(null!));
    }
}
