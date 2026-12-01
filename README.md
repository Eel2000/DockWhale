<p align="center">
  <img src="src/DockerWinServer.App/Assets/logo.png" width="120" alt="DockWhale logo" />
</p>

<h1 align="center">DockWhale</h1>

<p align="center">
  A friendly desktop client for Docker on <b>Windows Server</b>.<br />
  Manage containers, images, volumes, networks, logs and Compose stacks without the command line.
</p>

<p align="center"><sub>by Eliezer Bwana · <a href="https://github.com/Eel2000/DockWhale/releases/latest">latest release</a></sub></p>

---

## Why

Docker Desktop does not run on Windows Server. Admins who want a point-and-click view of their
containers are left with the CLI. DockWhale is a small, native app that talks to the Docker engine already
on the server (or installs it for you) and gives you the Docker Desktop experience, with the Windows
container details that matter on a server: process vs Hyper-V isolation, image build vs host build,
credential specs and Windows paths.

## Features

| Area | What you can do |
| --- | --- |
| **First run** | Detects an existing Docker engine. If there is none, offers to install the free Docker Engine and turn on the Windows Containers feature, or to connect to another server. |
| **Containers** | Grouped by Compose project. **Run** a new container from a form (image, name, ports, folders and volumes, environment, restart policy, isolation, network). Start, stop, restart, delete. Banners for restart loops and containers that cannot start. Isolation and "image vs host" columns. |
| **Container page** | Click a name to open **Logs**, **Events**, **Inspect**, **Exec**, **Files** and **Stats** tabs (see below). |
| **Images** | See which images run on this host (build matching rules for process and Hyper-V isolation). **Pull** with live progress, **tag**, **push**, **build** from a folder with a Dockerfile, remove, remove unused. Sign in to private registries under Settings. |
| **Volumes** | Sizes, bind mounts vs named volumes, unused volumes, create and prune. |
| **Networks** | List and create networks (nat, transparent, l2bridge, overlay, l2tunnel). |
| **Logs & Events** | One merged live log across every container, search, errors-only, last 15 minutes, pause, export, host event timeline and restart-loop detection. |
| **Stacks** | Detects Docker Compose and installs the latest release when it is missing (the version is looked up at install time, never hard-coded). |
| **Health** | A readiness checklist for the server (Windows features, engine, build compatibility). |
| **Settings** | Registry sign-ins (Docker Hub and others, stored encrypted), light, dark or system theme, engine details, connection to another server. |

### The container page

- **Logs**: level chips, plain or regex search with a match count, timestamps toggle, follow/pause with
  "N new lines", a "Why did this exit?" card that quotes the last error, and an event timeline.
- **Events**: bar chart of runs, event table, restart-loop banner, health-check status.
- **Inspect**: image, isolation, credential spec, restart policy, network, mounts, environment
  (secret-looking values hidden until you click Reveal) and the raw JSON with secrets masked.
- **Exec**: run a command in `cmd` or PowerShell inside the container, one at a time, or start an **interactive session** that stays open so `cd` and variables carry over (no full-screen programs such as vim).
- **Files**: browse folders, copy files in and out, create folders, edit small text files in place.
- **Stats**: live CPU, memory and network charts over 5 minutes or 1 hour (history is kept while the app is open).

## Download

