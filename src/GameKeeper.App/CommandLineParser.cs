using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using GameKeeper.Core;

namespace GameKeeper.App;

/// <summary>
/// Parses the command line into a <see cref="CommandLineParseResult"/>. Supports the game and
/// cloud folders as positional arguments, as named options (<c>--game</c>/<c>-g</c> and
/// <c>--cloud</c>/<c>-c</c>, with either <c>--game value</c> or <c>--game=value</c> syntax),
/// or a mix of the two, plus <c>--mode</c>/<c>-m</c> for the sync direction. Alternatively a
/// run names a configured profile (<c>--profile</c>/<c>-p</c>) or every profile (<c>--all</c>),
/// in which case the folders and per-pairing settings come from the config file instead.
/// </summary>
public static class CommandLineParser
{
    private static readonly string[] HelpFlags = ["--help", "-h", "/?"];
    private static readonly string[] GameNames = ["--game", "-g"];
    private static readonly string[] CloudNames = ["--cloud", "-c"];
    private static readonly string[] ModeNames = ["--mode", "-m"];
    private static readonly string[] KeepBackupsNames = ["--keep-backups"];
    private static readonly string[] IncludeNames = ["--include", "-i"];
    private static readonly string[] ExcludeNames = ["--exclude", "-x"];
    private static readonly string[] DryRunFlags = ["--dry-run", "-n"];
    private static readonly string[] ProfileNames = ["--profile", "-p"];

    // Long-form only: -c and -s would collide with --cloud and read ambiguously next to it.
    private static readonly string[] ConfigNames = ["--config"];
    private static readonly string[] StateDirectoryNames = ["--state-dir"];
    private const string VersionFlag = "--version";
    private const string DeleteFlag = "--delete";
    private const string NoBackupFlag = "--no-backup";
    private const string ForceFlag = "--force";
    private const string AllFlag = "--all";

    /// <summary>Parses the supplied command-line arguments.</summary>
    /// <param name="args">The raw command-line arguments.</param>
    /// <returns>The parse outcome.</returns>
    public static CommandLineParseResult Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        // A help flag anywhere on the command line wins, even alongside otherwise invalid input.
        if (args.Any(arg => HelpFlags.Contains(arg, StringComparer.OrdinalIgnoreCase)))
        {
            return CommandLineParseResult.Help();
        }

        // --version short-circuits the same way, but help explains more, so help wins outright.
        if (args.Any(arg => arg.Equals(VersionFlag, StringComparison.OrdinalIgnoreCase)))
        {
            return CommandLineParseResult.Version();
        }

        string? game = null;
        string? cloud = null;
        SyncMode? mode = null;
        bool propagateDeletions = false;
        bool createBackups = true;
        int? keepBackups = null;
        bool force = false;
        bool dryRun = false;
        bool runAllProfiles = false;
        string? profileName = null;
        string? configPath = null;
        string? stateDirectory = null;
        var includePatterns = new List<string>();
        var excludePatterns = new List<string>();
        var positionals = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            string token = args[i];

