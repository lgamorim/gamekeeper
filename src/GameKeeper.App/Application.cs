using System.Diagnostics.CodeAnalysis;
using System.IO.Abstractions;
using GameKeeper.Core;

namespace GameKeeper.App;

/// <summary>
/// The console host: parses command-line arguments, validates the folders (or looks up the
/// requested profiles), runs the sync, and reports the outcome. Kept free of static
/// <c>Console</c> calls so it can be unit tested.
/// </summary>
public sealed class Application
{
    /// <summary>Exit code returned on a successful run.</summary>
    public const int SuccessExitCode = 0;

    /// <summary>Exit code returned when synchronization could not be attempted or completed.</summary>
    public const int ErrorExitCode = 1;

    /// <summary>Exit code returned for invalid usage (bad arguments or <c>--help</c>).</summary>
    public const int UsageExitCode = 2;

    private readonly IFolderSynchronizer _synchronizer;
    private readonly IFileSystem _fileSystem;
    private readonly IProfileStore _profileStore;
    private readonly PathTokenExpander _expander;
    private readonly TextWriter _output;
    private readonly TextWriter _error;

    /// <summary>Initializes a new instance.</summary>
    /// <param name="synchronizer">The engine that syncs the two folders.</param>
    /// <param name="fileSystem">The file system used to validate the supplied folders.</param>
    /// <param name="profileStore">The store of saved sync profiles.</param>
    /// <param name="expander">Expands <c>%NAME%</c> tokens in a profile's folders on this PC.</param>
    /// <param name="output">Where normal output is written.</param>
    /// <param name="error">Where error and usage messages are written.</param>
    public Application(
        IFolderSynchronizer synchronizer,
        IFileSystem fileSystem,
        IProfileStore profileStore,
        PathTokenExpander expander,
        TextWriter output,
        TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(synchronizer);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(profileStore);
        ArgumentNullException.ThrowIfNull(expander);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        _synchronizer = synchronizer;
        _fileSystem = fileSystem;
        _profileStore = profileStore;
        _expander = expander;
        _output = output;
        _error = error;
    }

