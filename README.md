# GameKeeper

GameKeeper is a single-shot Windows CLI that keeps a local game-save folder and
a cloud-synced folder in sync: two-way by default with the newer copy winning,
additive unless deletions are explicitly enabled, and with anything destructive
backed up first.

> **Status:** stable — `1.0.10`. `1.0.0` shipped after a soak with real Steam
> saves across three machines; the patch releases since close data-loss edge
> cases and harden folder, config and profile handling found in a later code
> review. The full surface: a sync engine (change-wins copying with a
> recorded baseline) in two-way and one-way modes, opt-in deletion
> propagation, conflict reporting, automatic backups with pruning, a
> mass-deletion guard, include/exclude filters, a full dry-run preview, named
> profiles in a config file with portable-mode storage, and stamped,
> tag-driven releases. See the [roadmap](ROADMAP.md) for how it got here.

## Why this exists

Steam Cloud coverage is inconsistent: some games don't support it at all, and
others sync only part of what matters — settings but not saves, or profiles
but not progress. That leaves your progress trapped on whichever computer you
played on. GameKeeper fills the gap: point it at the game's save folder and a
folder your cloud client already syncs (OneDrive, Dropbox, Google Drive, a
network share), and your saves follow you between machines.

It has a second purpose: GameKeeper is a deliberate exercise in a structured,
agentic coding workflow — a milestone [roadmap](ROADMAP.md), coding and
workflow rules checked into the repo and enforced by the tooling, test-driven
development, and one squash-merged feature branch per milestone.

## Download

