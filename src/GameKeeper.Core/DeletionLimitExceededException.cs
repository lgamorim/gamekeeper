namespace GameKeeper.Core;

/// <summary>
/// Thrown when a run would delete more files than <see cref="SyncOptions.DeletionLimit"/>
/// allows. It is raised before the first deletion beyond the limit, and the baseline is not
/// saved, so the run can safely be repeated.
/// </summary>
public sealed class DeletionLimitExceededException : Exception
{
    /// <summary>Initializes the exception for the limit that would have been exceeded.</summary>
    /// <param name="limit">The number of deletions the run was allowed.</param>
    public DeletionLimitExceededException(int limit)
        : base(
            $"the folders changed during the run: it would delete more than the {limit} "
            + "file(s) the preview showed, so it stopped before deleting any more.")
    {
        Limit = limit;
    }

    /// <summary>The number of deletions the run was allowed.</summary>
    public int Limit { get; }
}
