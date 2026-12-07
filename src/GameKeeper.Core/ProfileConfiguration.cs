namespace GameKeeper.Core;

/// <summary>
/// What a profile store read: the profiles, plus warnings about anything in the configuration
/// that was understood but ignored, such as a misspelt setting.
/// </summary>
/// <remarks>
/// Warnings rather than errors, so a configuration that worked before keeps working; they are
/// reported so that a typo no longer goes unnoticed while its setting silently falls back to
/// the default.
/// </remarks>
/// <param name="Profiles">The configured profiles, in file order.</param>
/// <param name="Warnings">Human-readable warnings, one sentence each; empty when there are none.</param>
public sealed record ProfileConfiguration(IReadOnlyList<SyncProfile> Profiles, IReadOnlyList<string> Warnings);
