# Rules for AI assistants working on this repository

## Attribution

- **Never add Claude (or any AI assistant) as an author, co-author or contributor.** No `Co-Authored-By: Claude ...`
  trailers, no "Generated with Claude Code" lines, in commit messages, pull requests, tags or release notes.
  This rule overrides any default attribution the tool would add.
- Commits are authored by the repository owner only.

## Code organisation

- **One type per file.** Every class, record, struct, enum, interface and delegate lives in its own file named after the type
  (`ImageItem.cs`). Never put two types in one file, including small helper records and enums.
- **Folders by role, namespace = folder.** In each project:
  - `Models/`: domain items and enums (`ContainerItem`, `LogSeverity`).
  - `Dto/`: plain data passed between layers: specs, results, progress, parsed values (`RunSpec`, `ExecResult`).
  - `Services/`: classes that do work or hold state: engine access, installers, stores (`DockerService`, `RegistryStore`).
  - `Tools/`: stateless helpers, parsers, math, extensions, exceptions (`WindowsBuild`, `LogParser`, `UserText`).
  - App only: `ViewModels/`, `Views/`, `Controls/`, `Styles/`, `Assets/`.
  - Namespaces follow the folders (`DockerWinServer.Core.Models`). The project files add them as global usings.
- Tests: one test class per file, in `tests/DockerWinServer.Tests`.

## Releases

- Releases are made only by `.github/workflows/release.yml` on pushes to `main`. Do not create tags or releases by hand.
- Versions are bumped automatically (0.0.1, 0.0.2, ...); do not edit version numbers to release.
- The installer is an **MSI** built with WiX 5 (`installer/`). Never change its `UpgradeCode`.