Grab `GameKeeper.exe` from the latest
[GitHub release](https://github.com/lgamorim/gamekeeper/releases). It is a
self-contained win-x64 build: no installer and no .NET runtime required —
put it anywhere and run it. `GameKeeper --version` prints the version and
the commit it was built from.

## Build & test

```
dotnet build
dotnet test
```

## Usage

```
GameKeeper <gameFolder> <cloudFolder> [--mode <both|up|down>] [--delete] [--dry-run]
GameKeeper --game <gameFolder> --cloud <cloudFolder> [--mode <both|up|down>] [--delete] [--dry-run]
GameKeeper --profile <name> [--dry-run]
GameKeeper --all [--dry-run]
```

The folders may be given positionally or by option (`--game value` or
`--game=value` syntax), in any order — or a run can name a saved
[profile](#profiles) instead.

Two quirks of the Windows command line:

- Don't end a quoted folder with a backslash: Windows reads the `\"` in
  `"C:\Saved Games\"` as a literal quote and joins the next argument on.
  Write `"C:\Saved Games"` instead (PowerShell's tab completion adds the
  backslash). GameKeeper spots the stray quote and says so.
- A folder whose name starts with a dash is taken for an option. Give it as
  `.\-Saves` or as a full path.

| Option | Description |
| --- | --- |
| `-g, --game <path>` | The local game folder. |
| `-c, --cloud <path>` | The shared cloud folder. |
| `-m, --mode <both\|up\|down>` | Sync direction: `both` (default, two-way), `up` (game → cloud), `down` (cloud → game). |
| `--delete` | Propagate deletions (off by default; files are only added or updated unless this is set). |
| `--no-backup` | Do not back up overwritten or deleted files. |
| `--keep-backups <n>` | Backups to keep per file (default 10; `0` keeps all). |
| `--force` | Allow a run that would delete most tracked files. |
| `-i, --include <glob>` | Sync only paths matching the glob (repeatable). Applies to files; folders follow `--exclude`. |
| `-x, --exclude <glob>` | Skip paths matching the glob (repeatable), e.g. `--exclude *.log`; a folder's name skips everything in it. |
| `-n, --dry-run` | Preview the actions without changing any files. |
| `-p, --profile <name>` | Sync the named profile from the config file. |
| `--all` | Sync every profile in the config file. |
| `--config <path>` | Use this profile config file instead of the default. |
| `--state-dir <path>` | Keep sync state here instead of the default. |
| `--version` | Show the version and commit, then exit. |
| `-h, --help` | Show this help. |

## How it syncs

- Files are compared by last write time and size against a baseline recorded
  on the previous run; content is never read. Each copy is compared with its
  own recorded timestamp exactly, so even a quick same-size rewrite counts as
  a change. Only when the game copy is compared with the cloud copy do
  timestamps within two seconds count as the same moment, absorbing
  file-system rounding.
- A copy that changed since the last sync wins. When both sides changed, the
  newer copy wins and the overwrite is reported as a conflict, naming the file
  and the side that survived. On an exact timestamp tie with different sizes,
  the game folder's copy wins. A change that leaves a copy older than the one
  it replaces — restoring an old save, say — still wins, so the restore
  reaches the other side, but the newer copy is backed up first and the file
  is reported as a conflict.
- By default nothing is deleted: a file missing on one side is copied back
  from the other. With `--delete`, a file removed on one side (since the last
  recorded sync) is deleted from the other side too — but an edit always
  outlives a delete, and one-way modes only ever delete from the destination,
  never a destination copy edited since the last sync.
- Every deleted file is named in the run's output, not just counted.
- Empty folders present on one side are recreated on the other, so the two
  structures match exactly. A folder deleted with its files is not brought
  back: with `--delete`, the other side's copy goes too once its files have
  been deleted, unless it still holds something outside the sync, such as an
  excluded file.
- A file on one side with the same name as a folder on the other can't be
  synced either way. The run syncs everything else and names the clash on
  every run until you rename one of the two.
- Copies are written without the read-only flag, and a file that is read-only
  is still replaced or deleted when the sync calls for it: whatever the run
  destroys is backed up first, as always. The original keeps its flag until
  then.

## Filters and dry-run

- Globs use `*` (any run of characters, **including** folder separators — so
  `*.log` also catches `saves\x.log`) and `?` (exactly one character), matched
  case-insensitively against the whole relative path, from the top of the
  folder; `/` and `\` are interchangeable, and a trailing one is ignored.
  Patterns are paths inside the folders, so a full path such as
  `C:\Game\*.sav` can never match, and GameKeeper warns if you give one.
- To skip a folder and everything in it, exclude it by name: `--exclude cache`
  (or `cache\`). That names the top-level `cache` folder; `*\cache` catches a
  `cache` folder at any depth. Unlike `cache*`, neither catches a file such as
  `cache.sav`.
- `--include` is an allow-list: when set, only matching files sync, in both
  directions. `--exclude` subtracts from whatever is in scope and always wins.
  Folders answer to excludes only (an include list names files, so naming a
  folder there doesn't take in its contents). If no file in either folder
  matches the include list, the run warns that nothing was synced.
- A file that falls out of scope — newly excluded, or no longer matching the
  include list — is left alone on both sides, never treated as deleted, even
  with `--delete` on. GameKeeper also keeps its record of the file, so a run
  with narrower filters (or a mistyped pattern) loses nothing: when the file
  comes back into scope, it's compared against what was last synced.
- `--dry-run` previews the full run: the same counts a real run would report,
  plus a name-by-name listing of every copy, deletion, conflict, one-way skip,
  and empty folder it would create — while touching nothing: no copies, no
  deletions, no backups, no folder creation, and the sync record is left
  unchanged. A `--delete --dry-run` preview that would be refused for real
  warns instead of blocking, unless `--force` is also given.

## Backups and the safety net

- Before a conflict overwrite or a propagated deletion, the losing copy is
  saved to a `.gamekeeper-backups` folder at its own root, named
  `<name>.<timestamp>.bak`. The timestamp is the file's own last-modified
  time in UTC (`yyyyMMddHHmmss`), not the moment of the backup, so a backup
  written today can still be found and restored years later; if a different
  version of the file already holds that name, the next free second is used.
  This folder and naming are part of the on-disk contract.
- After each backup, only the newest 10 backups per file are kept (tune with
  `--keep-backups`; `0` keeps all), and the backup just written is always one
  of them. Only files matching GameKeeper's own backup naming are ever
  pruned — the folder is otherwise yours. To keep a backup for good, mark it
  read-only: pruning leaves it alone and doesn't count it. A backup that
  can't be removed, say because another program has it open, is left for a
  later run instead of stopping this one.
- The backups folder is never synced.
- A `--delete` run is previewed first (so it scans twice) and refused before
  anything changes when it would delete at least 3 and more than half of the
  files the last sync was tracking — new files don't count — the signature of
  a reinstalled game, a changed drive letter, or a half-downloaded cloud
  folder. The refusal says how to go on: run the same command again with
  `--dry-run` added to check, or with `--force` added to proceed anyway (under
  `--all`, it names the one profile to run instead, since forcing `--all`
  would force every profile). Without `--force`, the real run may
  delete no more than the preview found: if the folders change in between, it
  stops before deleting anything extra, records nothing, and exits with `1`.
- Copies are staged next to the destination and swapped in with the source's
  timestamp already applied, so an interrupted run leaves either the old file
  or the new one — never a truncated hybrid — and rerunning is always safe.
- One-way modes never write the source side; files they refuse to update are
  reported as skipped. When the destination copy also changed since the last
  sync, overwriting it is a conflict like any other: it is backed up first.
- The folder a run copies from must exist: the game folder for a two-way or
  `up` run, the cloud folder for `down`. The other folder is created on first
  use, so `down` can restore saves onto a fresh install before the game has
  made its save folder. A path that names a file instead of a folder is
  refused, and so is a pair whose folders are the same folder or where one
  lies inside the other, since that would sync a folder into itself; each
  exits with `1` before anything is copied.

## Profiles

If you sync the same folders regularly — or several different games — save
each pairing as a named **profile** and run it without retyping paths.
Profiles live in a JSON config file (see
[Where GameKeeper keeps its own files](#where-gamekeeper-keeps-its-own-files)).
It holds a `profiles` array; each profile needs a `name`, a `game` folder, and
a `cloud` folder, and may also set `mode` (`both`, `up`, or `down`), `delete`,
`backup`, `keepBackups`, `include`, and `exclude` — each defaulting to what the
matching command-line option defaults to:

```json
{
  "profiles": [
    {
      "name": "Witcher3",
      "game": "C:\\Games\\Witcher3\\saves",
      "cloud": "C:\\Users\\me\\OneDrive\\GameSaves\\Witcher3",
      "mode": "both",
      "keepBackups": 5,
      "include": [ "*.sav" ],
      "exclude": [ "*.log" ]
    },
    {
      "name": "Skyrim",
      "game": "%USERPROFILE%\\Documents\\My Games\\Skyrim\\Saves",
      "cloud": "%OneDrive%\\GameSaves\\Skyrim"
    }
  ]
}
```

Property names are matched case-insensitively, and comments and trailing
commas are tolerated, so the file is forgiving to hand-edit. A setting
GameKeeper doesn't know — a typo like `keep-backups` for `keepBackups` — is
ignored with a warning naming the profile and the key, so the run still goes
ahead but the setting's default no longer applies without you noticing. An
invalid file is reported with the profile and field at fault, or the line and
position for malformed JSON or a value of the wrong type.

### Paths that work on any machine

The `game` and `cloud` paths may use `%NAME%` tokens, which are replaced with
that machine's environment variables when the profile runs. This is what
lets a single config file be shared between computers:
`C:\Users\me\OneDrive\...` names one PC's version of a folder, while
`%OneDrive%\...` names the same folder on all of them.

| Token | Typically |
| --- | --- |
| `%OneDrive%` | Your OneDrive folder, wherever it lives |
| `%USERPROFILE%` | `C:\Users\<you>` — the parent of `Documents`, where many games save |
| `%APPDATA%` | `C:\Users\<you>\AppData\Roaming` |
| `%LOCALAPPDATA%` | `C:\Users\<you>\AppData\Local` |

Any environment variable works, not just these, and names are
case-insensitive. If a token isn't set on the machine you're running from,
that profile stops and names it rather than carrying on — otherwise the path
would be taken literally and you'd end up syncing into a folder actually
called `%OneDrive%`. Other profiles are unaffected, so a work profile using
`%OneDriveCommercial%` doesn't block the rest on a home PC. Tokens are
expanded in `game` and `cloud` only; `include` and `exclude` are patterns
rather than locations, so a `%` in one is matched literally.

Two `%` signs form a token only when what's between them could be a variable
name: a `\`, `/`, `:`, or space in between means they're ordinary characters,
so `D:\Saves 50%\Run 100%` is taken as written. Once expanded, each path must
be a full one, such as `D:\Saves` or `%OneDrive%\Saves`; a relative path is
refused, since it would depend on where GameKeeper happened to be started.

### Running profiles

```
GameKeeper --profile Witcher3
GameKeeper --all
```

Profile names match case-insensitively. `--all` runs every profile in file
order, printing a `Profile 'Name':` header before each summary; one profile
failing (a locked save, say) doesn't stop the rest, and the exit code is the
worst of the lot. Give each profile its own name: names that differ only in
case can't be told apart, so `--profile` refuses to guess between them, while
other runs warn about them and carry on.

Profile runs take all their settings from the config file, so they can't be
combined with the options that describe one pairing — `--game`, `--cloud`,
`--mode`, `--delete`, `--no-backup`, `--keep-backups`, `--include`, or
`--exclude`. Four options still apply alongside a profile: `--dry-run` to
preview what it (or `--all`) would do, `--force` to get past the mass-deletion
guard, and `--config` / `--state-dir` to say where GameKeeper's own files live.

## Where GameKeeper keeps its own files

GameKeeper stores two things of its own: your **profile config** and the
**sync state** (the record of what it saw last run, which is what lets it tell
a new file from a deleted one). Backups are not included here — those live
inside the synced folders themselves, as described above.

**Portable mode.** Create a folder named `GameKeeper-data` next to
`GameKeeper.exe` and GameKeeper keeps everything there:

```
GameKeeper.exe
GameKeeper-data\
  config.json
  state\
    <PC name>\
```

This keeps a copy of the tool completely self-contained — carry it on a USB
stick to another PC and the same profiles work there — and puts the config
somewhere you can actually find. Sync state is kept per PC inside `state\`,
under each computer's name, because it records what that PC last saw (see
below). A PC's first portable run therefore starts with no baseline. That is
safe, and it includes the first run after upgrading from `1.0.4` or earlier,
whose state files sat directly in `state\` and are no longer read; you can
delete them.

**Default.** Without that folder, GameKeeper falls back to the per-user
Windows locations:

| What | Where |
| --- | --- |
| Profile config | `%APPDATA%\GameKeeper\config.json` |
| Sync state | `%LOCALAPPDATA%\GameKeeper\state\` |

The `GameKeeper` folders are created on first use. If Windows reports no
app-data folder at all, a run that needs one stops with exit `1` and asks for
the portable folder or both `--config` and `--state-dir`.

**Explicit paths.** `--config <path>` and `--state-dir <path>` override either
location independently and work in every mode, including alongside
`--profile` and `--all`. A config file named with `--config` must exist: a
missing one stops the run with exit `1` rather than counting as "no
profiles", so a typo can't make a scheduled `--all` sync nothing forever.

```
GameKeeper --profile Witcher3 --config "D:\GameKeeper\config.json"
```

Sync state is deliberately **machine-local**: it describes what this PC last
saw, so it must not be shared between computers through the cloud folder. Put
it on a shared drive and a fresh machine would read a baseline claiming files
existed and wrongly conclude they had been deleted. A state file that is
damaged is ignored: that pair's next run starts with no baseline, which is
safe, since nothing is deleted and copies that differ are treated as
conflicts, with the older copy backed up first unless backups are off.

## Stability

From `1.0.0` these are a stable contract: they may
gain additions in a minor release, but nothing already here changes meaning
without a new major version.

**Command-line options.** Flag names, their short forms, and the values they
accept.

**Exit codes**, which are what a script should branch on:

| Code | Meaning |
| --- | --- |
| `0` | The sync completed. Also returned by `--version`. |
| `1` | The sync could not be completed — a folder was missing or unusable (a file, or overlapping the other folder), a file was locked, the config file was invalid, could not be read, or was named with `--config` but missing, a profile was not found or its name was shared, a profile's folder used an unset token or was not a full path, or the mass-deletion guard refused the run. |
| `2` | The command line was not usable. Also returned by `--help`. |

**Config file.** The `profiles` array and its fields, the `%NAME%` token
syntax in `game` and `cloud`, and the default locations GameKeeper looks in
(see [Where GameKeeper keeps its own files](#where-gamekeeper-keeps-its-own-files)).

**On-disk layout.** The `.gamekeeper-backups` folder and its
`<name>.<timestamp>.bak` naming, so a backup written today can still be found
and restored years later.

Deliberately **not** part of the contract: the wording of the summary and
messages GameKeeper prints. Those are meant to be read by a person, so they
may be reworded — don't parse them. Use the exit code instead.