    /// <summary>Runs the application for the given command-line arguments.</summary>
    /// <param name="args">The raw command-line arguments.</param>
    /// <returns>The process exit code.</returns>
    public int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        return Run(CommandLineParser.Parse(args));
    }

    /// <summary>Runs the application for an already-parsed command line.</summary>
    /// <param name="parsed">The parse outcome.</param>
    /// <returns>The process exit code.</returns>
    /// <remarks>
    /// The composition root parses first so it can honour <c>--config</c> and <c>--state-dir</c>
    /// when building the stores, then hands the result here rather than parsing a second time.
    /// </remarks>
    public int Run(CommandLineParseResult parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);

        if (parsed.HelpRequested)
        {
            WriteUsage(_output);
            return UsageExitCode;
        }

        if (parsed.VersionRequested)
        {
            _output.WriteLine($"GameKeeper {AppVersion.Current}");
            return SuccessExitCode;
        }

        if (parsed.HasError)
        {
            _error.WriteLine(parsed.ErrorMessage);
            WriteUsage(_error);
            return UsageExitCode;
        }

        if (parsed.UsesProfiles)
        {
            return RunProfiles(parsed);
        }

        var options = new SyncOptions
        {
            Mode = parsed.Mode,
            PropagateDeletions = parsed.PropagateDeletions,
            CreateBackups = parsed.CreateBackups,
            KeepBackups = parsed.KeepBackups ?? SyncOptions.Default.KeepBackups,
            IncludePatterns = parsed.IncludePatterns,
            ExcludePatterns = parsed.ExcludePatterns,
            DryRun = parsed.DryRun,
        };

        // A successful, non-profile parse always resolves both folders (guaranteed by
        // CommandLineParseResult.Success), so neither is null at this point.
        return RunSync(parsed.GameFolder!, parsed.CloudFolder!, options, parsed.Force, profileUnderAll: null);
    }

    private int RunProfiles(CommandLineParseResult parsed)
    {
        ProfileConfiguration configuration;
        try
        {
            configuration = _profileStore.LoadAll();
        }
        catch (InvalidDataException ex)
        {
            _error.WriteLine(ex.Message);
            return ErrorExitCode;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A locked file, denied access, or a cloud placeholder that cannot be fetched: the
            // system's own message names the file and the reason.
            _error.WriteLine($"Could not read the GameKeeper configuration file: {ex.Message}");
            return ErrorExitCode;
        }

        foreach (string warning in configuration.Warnings)
        {
            _error.WriteLine($"Warning: {warning}");
        }

        IReadOnlyList<SyncProfile> profiles = configuration.Profiles;
        if (!ReportSharedNames(profiles, parsed.RunAllProfiles ? null : parsed.ProfileName))
        {
            return ErrorExitCode;
        }

        if (parsed.RunAllProfiles)
        {
            if (profiles.Count == 0)
            {
                _output.WriteLine($"No profiles are configured in {_profileStore.Location}");
                return SuccessExitCode;
            }

            // Every profile is attempted even after one fails - a locked save in one game is
            // no reason to leave the others unsynced - and the worst outcome becomes the exit code.
            int exitCode = SuccessExitCode;
            foreach (SyncProfile profile in profiles)
            {
                exitCode = Math.Max(exitCode, RunProfile(profile, parsed));
            }

            return exitCode;
        }

        SyncProfile? match = profiles.FirstOrDefault(
            p => string.Equals(p.Name, parsed.ProfileName, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            _error.WriteLine($"Profile not found: {parsed.ProfileName} (looked in {_profileStore.Location})");
            return ErrorExitCode;
        }

        return RunProfile(match, parsed);
    }

    // Names match case-insensitively, so two profiles whose names differ only in case cannot
    // be told apart by --profile. Running one of them would be a guess, so that is refused;
    // otherwise they are reported and still run, as a file that worked before keeps working.
    // Returns false when the requested name is one of them.
    private bool ReportSharedNames(IReadOnlyList<SyncProfile> profiles, string? requestedName)
    {
        foreach (IGrouping<string, SyncProfile> shared in profiles
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1))
        {
            string problem = $"{shared.Count()} profiles are named '{shared.Key}' in {_profileStore.Location}";
            if (string.Equals(shared.Key, requestedName, StringComparison.OrdinalIgnoreCase))
            {
                _error.WriteLine(
                    $"{problem}, so --profile cannot tell which one to run; rename them so each name is unique.");
                return false;
            }

            _error.WriteLine(
                $"Warning: {problem}; --profile cannot choose between them, so rename them so each name is unique.");
        }

        return true;
    }

    private int RunProfile(SyncProfile profile, CommandLineParseResult parsed)
    {
        // Printed before anything can go wrong, so whatever follows is attributable to it.
        _output.WriteLine($"Profile '{profile.Name}':");
        if (!TryResolveFolder(profile, profile.Game, "game", out string? gameFolder)
            || !TryResolveFolder(profile, profile.Cloud, "cloud", out string? cloudFolder))
        {
            return ErrorExitCode;
        }

        var options = new SyncOptions
        {
            Mode = profile.Mode,
            PropagateDeletions = profile.PropagateDeletions,
            CreateBackups = profile.CreateBackups,
            KeepBackups = profile.KeepBackups,
            IncludePatterns = profile.Include,
            ExcludePatterns = profile.Exclude,
            DryRun = parsed.DryRun,
        };
        return RunSync(
            gameFolder, cloudFolder, options, parsed.Force, parsed.RunAllProfiles ? profile.Name : null);
    }

    // Expanded here, when the profile runs, because a token may be set on one PC and not
    // another: one profile's unset token must not stop the others. One that cannot be resolved
    // is refused rather than passed through, as the path would otherwise be taken literally -
    // for the cloud folder, a real folder called '%NOPE%' would be created and synced into.
    // A folder that is still not a full path once expanded is refused too: it would resolve
    // against wherever GameKeeper was started (C:\Windows\System32 for a scheduled task), and
    // a missing cloud folder would be created there.
    private bool TryResolveFolder(
        SyncProfile profile, string path, string field, [NotNullWhen(true)] out string? folder)
    {
        folder = null;
        if (!_expander.TryExpand(path, out string expanded, out string? unresolved))
        {
            _error.WriteLine(
                $"Profile '{profile.Name}' uses %{unresolved}% in its '{field}', which is not set on this "
                + $"machine: {_profileStore.Location}");
            return false;
        }

        if (!_fileSystem.Path.IsPathFullyQualified(expanded))
        {
            _error.WriteLine(
                $"Profile '{profile.Name}' has '{expanded}' as its '{field}', which is not a full path, so it "
                + @"would depend on where GameKeeper is started. Use a full path such as D:\Saves, or one that "
                + $@"starts with a token such as %OneDrive%\Saves: {_profileStore.Location}");
            return false;
        }

        folder = expanded;
        return true;
    }

    // profileUnderAll names the profile when it runs as part of --all, where advice to re-run
    // "the same command" would act on every profile rather than the one being reported.
    private int RunSync(
        string gameFolder, string cloudFolder, SyncOptions options, bool force, string? profileUnderAll)
    {
        // The folder the run copies from must exist: a missing one is far more likely a typo or
        // an unplugged drive than an empty save. The folder it copies into may be missing - the
        // cloud folder on a brand-new setup, or the game folder when restoring with 'down' on a
        // fresh install - and is created as the first step of the sync.
        bool restoresFromCloud = options.Mode == SyncMode.SecondToFirst;
        var (sourceName, sourceFolder, targetName, targetFolder) = restoresFromCloud
            ? ("Cloud", cloudFolder, "Game", gameFolder)
            : ("Game", gameFolder, "Cloud", cloudFolder);

        if (!_fileSystem.Directory.Exists(sourceFolder))
        {
            _error.WriteLine($"{sourceName} folder not found: {sourceFolder}");
            return ErrorExitCode;
        }

        // Checked even on a dry run: the preview would otherwise report a sync that cannot
        // happen, because the folder can never be created where a file already stands.
        if (_fileSystem.File.Exists(targetFolder))
        {
            _error.WriteLine($"{targetName} folder is a file, not a folder: {targetFolder}");
            return ErrorExitCode;
        }

        WarnAboutFullPathPatterns(options);

        // A missing target folder is created by the engine: only after it has refused a pair
        // that overlaps, and inside the error handling below, so a folder that cannot be
        // created (an unplugged drive, say) fails this run cleanly rather than crashing it.
        try
        {
            // Propagating deletions is the only way this tool can destroy a save it was not
            // asked to touch, so preview the run first and refuse if it looks like a folder
            // went missing rather than the user tidying up. The preview changes nothing, so
            // a refusal leaves no partial state behind. The real run is then held to the
            // deletions the preview showed: should the folders change in between, it stops
            // rather than deleting more than was checked.
            if (options.PropagateDeletions && !options.DryRun && !force)
            {
                SyncResult preview = _synchronizer.Synchronize(
                    gameFolder, cloudFolder, options with { DryRun = true });
                if (IsMassDeletion(preview))
                {
                    WriteMassDeletionRefusal(preview, profileUnderAll);
                    return ErrorExitCode;
                }

                options = options with { DeletionLimit = DeletionsIn(preview) };
            }

            SyncResult result = _synchronizer.Synchronize(gameFolder, cloudFolder, options);
            WriteSummary(gameFolder, cloudFolder, options.Mode, result, options.DryRun);

            // An include list that matches nothing is almost always a mistyped pattern, and a
            // run that quietly syncs nothing looks just like one with nothing to do.
            if (options.IncludePatterns.Any(p => !string.IsNullOrWhiteSpace(p)) && result.Files.Count == 0)
            {
                _error.WriteLine(
                    "Warning: no file in either folder matches the include patterns, so nothing was synced.");
            }

            // A preview is harmless in itself, but it is exactly when the user wants to know
            // that the real run would be turned away - unless --force means it would not be.
            if (options.DryRun && options.PropagateDeletions && !force && IsMassDeletion(result))
            {
                WriteMassDeletionWarning(result, profileUnderAll);
            }

            return SuccessExitCode;
        }
        catch (OverlappingFoldersException ex)
        {
            // Not a transient failure to retry: the pairing itself is wrong, so say how.
            _error.WriteLine(DescribeOverlap(ex));
            return ErrorExitCode;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DeletionLimitExceededException)
        {
            _error.WriteLine($"Sync failed: {ex.Message}");
            _error.WriteLine("No sync state was recorded, so it is safe to run again once the "
                + "cause is resolved (for example, after closing the game).");
            return ErrorExitCode;
        }
    }

    // The engine knows the folders only as first and second; here they are the game and cloud.
    private static string DescribeOverlap(OverlappingFoldersException ex) => ex.Overlap switch
    {
        FolderOverlap.SameFolder =>
            $"The game and cloud folders are the same folder: {ex.FirstFolder}. Nothing was synced.",
        FolderOverlap.SecondInsideFirst =>
            $"The cloud folder '{ex.SecondFolder}' is inside the game folder '{ex.FirstFolder}', so it "
            + "would be copied into itself. Choose folders that do not contain each other.",
        _ =>
            $"The game folder '{ex.FirstFolder}' is inside the cloud folder '{ex.SecondFolder}', so it "
            + "would be copied into itself. Choose folders that do not contain each other.",
    };

    /// <summary>
    /// Deletions must exceed this share of the tracked files before the guard engages, so an
    /// ordinary tidy-up is never blocked.
    /// </summary>
    private const double MassDeleteShare = 0.5;

    /// <summary>
    /// Below this many deletions the guard stays quiet: on a folder holding two or three
    /// saves, removing most of them is a plausible thing to have meant.
    /// </summary>
    private const int MassDeleteFloor = 3;

    private static int DeletionsIn(SyncResult result) =>
        result.DeletedFromFirst + result.DeletedFromSecond;

    // Losing most of what GameKeeper is tracking is the signature of a folder that is not
    // where it used to be, rather than of a deliberate clear-out.
    private static bool IsMassDeletion(SyncResult result)
    {
        int deletions = DeletionsIn(result);
        return deletions >= MassDeleteFloor && deletions > result.TrackedFiles * MassDeleteShare;
    }

    // Patterns are matched against paths inside the two folders, so one written as a full path
    // can never match. Warned about rather than refused: the run still does what it always
    // did, and a command line or config that worked before keeps working.
    private void WarnAboutFullPathPatterns(SyncOptions options)
    {
        var patterns = options.IncludePatterns.Select(p => ("include", p))
            .Concat(options.ExcludePatterns.Select(p => ("exclude", p)));
        foreach ((string kind, string pattern) in patterns)
        {
            if (!string.IsNullOrWhiteSpace(pattern) && _fileSystem.Path.IsPathRooted(pattern.Trim()))
            {
                _error.WriteLine(
                    $"Warning: the {kind} pattern '{pattern}' is a full path, but patterns are matched against "
                    + @"paths inside the two folders, such as 'saves\*.sav', so it can never match.");
            }
        }
    }

    private void WriteMassDeletionRefusal(SyncResult preview, string? profileUnderAll)
    {
        _error.WriteLine(
            $"Refused: this run would delete {DeletionsIn(preview)} of the "
            + $"{preview.TrackedFiles} files GameKeeper is tracking.");
        _error.WriteLine();
        _error.WriteLine("That usually means a folder is not where GameKeeper expects it - the game was");
        _error.WriteLine("reinstalled, a drive letter changed, or your cloud folder has not finished");
        _error.WriteLine("downloading. Nothing has been changed.");
        _error.WriteLine();

        // Saying what to add, rather than printing a rebuilt command, keeps every option the
        // user gave - a rebuilt command would silently drop any it failed to echo, and paths
        // would need quoting that differs between cmd and PowerShell.
        if (profileUnderAll is null)
        {
            _error.WriteLine("To check what it would do, run the same command again with --dry-run added.");
            _error.WriteLine("To go ahead anyway, run it again with --force added.");
        }
        else
        {
            string single = $"replace --all with --profile \"{profileUnderAll}\"";
            _error.WriteLine($"To check what it would do, {single} and add --dry-run.");
            _error.WriteLine($"To go ahead for this profile only, {single} and add --force.");
        }
    }

    private void WriteMassDeletionWarning(SyncResult preview, string? profileUnderAll)
    {
        _output.WriteLine();
        _output.WriteLine(
            $"Warning: a real run would be refused, because {DeletionsIn(preview)} of the "
            + $"{preview.TrackedFiles} tracked files would be deleted.");
        _output.WriteLine(profileUnderAll is null
            ? "If that is genuinely what you want, run the same command again without --dry-run and with --force added."
            : $"If that is genuinely what you want, replace --all with --profile \"{profileUnderAll}\", drop --dry-run, and add --force.");
    }

    private void WriteSummary(
        string gameFolder,
        string cloudFolder,
        SyncMode mode,
        SyncResult result,
        bool dryRun)
    {
        if (dryRun)
        {
            _output.WriteLine("Dry run: no files were copied, deleted, or backed up, and the sync record");
            _output.WriteLine("was left unchanged. The counts below show what a real run would do.");
        }

        string verb = dryRun ? "Would synchronize" : "Synchronized";
        _output.WriteLine($"{verb} '{gameFolder}' {DirectionArrow(mode)} '{cloudFolder}'.");
        _output.WriteLine($"  Copied to cloud: {result.CopiedToSecond}");
        _output.WriteLine($"  Copied to game:  {result.CopiedToFirst}");
        _output.WriteLine($"  Deleted from cloud: {result.DeletedFromSecond}");
        _output.WriteLine($"  Deleted from game:  {result.DeletedFromFirst}");
        _output.WriteLine($"  Conflicts: {result.Conflicts}");
        _output.WriteLine($"  Already in sync: {result.UpToDate}");

        // Only one-way runs can hold files back, so the line would be noise elsewhere.
        if (mode != SyncMode.Bidirectional)
        {
            _output.WriteLine($"  Skipped (one-way): {result.Skipped}");
        }

        WriteDetails(result, mode, dryRun);
    }

    /// <summary>
    /// Names the files behind the counts. Deletions and conflicts are always named: they are
    /// the outcomes a user may have to act on, and a count alone cannot be checked against
    /// anything. Routine copies are named only on a dry run, where seeing what a real run
    /// would do is the entire point; naming them on every run would bury the two outcomes
    /// that matter under a wall of ordinary ones.
    /// </summary>
    private void WriteDetails(SyncResult result, SyncMode mode, bool dryRun)
    {
        // A conflict is also a copy, so it is carved out of the copy sections and reported
        // once, below, where the winning side can be named too.
        if (dryRun)
        {
            WriteSection("Copied to cloud:", result, f => f.Action == SyncAction.CopiedToSecond && !f.Conflict);
            WriteSection("Copied to game:", result, f => f.Action == SyncAction.CopiedToFirst && !f.Conflict);
            WriteList("Folders created in cloud:", result.FoldersCreatedInSecond);
            WriteList("Folders created in game:", result.FoldersCreatedInFirst);
        }

        WriteSection("Deleted from cloud:", result, f => f.Action == SyncAction.DeletedFromSecond);
        WriteSection("Deleted from game:", result, f => f.Action == SyncAction.DeletedFromFirst);
        WriteConflicts(result, mode);
        WriteNameClashes(result);

        if (dryRun && mode != SyncMode.Bidirectional)
        {
            WriteSection("Skipped (one-way):", result, f => f.Action == SyncAction.Skipped && !f.Conflict);
        }
    }

    // The engine reports files in path order, so the listing needs no sorting of its own.
    private void WriteSection(string heading, SyncResult result, Func<SyncedFile, bool> matches) =>
        WriteList(heading, [.. result.Files.Where(matches).Select(f => f.RelativePath)]);

    private void WriteList(string heading, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        _output.WriteLine();
        _output.WriteLine(heading);
        foreach (string path in paths)
        {
            _output.WriteLine($"  {path}");
        }
    }

    // A file and a folder sharing a name, on either side, block both from syncing; the engine
    // reports the file and the folder separately, and here each path is named once.
    private void WriteNameClashes(SyncResult result)
    {
        string[] paths =
        [
            .. result.Files.Where(f => f.Action == SyncAction.Blocked).Select(f => f.RelativePath)
                .Concat(result.FoldersBlockedInFirst)
                .Concat(result.FoldersBlockedInSecond)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase),
        ];
        WriteList("Name clashes (a file on one side has the name of a folder on the other; rename one so both can sync):", paths);
    }

    private void WriteConflicts(SyncResult result, SyncMode mode)
    {
        SyncedFile[] conflicts = [.. result.Files.Where(f => f.Conflict)];
        if (conflicts.Length == 0)
        {
            return;
        }

        _output.WriteLine();
        _output.WriteLine("Conflicts:");
        foreach (SyncedFile conflict in conflicts)
        {
            if (conflict.Action == SyncAction.Skipped)
            {
                // A one-way deletion withheld because the destination was edited: nothing was
                // copied, so the kept copy is the destination's, and the user who deleted the
                // file needs to hear that the deletion did not happen.
                (string kept, string deletedFrom) = mode == SyncMode.FirstToSecond
                    ? ("cloud", "game")
                    : ("game", "cloud");
                _output.WriteLine(
                    $"  {conflict.RelativePath} (kept the edited {kept} copy; its deletion from the {deletedFrom} was not applied)");
                continue;
            }

            // The copy that lost is on the side the file was copied *to*; naming the survivor
            // says which copy remains.
            string winner = conflict.Action == SyncAction.CopiedToSecond ? "game" : "cloud";
            _output.WriteLine($"  {conflict.RelativePath} (kept the {winner} copy)");
        }
    }

    private static string DirectionArrow(SyncMode mode) => mode switch
    {
        SyncMode.FirstToSecond => "->",
        SyncMode.SecondToFirst => "<-",
        _ => "<->",
    };

    private static void WriteUsage(TextWriter writer)
    {
        writer.WriteLine("GameKeeper - two-way sync for game save folders.");
        writer.WriteLine();
        writer.WriteLine("Usage:");
        writer.WriteLine("  GameKeeper <gameFolder> <cloudFolder> [--mode <both|up|down>]");
        writer.WriteLine("  GameKeeper --game <gameFolder> --cloud <cloudFolder> [--mode <both|up|down>]");
        writer.WriteLine("  GameKeeper --profile <name> [--dry-run]");
        writer.WriteLine("  GameKeeper --all [--dry-run]");
        writer.WriteLine();
        writer.WriteLine("Options:");
        writer.WriteLine("  -g, --game <path>         The local game folder.");
        writer.WriteLine("  -c, --cloud <path>        The shared cloud folder.");
        writer.WriteLine("  -m, --mode <both|up|down> Sync direction: both (default, two-way),");
        writer.WriteLine("                            up (game -> cloud), down (cloud -> game).");
        writer.WriteLine("      --delete              Propagate deletions (off by default; files are");
        writer.WriteLine("                            only added or updated unless this is set).");
        writer.WriteLine("      --no-backup           Do not back up overwritten or deleted files.");
        writer.WriteLine("      --keep-backups <n>    Backups to keep per file (default 10; 0 keeps all).");
        writer.WriteLine("      --force               Allow a run that would delete most tracked files.");
        writer.WriteLine("  -i, --include <glob>      Sync only paths matching the glob (repeatable).");
        writer.WriteLine("                            Applies to files; folders follow --exclude.");
        writer.WriteLine("  -x, --exclude <glob>      Skip paths matching the glob (repeatable), e.g.");
        writer.WriteLine("                            --exclude *.log. '*' and '?' are wildcards;");
        writer.WriteLine("                            a folder's name skips everything in it.");
        writer.WriteLine("  -n, --dry-run             Preview the actions without changing any files.");
        writer.WriteLine("  -p, --profile <name>      Sync the named profile from the config file.");
        writer.WriteLine("      --all                 Sync every profile in the config file.");
        writer.WriteLine("      --config <path>       Use this profile config file (which must exist)");
        writer.WriteLine("                            instead of the default.");
        writer.WriteLine("      --state-dir <path>    Keep sync state here instead of the default.");
        writer.WriteLine("      --version             Show the version and commit, then exit.");
        writer.WriteLine("  -h, --help                Show this help.");
        writer.WriteLine();
        writer.WriteLine("Profiles are read from a JSON config file with a 'profiles' array; each has a");
        writer.WriteLine("name, game, and cloud, and may set mode, delete, backup, keepBackups, include,");
        writer.WriteLine("and exclude. Those settings come from the file, so a profile run cannot also");
        writer.WriteLine("take the folder options above; only --dry-run, --force, --config and");
        writer.WriteLine("--state-dir may accompany it. %NAME% tokens in game and cloud are replaced");
        writer.WriteLine("with this PC's environment variables, and the result must be a full path.");
        writer.WriteLine();
        writer.WriteLine($"Config and sync state live in a '{DataLocations.PortableDirectoryName}' folder next to GameKeeper.exe");
        writer.WriteLine("if you create one (portable mode, with sync state kept per PC); otherwise");
        writer.WriteLine("under %APPDATA%\\GameKeeper and %LOCALAPPDATA%\\GameKeeper. --config and");
        writer.WriteLine("--state-dir override either location.");
        writer.WriteLine();
        writer.WriteLine("The folders may be given positionally or by option, in any order.");
        writer.WriteLine("The folder a run copies from must exist (the cloud folder for down, otherwise");
        writer.WriteLine("the game folder); the other is created if missing. The two folders must not");
        writer.WriteLine("be the same folder or contain each other.");
        writer.WriteLine("A copy changed since the last sync wins; when both changed, the newer one");
        writer.WriteLine("does. By default nothing is deleted, an edited file always survives a");
        writer.WriteLine("deletion, and anything overwritten in a conflict or deleted is first copied");
        writer.WriteLine("into a '.gamekeeper-backups' folder.");
    }
}
