# DockWhale user guide

## First start

DockWhale looks for a Docker engine on this server.

- **Engine found**: you are asked whether to use it.
- **No engine**: choose **Install Docker Engine for me** (downloads the official static binaries from
  download.docker.com over HTTPS to `C:\Program Files\Docker`, registers the service and enables the
  Windows Containers feature; needs administrator rights, may need a restart), or **I'll set it up myself /
  connect to another server**.

The engine address of the local server is never shown. To manage another server, enter its engine
address in Settings.

## Containers

- Click a **name** to open its page.
- Tick rows and use **Start / Stop / Restart / Delete** at the top. Deleting asks for confirmation.
- Banners warn about restart loops and containers that cannot start (for example an image built for a
  different Windows version).
- **Isolation** is process or Hyper-V. **Image vs host** says whether the image build matches the server.

### On a container's page

| Tab | Use it to |
| --- | --- |
| Logs | Read the live log. Filter by level, search (tick **Regex** for patterns), hide timestamps, pause to read. "Why did this exit?" shows the exit code and the last error. |
| Events | See each run and how it ended, the event table, restart-loop warnings and health status. |
| Inspect | Check image, isolation, credential spec, restart policy, network, mounts and environment. Click **Reveal** to see a secret value. **Copy** copies the raw JSON (secrets stay masked). |
| Exec | Run a command in `cmd` or PowerShell. Each command runs separately, so `cd` does not carry over. |
| Files | Browse folders, **Copy from this PC**, **Copy to this PC**, **New folder**, edit small text files and **Save**. Changes are lost when the container is recreated. |
| Stats | Live CPU, memory and network for 5 minutes or 1 hour. History is kept only while DockWhale is open. |

Exec, Files and Stats need a running container.

## Images

- The banner explains this host's Windows build and the process-isolation rule.
- **Pull image**: type a name such as `mcr.microsoft.com/windows/servercore:ltsc2022` (no tag means `latest`).
  For official Windows tags DockWhale tells you before downloading whether the image will run on this server.
  Private registries that need a sign-in are not supported yet.

## Volumes and Networks

Create and prune volumes, see sizes and which are unused; create networks with the driver that fits
(nat for most, transparent or l2bridge for containers that need their own address on the LAN).

## Logs & Events

One live log across all running containers. Filter by project or container, errors only, last 15 minutes;
pause; export to a text file. The side panel shows the host event timeline and a restart-loop warning with
**See why**.

## Stacks (Docker Compose)

Shows whether Docker Compose is installed and offers to install the latest release when it is not.

## Health

A checklist of what the server needs to run containers, with a plain-words fix for each problem.

## Settings

Theme (system, light, dark), engine details and the connection to another server.

## Files DockWhale keeps

`%LocalAppData%\DockerWinServer\settings.json` (theme, endpoint, first-run choices). Nothing else.

## Troubleshooting

- **SmartScreen warning**: the exe is not code-signed yet. Choose More info → Run anyway.
- **Cannot connect**: make sure the Docker service is running (`Get-Service docker`) and that you are an
  administrator or in the `docker-users` group.
- **A container will not start with "image build does not match"**: use an image for this server's build, or Hyper-V isolation.
