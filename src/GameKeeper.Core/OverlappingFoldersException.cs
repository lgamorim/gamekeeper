namespace GameKeeper.Core;

/// <summary>
/// Thrown when the two folders of a pairing are the same folder or one contains the other.
/// Syncing such a pair would copy a folder into itself, so it is refused before anything on
/// disk is touched.
/// </summary>
public sealed class OverlappingFoldersException : Exception
{
    /// <summary>Initializes the exception for an overlapping pair.</summary>
    /// <param name="firstFolder">The first folder, as normalized.</param>
    /// <param name="secondFolder">The second folder, as normalized.</param>
    /// <param name="overlap">How the folders overlap.</param>
    public OverlappingFoldersException(string firstFolder, string secondFolder, FolderOverlap overlap)
        : base(DescribeOverlap(firstFolder, secondFolder, overlap))
    {
        FirstFolder = firstFolder;
        SecondFolder = secondFolder;
        Overlap = overlap;
    }

    /// <summary>The first folder, as normalized.</summary>
    public string FirstFolder { get; }

    /// <summary>The second folder, as normalized.</summary>
    public string SecondFolder { get; }

    /// <summary>How the folders overlap.</summary>
    public FolderOverlap Overlap { get; }

    private static string DescribeOverlap(string firstFolder, string secondFolder, FolderOverlap overlap) =>
        overlap switch
        {
            FolderOverlap.SameFolder => $"Both folders are the same folder: {firstFolder}",
            FolderOverlap.SecondInsideFirst => $"'{secondFolder}' is inside '{firstFolder}'.",
            _ => $"'{firstFolder}' is inside '{secondFolder}'.",
        };
}
