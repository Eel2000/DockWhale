<p align="center">
  <img src="src/DockerWinServer.App/Assets/logo.png" width="120" alt="DockWale logo" />
</p>

<h1 align="center">DockWale</h1>

<p align="center">
  A friendly desktop client for Docker on <b>Windows Server</b>.<br />
  Manage containers, images, volumes, networks, logs and Compose stacks without the command line.
</p>

<p align="center"><sub>Version 0.0.1 · by Eliezer Bwana</sub></p>

---

## Why

Docker Desktop does not run on Windows Server. Admins who want a point-and-click view of their
containers are left with the CLI. DockWale is a small, native app that talks to the Docker engine already
on the server (or installs it for you) and gives you the Docker Desktop experience, with the Windows
container details that matter on a server: process vs Hyper-V isolation, image build vs host build,
credential specs and Windows paths.

## Features

| Area | What you can do |
| --- | --- |
| **First run** | Detects an existing Docker engine. If there is none, offers to install the free Docker Engine and turn on the Windows Containers feature, or to connect to another server. |
| **Containers** | Grouped by Compose project. Start, stop, restart, delete. Banners for restart loops and containers that cannot start. Isolation and "image vs host" columns. |
| **Container page** | Click a name to open **Logs**, **Events**, **Inspect**, **Exec**, **Files** and **Stats** tabs (see below). |
| **Images** | See which images run on this host (build matching rules for process and Hyper-V isolation). **Pull** images with live progress. Remove images. |
| **Volumes** | Sizes, bind mounts vs named volumes, unused volumes, create and prune. |
| **Networks** | List and create networks (nat, transparent, l2bridge, overlay, l2tunnel). |
| **Logs & Events** | One merged live log across every container, search, errors-only, last 15 minutes, pause, export, host event timeline and restart-loop detection. |
| **Stacks** | Detects Docker Compose and installs the latest release when it is missing (the version is looked up at install time, never hard-coded). |
| **Health** | A readiness checklist for the server (Windows features, engine, build compatibility). |
| **Settings** | Light, dark or system theme, engine details, connection to another server. |

### The container page

- **Logs**: level chips, plain or regex search with a match count, timestamps toggle, follow/pause with
  "N new lines", a "Why did this exit?" card that quotes the last error, and an event timeline.
- **Events**: bar chart of runs, event table, restart-loop banner, health-check status.
- **Inspect**: image, isolation, credential spec, restart policy, network, mounts, environment
  (secret-looking values hidden until you click Reveal) and the raw JSON with secrets masked.
- **Exec**: run a command in `cmd` or PowerShell inside the container. Each command runs on its own.
- **Files**: browse folders, copy files in and out, create folders, edit small text files in place.
- **Stats**: live CPU, memory and network charts over 5 minutes or 1 hour (history is kept while the app is open).

## Install

1. Download [`docs/DockWale-0.0.1-win-x64.exe`](docs/DockWale-0.0.1-win-x64.exe) (about 26 MB).
2. Run it. There is nothing to install and no .NET runtime is needed (the exe is self-contained).
   The very first launch takes a few extra seconds while it unpacks itself.
3. On first run, choose whether to use the Docker engine already on the server or have DockWale install it.

The exe is **not code-signed yet**, so Windows SmartScreen may warn on first launch
("More info" → "Run anyway").

### Requirements

- Windows Server 2019, 2022 or 2025 (also works on Windows 10/11 with Docker Engine), x64.
- A Docker engine, either already installed or installed by DockWale (needs administrator rights and may need a restart).
- Internet access only for installing the engine or Compose, and for pulling images.

## Build from source

Requires the .NET SDK pinned in [`global.json`](global.json) (11.0.100).

```powershell
dotnet build
dotnet test
dotnet run --project src/DockerWinServer.App
```

Publish the release exe (single file, self-contained, trimmed and compressed; the settings live in the project file):

```powershell
dotnet publish src/DockerWinServer.App -c Release -p:DebugType=none -o publish
```

See [docs/RELEASING.md](docs/RELEASING.md) for the exact release recipe.

## Project layout

```
src/DockerWinServer.Core   Docker access, Windows container rules, installers, parsing. No UI.
src/DockerWinServer.App    Avalonia UI: views, view models, styles, assets.
tests/DockerWinServer.Tests  xUnit tests for the logic and for UI hygiene (strings, bindings).
docs/                      User guide, architecture, release notes.
```

More in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) and [docs/USER-GUIDE.md](docs/USER-GUIDE.md).

## Built with

.NET 11 · [Avalonia](https://avaloniaui.net) 12 · [Docker.DotNet.Enhanced](https://github.com/Docker-DotNet/Docker.DotNet.Enhanced) ·
[Rx.NET](https://github.com/dotnet/reactive) · [ProcessX](https://github.com/Cysharp/ProcessX) ·
[CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) · [AsyncAwaitBestPractices](https://github.com/brminnick/AsyncAwaitBestPractices)

## Status

Early release (0.0.1). The screens are built and unit-tested, but the engine-facing features
(create/delete/prune, log and event streaming, exec, files, stats, pull, engine and Compose installers) have not yet been
exercised end to end against a live Docker engine. Expect rough edges and please report them.

## License

No license has been chosen yet. All rights reserved by Eliezer Bwana until one is added.
