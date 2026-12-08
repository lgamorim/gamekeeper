using System.Collections.ObjectModel;

namespace GameKeeper.Core;

/// <summary>The outcome of a synchronization run: one entry per file the run considered.</summary>
public sealed class SyncResult
{
    /// <summary>Initializes a result from the per-file outcomes.</summary>
    /// <param name="files">The per-file outcomes.</param>
    public SyncResult(IEnumerable<SyncedFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        Files = new ReadOnlyCollection<SyncedFile>([.. files]);
    }

    /// <summary>The per-file outcomes, in case-insensitive path order.</summary>
    public IReadOnlyList<SyncedFile> Files { get; }

    /// <summary>
    /// How many of the run's files the previous run's baseline was tracking. New files are not
    /// counted, so this is the measure a share of deletions is judged against.
    /// </summary>
    public int TrackedFiles { get; init; }

    /// <summary>
    /// The empty folders mirrored into the first folder (or that would be, on a dry run), as
    /// relative paths in path order. Folders created to hold a copied file are not included.
    /// </summary>
    public IReadOnlyList<string> FoldersCreatedInFirst { get; init; } = [];

    /// <summary>
    /// The empty folders mirrored into the second folder (or that would be, on a dry run), as
    /// relative paths in path order. Folders created to hold a copied file are not included.
    /// </summary>
    public IReadOnlyList<string> FoldersCreatedInSecond { get; init; } = [];

    /// <summary>
    /// The folders that could not be mirrored into the first folder because a file there has
    /// the folder's name, or the name of one of its parent folders. Relative paths, in path order.
    /// </summary>
    public IReadOnlyList<string> FoldersBlockedInFirst { get; init; } = [];

    /// <summary>
    /// The folders that could not be mirrored into the second folder because a file there has
    /// the folder's name, or the name of one of its parent folders. Relative paths, in path order.
    /// </summary>
    public IReadOnlyList<string> FoldersBlockedInSecond { get; init; } = [];

    /// <summary>How many files were copied into the second folder.</summary>
    public int CopiedToSecond => Files.Count(f => f.Action == SyncAction.CopiedToSecond);

    /// <summary>How many files were copied into the first folder.</summary>
    public int CopiedToFirst => Files.Count(f => f.Action == SyncAction.CopiedToFirst);

    /// <summary>How many files were deleted from the second folder.</summary>
    public int DeletedFromSecond => Files.Count(f => f.Action == SyncAction.DeletedFromSecond);

    /// <summary>How many files were deleted from the first folder.</summary>
    public int DeletedFromFirst => Files.Count(f => f.Action == SyncAction.DeletedFromFirst);

    /// <summary>How many files' sync resolved a conflict, whatever the resolving action.</summary>
    public int Conflicts => Files.Count(f => f.Conflict);

    /// <summary>How many files were already in sync.</summary>
    public int UpToDate => Files.Count(f => f.Action == SyncAction.None);

    /// <summary>How many out-of-sync files the one-way mode refused to update.</summary>
    public int Skipped => Files.Count(f => f.Action == SyncAction.Skipped);
}
