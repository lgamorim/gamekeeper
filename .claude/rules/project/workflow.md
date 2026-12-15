# Workflow

An exception to `core/workflow-core.md`, which says all work happens on a
`feature/`-prefixed branch.

- Maintenance that does not change GameKeeper's behavior goes on a
  `chore/`-prefixed branch: SDK pins in `global.json`, build tooling,
  dependency updates, and CI workflow changes.
- Everything else, including any change to `src/`, `test/`, or the feature
  surface documented in `README.md`, still goes on a `feature/` branch.
- The rest of that rule still holds for `chore/` branches: cut them from
  `master`, never commit to `master` directly, and squash-merge only after
  the maintainer has reviewed the branch and approved the merge.
