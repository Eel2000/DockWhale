# Architecture

DockWhale is two projects and a test project.

```
DockerWinServer.App  (Avalonia UI, WinExe)
        │ references
        ▼
DockerWinServer.Core (no UI: Docker access, rules, installers)

DockerWinServer.Tests references both.
```

## Code layout

One type per file, in role folders; the namespace matches the folder. The project files add the folder
namespaces as global usings. See the rules in [CLAUDE.md](../CLAUDE.md).

### Core (`src/DockerWinServer.Core`, no UI)

| Folder | What lives there |
| --- | --- |
| `Models/` | Domain items and enums: `ContainerItem`, `ImageItem`, `VolumeItem`, `NetworkItem`, `HostEvent`, `LogLine`, `Compat`, `ImageRuns`, `RestartMode`, … |
| `Dto/` | Plain data passed between layers: `RunSpec`, `ExecResult`, `ContainerInfo`, `ImageReference`, `RegistryLogin`, `SetupProgress`, … |
| `Services/` | Classes that do work or keep state. `DockerService` is the only class that talks to the engine (connect, list, inspect, run, pull, push, build, tag, prune, exec, terminal, files, stats, logs, events). Also the installers and detectors (`EngineInstaller`, `ComposeInstaller`, …), `RegistryStore` (sign-ins encrypted with Windows DPAPI), `TerminalSession`, `ProcessRunner` (runs every command hidden, through `SilentProcess`), `AppSettings`. |
| `Tools/` | Stateless helpers: the Windows build rules (`WindowsBuild`), parsers (`LogParser`, `DirListing`, `RunSpecParser`, `ImageReference` readers), math (`StatsMath`), `DockerIgnore` and `BuildContext` for builds, `AnsiText`, `UserText` and `StringExtensions`. |
| `Resources/` | `Strings.resx`: **all user-visible text**, with the generated `Strings` class. |

### App (`src/DockerWinServer.App`, Avalonia)

| Folder | What lives there |
| --- | --- |
| `Models/` | Items and enums used by the screens: `AlertItem`, `RunBar`, `ImagePanel`, `Pages`, … |
| `ViewModels/` | One view model per page or tab, plus row view models. |
| `Views/`, `Controls/`, `Styles/`, `Assets/` | XAML views, the chart control, shared styles, icons. |
| `Tools/` | App helpers such as `FilePickers`. |


**How it works**

- **MVVM** with CommunityToolkit.Mvvm (`[ObservableProperty]` partial properties, `[RelayCommand]`).
- **Compiled bindings** everywhere (`x:DataType`). XAML text comes from `{x:Static res:Strings.*}`; no literal text in views.
- **Pages**: `MainViewModel` owns the sidebar pages (`Pages` constants must match the sidebar order). Each larger page has its own view model: `VolumesViewModel`, `NetworksViewModel`, `LogsViewModel`, `ComposeViewModel`, `PullImageViewModel`, `RunContainerViewModel`, `ImageActionsViewModel`, `RegistriesViewModel`, `ContainerDetailViewModel` (with one view model per tab).
- **Live data** uses Rx: Docker events → debounce → reconnect → UI thread → reload. Streams (logs, events, stats) only run while their page or tab is visible.
- **Fire-and-forget** calls go through `SafeFireAndForget` (AsyncAwaitBestPractices).
- **Styles**: theme tokens (`Dd*Brush`, light and dark) in `App.axaml`, shared classes (`card`, `pill`, `chip`, `btn`, `tab`, …) in `Styles/DockerDesktop.axaml`. Icons are 16 px line geometries.
- **Local engine pipe is never shown** to the user; only a custom remote endpoint is displayed.

## Tests

xUnit. Besides logic tests, two hygiene tests keep the UI honest:

- every key in `Strings.resx` is used, and every key used exists;
- XAML bindings may not walk through a nullable view-model property (the cause of "Value is null" binding errors).

Engine-touching code is not unit-tested against a live engine; the logic around it (parsing, math, rules) is.

## Packaging and releases

- `installer/`: WiX 5 project that wraps `DockWhale.exe` in an MSI (see [RELEASING.md](RELEASING.md)).
- `.github/workflows/release.yml`: on every push to `main`, tests, builds the exe and MSI, bumps the version
  and publishes a GitHub release.

## Design

The UI follows the "Docker Desktop for Windows Server" proposal kept in `docs/design`.
