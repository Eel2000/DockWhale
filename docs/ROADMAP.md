# DockWhale roadmap

Where the project stands and what comes next, in the order planned. Each phase ends in a release
(the next version number is chosen automatically, see [RELEASING.md](RELEASING.md)).

**Done up to 0.0.3:** Containers, container page (Logs, Events, Inspect, Exec, Files, Stats), Images with Pull,
Volumes, Networks, Logs & Events, Stacks (Compose), Health, Settings, first-run engine install, MSI installer and
portable exe, automatic releases.

---

## Phase 1: the basics Docker Desktop users expect (built, waiting for a real-server test)

All four are in the app. They are covered by unit tests of the logic and by screenshots, but they have **not run against a
live Docker engine yet**.

| Item | What it includes |
| --- | --- |
| **Run a container** | A form from the Containers page and from an image: image, name, ports, volumes and folders, environment, restart policy, isolation (default, process, Hyper-V), network. Checks the input before calling the engine, pulls the image first when it is not on the server (with progress and your saved registry login), and explains errors in plain words. |
| **Registry sign-in** | Sign in to Docker Hub or any registry under Settings. The registry checks the login before it is saved. Passwords and tokens are stored encrypted for the current Windows user and used for pull and push. |
| **Image housekeeping** | Remove an image, tag it, push it, remove unused images, and build an image from a folder with a Dockerfile (`.dockerignore` honoured, build arguments, stop at a stage, no-cache, live build output, cancel). |
| **Interactive terminal** | A session on the Exec tab that stays open, so `cd` and variables carry over. Output is plain text; full-screen programs (vim, top) are not supported. |

Known limits: no Windows credential-helper support (sign-ins are kept in DockWhale only), no build secrets or
SSH forwarding, and no multi-platform builds. The next step for this phase is the real-server test.

## Phase 2: Disk and housekeeping screens

- **Disk**: space used by images, containers, volumes and build cache, how much can be reclaimed, and clean-up buttons with a
  confirmation that says exactly what will be deleted.
- **Containers list**: CPU and memory columns, **Pause restarts** for crash-looping containers (turns the restart policy
  off, one click to restore), saved searches.
- **Health**: check that bind-mounted folders exist and are accessible, and a network health check.

## Phase 3: Longer history and background features

These need something that keeps running when the window is closed, so they start with one decision: a small Windows
service that collects data, or a background process started with the app.

- 24-hour and 7-day stats ranges (history kept on disk).
- 30-day event history and scheduled log exports.
- Sending important events to the Windows Event Log.

## Phase 4: Larger features

- **Several servers in one window**: a server list, per-server credentials, switching without restarting.
- **gMSA wizard**: create and check group managed service account credential specs, a common Windows Server need.

## Before 1.0 (not features)

1. **Test on a real Windows Server.** Nothing that talks to Docker has run against a live engine yet: start/stop, logs, exec,
   files, stats, pull, run, build, push, and the engine and Compose installers. Do this before adding more.
2. **Install test by hand**: run the MSI as an administrator, upgrade from the previous version, uninstall.
3. **Code signing**, so SmartScreen stops warning on every download. The pipeline is ready (SignPath Foundation, see [SIGNING.md](SIGNING.md)); what is left is the application to SignPath and adding two secrets.
4. ~~Choose a license~~ Done: GPL-3.0.
5. **Auto-update** or an update notice inside the app.

## Order of work

1. Release phase 1 and test everything on a real server as soon as one is available.
2. Fix what the real-server test finds.
3. Phase 2.
4. Decide the background-service question, then phase 3.
5. Phase 4, then the 1.0 items.
