# GameKeeper

GameKeeper is a single-shot Windows CLI that two-way syncs a local game-save
folder with a cloud-synced folder. Single deployable, developed solo. Milestone
plan and scope: see `ROADMAP.md`.

## Build & test
- `dotnet build`
- `dotnet test`

## Shared conventions
@.claude/rules/profiles/application-solo.md

## Project-specific notes
- Layout: `GameKeeper.slnx` at the root; the sync engine (App-agnostic) in
  `src/GameKeeper.Core/`, the CLI and composition root in
  `src/GameKeeper.App/`; tests in `test/GameKeeper.Core.UnitTests/` and
  `test/GameKeeper.App.UnitTests/`.
- Cross-milestone contracts: exit codes `0` success / `1` sync failed /
  `2` unusable command line; reserved on-disk names `.gamekeeper-backups`
  (backup folder), `.gamekeeper-tmp` (staging suffix), and the data
  locations: a `GameKeeper-data` folder next to the exe opts into portable
  mode (`config.json` + `state\<PC name>\` inside it), otherwise the profile config is
  `%APPDATA%\GameKeeper\config.json` and sync state
  `%LOCALAPPDATA%\GameKeeper\state`; the `config.json` schema (`profiles`
  array with `name`/`game`/`cloud` + optional `mode`/`delete`/`backup`/
  `keepBackups`/`include`/`exclude`, `%NAME%` tokens in `game`/`cloud`).
- At the end of every milestone: update `README.md` so it always documents the
  feature surface that actually exists, and bump `<Version>` in
  `Directory.Build.props`.

## Release ritual

Releases are cut by pushing a `v<major>.<minor>.<patch>` tag, which triggers
the CI release job. The release-prep change bumps `<Version>` in
[Directory.Build.props](Directory.Build.props); after the squash-merge, the
tag is created on the squash commit as an **annotated** tag whose body is an
incremental changelog — only the milestones landed since the previous tag,
never a cumulative recap. The release job uses that body as the GitHub
Release notes (`--notes-from-tag`) and **fails on a lightweight tag**, so the
version property, the tag name, and the tag body must always agree. The job
marks a SemVer pre-release (`-` after the version core) as a GitHub
pre-release, and `workflow_dispatch` rehearses the artifact without cutting
a release.
