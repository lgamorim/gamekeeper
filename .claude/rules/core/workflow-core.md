# Workflow — Core

Applies to every project regardless of team size or archetype. Compose with
exactly one of `overlays/workflow-solo.md` or `overlays/workflow-team.md`.

- Make minimal, focused changes; do not refactor unrelated code in the same
  change.
- One logical change per commit, with an imperative-mood message explaining
  *why*.
- In anything the forge renders — commit messages, PR titles/descriptions, and
  review comments — write `#N` (or an issue/PR URL) only for an item that
  actually exists and is being deliberately referenced; verify with
  `gh issue view N` / `gh pr view N` when in doubt. Every other number- or
  token-like reference — step numbers, analyzer IDs, external ticket keys,
  version numbers — is wrapped in backticks as inline code, so autolinking
  never fabricates a link and closing keywords (`Fixes #N`) never fire against
  the wrong item.
- When unsure between two designs, present both with trade-offs and ask before
  implementing.
- Never commit or push directly to the default branch (`master`/`main`). All
  work happens on a `feature/`-prefixed branch.
- Merge by squash so each feature arrives as a single logical commit on the
  default branch, consistent with the "one logical change per commit" rule
  above; the squash commit message keeps the imperative, *why*-focused form.
- When a new convention or correction is established for the project,
  record it as a rule in the project's own `.claude/rules/project/`. A
  rule that governs only some of the repo's files goes in a Markdown
  file whose YAML frontmatter holds a `paths:` list of globs matching
  them; a rule for the whole repo goes in one with no frontmatter. Add
  it to the file there that already covers its subject and holds a
  `paths:` list of the same globs — or, for a whole-repo rule, no
  frontmatter — and write a new file only when no file there does
  both. A module of this rule set may name another place for something
  it has the project state, as some do with a section of the root
  `CLAUDE.md`; that place then holds it.
- Never edit a module of this rule set in a repository that consumes
  it, whether the repository holds a copy of the module or reaches it
  through a submodule. A change to what a module says is made in the
  rule set's source repository, and the project receives it the next
  time it takes the set from there.
