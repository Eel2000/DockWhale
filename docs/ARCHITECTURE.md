# Architecture

DockWhale is two projects and a test project.

```
DockerWinServer.App  (Avalonia UI, WinExe)
        │ references
        ▼
DockerWinServer.Core (no UI: Docker access, rules, installers)

DockerWinServer.Tests references both.
```

## Core

| File | Purpose |
| --- | --- |
| `DockerService.cs` | The only class that talks to the engine (Docker.DotNet). Connect, list, inspect, start/stop, pull, exec, archive (files), stats, logs and event streams. |
| `Models.cs`, `WindowsContainers.cs` | Plain records and the Windows container rules: image build vs host build (same = process isolation, older = Hyper-V, newer = unsupported). |
| `ContainerInspector.cs`, `ContainerRuns.cs`, `ContainerFiles.cs`, `ContainerStats.cs`, `ContainerExec.cs` | Pure logic behind the container page tabs: flattening inspect data, pairing start/die events into runs, parsing `dir`, tar helpers, CPU/memory math, shell commands. |
| `LogsAndEvents.cs` | Log line parsing and severity, filters, host events, restart-loop detection. |
| `ImagePull.cs` | Image name parsing, tag-to-build hints, pull progress folding, plain-words pull errors. |
| `VolumesAndNetworks.cs` | Volume and network models and rules. |
| `EngineDetector.cs`, `EngineInstaller.cs`, `HostReadiness.cs` | First-run detection, engine install, readiness checks. |
| `ComposeDetector.cs`, `ComposeInstaller.cs`, `ComposeService.cs` | Docker Compose detection, install (latest release looked up at install time), and running `docker compose`. |
| `ProcessRunner.cs` | Process execution through ProcessX with captured output. |
| `AppSettings.cs` | Per-user settings in `%LocalAppData%\DockerWinServer\settings.json`. |
| `Resources/Strings.resx` | **All user-visible text.** `UserText.cs` holds helpers such as `Sanitize` and `Fmt`. |

## App

- **MVVM** with CommunityToolkit.Mvvm (`[ObservableProperty]` partial properties, `[RelayCommand]`).
- **Compiled bindings** everywhere (`x:DataType`). XAML text comes from `{x:Static res:Strings.*}`; no literal text in views.
- **Pages**: `MainViewModel` owns the sidebar pages (`Pages` constants must match the sidebar order). Each larger page has its own view model: `VolumesViewModel`, `NetworksViewModel`, `LogsViewModel`, `ComposeViewModel`, `PullImageViewModel`, `ContainerDetailViewModel` (with one view model per tab).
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
