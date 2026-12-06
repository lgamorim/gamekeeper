using System.IO.Abstractions;
using GameKeeper.App;
using GameKeeper.Core;

// Pure composition root: everything with behavior lives in Application and the engine, which
// take their collaborators injected so the whole surface stays unit-testable.
var fileSystem = new FileSystem();

// Parse before composing: --config and --state-dir decide where the stores below read and
// write, and Application is handed the result rather than parsing the arguments again.
CommandLineParseResult parsed = CommandLineParser.Parse(args);

// AppContext.BaseDirectory is the folder holding the executable, including for a single-file
// build (Assembly.Location is empty there), which is what portable mode keys off. Sync state
// is machine-local by design (it records what THIS machine has seen), so its fallback is local
// app data rather than the roaming profile the config file uses. DoNotVerify: by default
// Windows reports an app-data folder that does not exist yet as blank, but the stores create
// what they need on first use, so the path is all that is wanted.
if (!DataLocations.TryResolve(
    fileSystem,
    AppContext.BaseDirectory,
    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
    parsed.ConfigPath,
    parsed.StateDirectory,
    out DataLocations? locations,
    out string? problem))
{
    Console.Error.WriteLine(problem);
    return Application.ErrorExitCode;
}

var stateStore = new JsonSyncStateStore(fileSystem, locations.StateDirectory);

// %NAME% tokens in profile paths resolve against this machine's environment variables, so one
// config file works on every PC the user syncs from.
var expander = new PathTokenExpander(Environment.GetEnvironmentVariable);
var profileStore = new JsonProfileStore(fileSystem, locations.ConfigPath, expander);

var synchronizer = new FolderSynchronizer(fileSystem, stateStore);
var application = new Application(synchronizer, fileSystem, profileStore, Console.Out, Console.Error);
return application.Run(parsed);
