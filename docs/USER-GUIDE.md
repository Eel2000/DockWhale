# DockWhale user guide

## First start

DockWhale asks Windows for administrator rights when it starts (the UAC prompt), because managing the Docker service and installing or removing the engine need them. Say Yes; the app does nothing else with them. Everything it runs behind the scenes (PowerShell, Docker, Compose) runs hidden, so no command windows pop up.

Then it looks for a Docker engine on this server.

- **Engine found**: you are asked whether to use it.
- **No engine**: choose **Install Docker Engine for me** (downloads the official static binaries from
  download.docker.com over HTTPS to `C:\Program Files\Docker`, registers the service and enables the
  Windows Containers feature; needs administrator rights, may need a restart), or **I'll set it up myself /
  connect to another server**.

The engine address of the local server is never shown. To manage another server, enter its engine
address in Settings.

## Containers

- **Run container** opens a form (an image that is not on the server yet is pulled first): image, name (optional), ports, folders and volumes, environment variables, restart policy, isolation and network. Type one entry per line. Mistakes are listed before anything is sent to Docker, and a failed start is explained in plain words (image missing, name taken, port busy).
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
| Exec | Run a command in `cmd` or PowerShell. Each command runs separately, so `cd` does not carry over. For a shell that remembers, press **Start session**: `cd` and variables carry over until you **End session** or leave the page. Full-screen programs (vim, top) do not work. |
| Files | Browse folders, **Copy from this PC**, **Copy to this PC**, **New folder**, edit small text files and **Save**. Changes are lost when the container is recreated. |
| Stats | Live CPU, memory and network for 5 minutes or 1 hour. History is kept only while DockWhale is open. |

Exec, Files and Stats need a running container.

## Images

- The banner explains this host's Windows build and the process-isolation rule.
- **Pull image**: type a name such as `mcr.microsoft.com/windows/servercore:ltsc2022` (no tag means `latest`).
  For official Windows tags DockWhale tells you before downloading whether the image will run on this server.
  For a private image, sign in to its registry under Settings first.
- **Run**, **Tag**, **Push** and **Remove** appear when you select an image. Run opens the Containers form with the image filled in. Tag adds another name; push sends the image to the registry named in it (you must be signed in to that registry).
- **Build image**: choose a folder that contains a `Dockerfile`, give the image a name and press Build. Files listed in `.dockerignore` are left out. Optional: build arguments (`NAME=value`, one per line), a stage to stop at for multi-stage Dockerfiles, and "Do not use the cache". The build output is shown as it runs, and you can cancel.
- **Remove unused** deletes every image no container uses, after asking.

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

**Registries**: sign in to Docker Hub (leave the address empty) or another registry such as `myregistry.azurecr.io` or `ghcr.io`, with a username and a password or access token. The registry itself checks the sign-in, and it is only saved if it is accepted. Passwords and tokens are encrypted for your Windows account and never shown again. Sign out removes them.

**Docker Engine** (shown only when DockWhale installed the engine, in `C:Program FilesDocker`): **Remove Docker Engine** stops and unregisters the Docker service, deletes the engine files (and Docker Compose if it was installed there) and takes the folder out of PATH. It asks first, needs administrator rights, and never touches Docker Desktop or an engine installed by something else. Your images, containers and volumes stay in `C:ProgramDatadocker` unless you tick "Also delete all images, containers and volumes" (this cannot be undone). The Windows Containers feature and the `docker-users` group are left alone.

Theme (system, light, dark), engine details and the connection to another server.

## Files DockWhale keeps

`%LocalAppData%\DockerWinServer\settings.json` (theme, endpoint, first-run choices). Nothing else.

## Troubleshooting

- **SmartScreen warning**: the exe is not code-signed yet. Choose More info → Run anyway.
- **"Windows did not let DockWhale talk to the Docker engine"** (or "Access to the path is denied"): the engine only lets administrators, and the members of the group set in its `daemon.json`, connect. Use the **Restart as administrator** button in the red bar. The release app already starts as administrator, so this mostly happens with an older copy or a debug build. If it still happens as administrator, check the `"group"` line in `C:ProgramDatadockernfigdaemon.json` and that your account is in that group.
- **Cannot connect**: make sure the Docker service is running (`Get-Service docker`) and that you are an
  administrator or in the `docker-users` group.
- **A container will not start with "image build does not match"**: use an image for this server's build, or Hyper-V isolation.