            if (TryMatchOption(token, GameNames, out string? inlineGame))
            {
                if (!TryResolveValue("--game", inlineGame, args, ref i, out string? value, out string? error))
                {
                    return CommandLineParseResult.Failure(error);
                }

                if (game is not null)
                {
                    return CommandLineParseResult.Failure("The game folder was specified more than once.");
                }

                if (QuoteProblem("game folder", value) is { } quoteProblem)
                {
                    return CommandLineParseResult.Failure(quoteProblem);
                }

                game = value;
            }
            else if (TryMatchOption(token, CloudNames, out string? inlineCloud))
            {
                if (!TryResolveValue("--cloud", inlineCloud, args, ref i, out string? value, out string? error))
                {
                    return CommandLineParseResult.Failure(error);
                }

                if (cloud is not null)
                {
                    return CommandLineParseResult.Failure("The cloud folder was specified more than once.");
                }

                if (QuoteProblem("cloud folder", value) is { } quoteProblem)
                {
                    return CommandLineParseResult.Failure(quoteProblem);
                }

                cloud = value;
            }
            else if (TryMatchOption(token, ModeNames, out string? inlineMode))
            {
                if (!TryResolveValue("--mode", inlineMode, args, ref i, out string? value, out string? error))
                {
                    return CommandLineParseResult.Failure(error);
                }

                if (mode is not null)
                {
                    return CommandLineParseResult.Failure("The sync mode was specified more than once.");
                }

                if (!TryParseMode(value, out SyncMode parsedMode))
                {
                    return CommandLineParseResult.Failure(
                        $"Unknown sync mode: {value}. Expected 'both', 'up', or 'down'.");
                }

                mode = parsedMode;
            }
            else if (token.Equals(DeleteFlag, StringComparison.OrdinalIgnoreCase))
            {
                // A bare flag: repeating it is harmless, so no duplicate check.
                propagateDeletions = true;
            }
            else if (token.Equals(NoBackupFlag, StringComparison.OrdinalIgnoreCase))
            {
                createBackups = false;
            }
            else if (token.Equals(ForceFlag, StringComparison.OrdinalIgnoreCase))
            {
                force = true;
            }
            else if (DryRunFlags.Contains(token, StringComparer.OrdinalIgnoreCase))
            {
                dryRun = true;
            }
            else if (token.Equals(AllFlag, StringComparison.OrdinalIgnoreCase))
            {
                runAllProfiles = true;
            }
            else if (TryMatchOption(token, ProfileNames, out string? inlineProfile))
            {
                if (!TryResolveValue("--profile", inlineProfile, args, ref i, out string? value, out string? error))
                {
                    return CommandLineParseResult.Failure(error);
                }

                if (profileName is not null)
                {
                    return CommandLineParseResult.Failure("A profile was specified more than once.");
                }

                profileName = value;
            }
            else if (TryMatchOption(token, ConfigNames, out string? inlineConfig))
            {
                if (!TryResolveValue("--config", inlineConfig, args, ref i, out string? value, out string? error))
                {
                    return CommandLineParseResult.Failure(error);
                }

                if (configPath is not null)
                {
                    return CommandLineParseResult.Failure("The config path was specified more than once.");
                }

                if (QuoteProblem("config path", value) is { } quoteProblem)
                {
                    return CommandLineParseResult.Failure(quoteProblem);
                }

                configPath = value;
            }
            else if (TryMatchOption(token, StateDirectoryNames, out string? inlineState))
            {
                if (!TryResolveValue("--state-dir", inlineState, args, ref i, out string? value, out string? error))
                {
                    return CommandLineParseResult.Failure(error);
                }

                if (stateDirectory is not null)
                {
                    return CommandLineParseResult.Failure("The state directory was specified more than once.");
                }

                if (QuoteProblem("state directory", value) is { } quoteProblem)
                {
                    return CommandLineParseResult.Failure(quoteProblem);
                }

                stateDirectory = value;
            }
            else if (TryMatchOption(token, IncludeNames, out string? inlineInclude))
            {
                if (!TryResolveValue("--include", inlineInclude, args, ref i, out string? value, out string? error))
                {
                    return CommandLineParseResult.Failure(error);
                }

                // Repeatable: every occurrence widens what is in scope.
                includePatterns.Add(value);
            }
            else if (TryMatchOption(token, ExcludeNames, out string? inlineExclude))
            {
                if (!TryResolveValue("--exclude", inlineExclude, args, ref i, out string? value, out string? error))
                {
                    return CommandLineParseResult.Failure(error);
                }

                // Repeatable: every occurrence adds another pattern.
                excludePatterns.Add(value);
            }
            else if (TryMatchOption(token, KeepBackupsNames, out string? inlineKeep))
            {
                if (!TryResolveValue("--keep-backups", inlineKeep, args, ref i, out string? value, out string? error))
                {
                    return CommandLineParseResult.Failure(error);
                }

                if (keepBackups is not null)
                {
                    return CommandLineParseResult.Failure("The backup count was specified more than once.");
                }

                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedKeep))
                {
                    return CommandLineParseResult.Failure(
                        $"Invalid value for --keep-backups: {value}. Expected a whole number, 0 to keep every backup.");
                }

                keepBackups = parsedKeep;
            }
            else if (token.StartsWith("--", StringComparison.Ordinal))
            {
                return CommandLineParseResult.Failure($"Unknown option: {token}");
            }
            else if (token.StartsWith('-'))
            {
                // Only a relative folder can start with a dash, and it is taken for an option;
                // naming it from the current folder keeps the dash out of first place.
                return CommandLineParseResult.Failure(
                    $@"Unknown option: {token}. If {token} is a folder, give it as .\{token} or as a full path.");
            }
            else if (QuoteProblem("folder argument", token) is { } quoteProblem)
            {
                return CommandLineParseResult.Failure(quoteProblem);
            }
            else
            {
                positionals.Add(token);
            }
        }

        // Running by profile draws the folders and every per-pairing setting from the config
        // file, so none of those may be given here as well - accepting one would silently
        // override what the profile says. Only the preview, the guard override, and the
        // data-location options, which describe the run rather than the pairing, may accompany it.
        if (profileName is not null || runAllProfiles)
        {
            if (profileName is not null && runAllProfiles)
            {
                return CommandLineParseResult.Failure("Specify either a profile name or --all, not both.");
            }

            if (game is not null || cloud is not null || positionals.Count > 0 || mode is not null
                || propagateDeletions || !createBackups || includePatterns.Count > 0 || excludePatterns.Count > 0
                || keepBackups is not null)
            {
                return CommandLineParseResult.Failure("Profile options cannot be combined with folder options.");
            }

            return CommandLineParseResult.Profile(profileName, runAllProfiles, dryRun) with
            {
                Force = force,
                ConfigPath = configPath,
                StateDirectory = stateDirectory,
            };
        }

        // These options ride alongside the folder pairing, so they are attached once here
        // rather than threaded through the factory method.
        return Resolve(game, cloud, mode, propagateDeletions, positionals) with
        {
            CreateBackups = createBackups,
            KeepBackups = keepBackups,
            Force = force,
            DryRun = dryRun,
            IncludePatterns = includePatterns,
            ExcludePatterns = excludePatterns,
            ConfigPath = configPath,
            StateDirectory = stateDirectory,
        };
    }

    private static CommandLineParseResult Resolve(
        string? game,
        string? cloud,
        SyncMode? mode,
        bool propagateDeletions,
        List<string> positionals)
    {
        // Positionals fill whichever folder a named option did not already set, game first.
        foreach (string positional in positionals)
        {
            if (game is null)
            {
                game = positional;
            }
            else if (cloud is null)
            {
                cloud = positional;
            }
            else
            {
                return CommandLineParseResult.Failure("Too many arguments were supplied.");
            }
        }

        if (game is null || cloud is null)
        {
            return CommandLineParseResult.Failure("Both a game folder and a cloud folder are required.");
        }

        // An empty or blank value (say, an unset variable in a script) names no folder at all.
        if (string.IsNullOrWhiteSpace(game))
        {
            return CommandLineParseResult.Failure("The game folder cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(cloud))
        {
            return CommandLineParseResult.Failure("The cloud folder cannot be empty.");
        }

        return CommandLineParseResult.Success(game, cloud, mode ?? SyncMode.Bidirectional, propagateDeletions);
    }

    // A Windows path can't contain a quote, so one inside a path value always means a trailing
    // backslash escaped the closing quote: Windows reads "C:\Saved Games\" as C:\Saved Games"
    // and joins the next argument on, which used to surface as a missing-folder error or a
    // swallowed option.
    private static string? QuoteProblem(string label, string value) =>
        value.Contains('"')
            ? $"The {label} contains a quote (\"): {value}. A backslash just before a closing quote, "
                + "as in \"C:\\Saved Games\\\", makes Windows read \\\" as a literal quote and join the "
                + "next argument onto this one. Drop the trailing backslash, or double it."
            : null;

    private static bool TryParseMode(string value, out SyncMode mode)
    {
        switch (value.ToLowerInvariant())
        {
            case "both":
                mode = SyncMode.Bidirectional;
                return true;
            case "up":
                mode = SyncMode.FirstToSecond;
                return true;
            case "down":
                mode = SyncMode.SecondToFirst;
                return true;
            default:
                mode = SyncMode.Bidirectional;
                return false;
        }
    }

    private static bool TryMatchOption(string token, string[] names, out string? inlineValue)
    {
        inlineValue = null;

        string namePart = token;
        int equals = token.IndexOf('=');
        if (equals >= 0)
        {
            namePart = token[..equals];
            inlineValue = token[(equals + 1)..];
        }

        if (names.Contains(namePart, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        inlineValue = null;
        return false;
    }

    private static bool TryResolveValue(
        string displayName,
        string? inlineValue,
        string[] args,
        ref int index,
        [NotNullWhen(true)] out string? value,
        [NotNullWhen(false)] out string? error)
    {
        error = null;

        // Value attached with '=' (for example, --game=C:\saves).
        if (inlineValue is not null)
        {
            if (inlineValue.Length == 0)
            {
                value = null;
                error = $"Missing value for {displayName}.";
                return false;
            }

            value = inlineValue;
            return true;
        }

        // Value supplied as the following token. A token that looks like another option is
        // treated as a missing value rather than silently consumed.
        if (index + 1 >= args.Length || args[index + 1].StartsWith('-'))
        {
            value = null;
            error = $"Missing value for {displayName}.";
            return false;
        }

        index++;
        value = args[index];
        return true;
    }
}