Get the latest version from the **[Releases page](https://github.com/Eel2000/DockWhale/releases/latest)**.
Every release has:

| File | What it is |
| --- | --- |
| `DockWhale-<version>-win-x64.msi` | **Installer** (recommended) |
| `DockWhale-<version>-win-x64.exe` | Portable app, nothing to install |
| `SHA256SUMS.txt` | Checksums to verify the downloads |

### Install with the installer

1. Run `DockWhale-<version>-win-x64.msi` and follow the wizard (administrator rights needed).
2. It installs `C:\Program Files\DockWhale\DockWhale.exe`, adds Start menu and desktop shortcuts, and can
   launch DockWhale when it finishes.
3. To update, run the newer installer: it replaces the old version. To remove, use **Settings → Apps**
   (or Programs and Features).

Silent install for scripts, from an elevated prompt: `msiexec /i DockWhale-<version>-win-x64.msi /qn`

### Or run it portable

Download `DockWhale-<version>-win-x64.exe` and run it. No .NET runtime is needed (the exe is self-contained, about 26 MB).
The very first launch takes a few extra seconds while it unpacks itself.

### First run

Choose whether to use the Docker engine already on the server or have DockWhale install it.

The files are **not code-signed yet** (the release pipeline is ready to sign them, see [docs/SIGNING.md](docs/SIGNING.md)), so Windows SmartScreen may warn on first launch
("More info" → "Run anyway").

### Requirements

- Windows Server 2019, 2022 or 2025 (also works on Windows 10/11 with Docker Engine), x64.
- Administrator rights. DockWhale asks for them once when it starts (the Windows UAC prompt), because it manages the Docker service and can install or remove the engine.
- A Docker engine, either already installed or installed by DockWhale (installing may need a restart).
- Internet access only for installing the engine or Compose, and for pulling images.

## Build from source

Requires the .NET SDK pinned in [`global.json`](global.json) (11.0.100).

```powershell
dotnet build
dotnet test
dotnet run --project src/DockerWinServer.App
```

Build `DockWhale.exe` and the installer locally:

```powershell
dotnet publish src/DockerWinServer.App -c Release -p:DebugType=none -o publish
dotnet build installer/DockWhale.Installer.wixproj -c Release "-p:AppExe=$PWD\publish\DockWhale.exe"
```

## Releases

Releases are automatic. Every push to `main` (or `master`) runs the
[Release workflow](.github/workflows/release.yml): it tests, builds `DockWhale.exe` and the installer,
and publishes a GitHub release with the next version (0.0.1, then 0.0.2, 0.0.3, ...).
Changes that only touch documentation do not make a release.
See [docs/RELEASING.md](docs/RELEASING.md).

## Project layout

```
src/DockerWinServer.Core   Docker access, Windows container rules, installers, parsing. No UI.
src/DockerWinServer.App    Avalonia UI: views, view models, styles, assets.
tests/DockerWinServer.Tests  xUnit tests for the logic and for UI hygiene (strings, bindings).
docs/                      User guide, architecture, release notes.
```

More in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), [docs/USER-GUIDE.md](docs/USER-GUIDE.md) and the plan in [docs/ROADMAP.md](docs/ROADMAP.md).

## Built with

.NET 11 · [Avalonia](https://avaloniaui.net) 12 · [Docker.DotNet.Enhanced](https://github.com/Docker-DotNet/Docker.DotNet.Enhanced) ·
[Rx.NET](https://github.com/dotnet/reactive) ·
[CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) · [AsyncAwaitBestPractices](https://github.com/brminnick/AsyncAwaitBestPractices)

## Status

Early release (0.0.x). The screens are built and unit-tested, but the engine-facing features
(create/delete/prune, log and event streaming, exec, files, stats, pull, engine and Compose installers) have not yet been
exercised end to end against a live Docker engine. Expect rough edges and please report them.

## License

Copyright (c) 2026 Eliezer Bwana. Licensed under the [GNU General Public License v3.0](LICENSE) (GPL-3.0-only): you may use, study, share and modify DockWhale, and anyone who distributes it or a modified version must do so under the same license with the source available. The libraries it uses are MIT-licensed and compatible.

## Code signing policy

We are applying to the [SignPath Foundation](https://signpath.org) for free code signing. Once accepted, releases are signed
with a certificate issued to the SignPath Foundation, and this section will read: *Free code signing provided by
[SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org).*

- **Roles:** the repository owner, Eliezer Bwana, is the only committer, reviewer and approver of signing requests.
- **What is signed:** only files built by the [Release workflow](.github/workflows/release.yml) from this repository on
  GitHub-hosted runners.
- **Privacy:** this program does not send information to other networked systems unless the user asks for it
  (installing the Docker engine or Compose, pulling or pushing an image, signing in to a registry, connecting to another
  server). It has no telemetry.

More in [docs/SIGNING.md](docs/SIGNING.md).


