namespace GameKeeper.Core;

/// <summary>How the two folders of a pairing overlap, when they do.</summary>
public enum FolderOverlap
{
    /// <summary>Both paths name the same folder.</summary>
    SameFolder,

    /// <summary>The second folder lies somewhere inside the first.</summary>
    SecondInsideFirst,

    /// <summary>The first folder lies somewhere inside the second.</summary>
    FirstInsideSecond,
}
