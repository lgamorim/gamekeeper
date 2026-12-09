# Configuration

An exception to `archetype/application.md`, which says configuration comes from
`appsettings*.json` plus environment variables or user-secrets.

- GameKeeper's configuration is its command line and the profile file
  `config.json`, a documented part of the 1.0 contract: in a `GameKeeper-data`
  folder next to the exe (portable mode), otherwise in
  `%APPDATA%\GameKeeper\`. Its schema and locations are listed in the root
  `CLAUDE.md`.
- Do not add `appsettings*.json`, user-secrets, or a configuration-builder
  layer, and do not flag `JsonProfileStore` for not using one. Read new
  settings from `config.json` profiles or command-line options.
- The rest of that rule still holds: never hard-code environment-specific
  values or secrets. Folders come from the command line or from profiles,
  where `%NAME%` tokens expand environment variables.
