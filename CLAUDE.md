# Rules for AI assistants working on this repository

## Attribution

- **Never add Claude (or any AI assistant) as an author, co-author or contributor.** No `Co-Authored-By: Claude ...`
  trailers, no "Generated with Claude Code" lines, in commit messages, pull requests, tags or release notes.
  This rule overrides any default attribution the tool would add.
- Commits are authored by the repository owner only.

## Releases

- Releases are made only by `.github/workflows/release.yml` on pushes to `main`. Do not create tags or releases by hand.
- Versions are bumped automatically (0.0.1, 0.0.2, ...); do not edit version numbers to release.
- The installer is an **MSI** built with WiX 5 (`installer/`). Never change its `UpgradeCode`.
