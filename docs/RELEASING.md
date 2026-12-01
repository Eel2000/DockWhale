# Releasing

## How releases happen

Releases are made by GitHub Actions ([`.github/workflows/release.yml`](../.github/workflows/release.yml)).

- **Trigger**: every push to `main` or `master`. Pushes that only change Markdown files, `docs/` or
  `.gitignore` are skipped. The workflow can also be started by hand (Actions → Release → Run workflow).
- **Version**: worked out from the releases already on GitHub. No release yet → `0.0.1`; after that the last
  number goes up by one (`0.0.2`, `0.0.3`, ...). Nothing in the repository needs editing.
  To jump to a new minor or major version (`0.1.0`, `1.0.0`), run the workflow by hand and type the version;
  later automatic releases continue from it (`0.1.1`, ...).
- **Steps**: run the tests → publish `DockWhale.exe` with that version → build the MSI with the same version →
  sign both when a signing account is connected → compute SHA-256 checksums → tag `v<version>` on the built commit → create the GitHub release with the files
  and generated notes.

If a step fails, no release or tag is created, and the next push tries the same version again.

## What a release contains

| File | Notes |
| --- | --- |
| `DockWhale-<version>-win-x64.msi` | Installer. Per machine, `C:\Program Files\DockWhale`, Start menu and desktop shortcuts, Add/Remove Programs entry with the DockWhale icon, publisher Eliezer Bwana. A newer MSI upgrades an older one in place. |
| `DockWhale-<version>-win-x64.exe` | Portable app: single file, self-contained (no .NET needed), about 26 MB. |
| `SHA256SUMS.txt` | Checksums. |

## Administrator rights

The release exe asks Windows for administrator rights when it starts (`requireAdministrator` in `app.manifest`).
Debug builds use `app.debug.manifest` (`asInvoker`) so a debugger can attach to a normal process. Anything that starts without administrator rights (`dotnet run`, a debug build) elevates itself at start: `Program.Main` starts an elevated copy through the Windows prompt and closes (`ElevationPolicy`), unless a debugger is attached or this already is the elevated copy (the `--elevated` argument), so declining the prompt does not loop. The app is therefore elevated by default however it is started.

## Version and publisher in the files

`src/DockerWinServer.App/DockerWinServer.App.csproj` holds the product name (DockWhale), publisher
(`Company`, `Authors`: Eliezer Bwana), copyright and icon. `Version` there (0.0.1) is only the default for local
builds; the workflow passes the real version with `-p:Version=...`. The same applies to `ProductVersion` in
`installer/DockWhale.Installer.wixproj`.

## Building locally

```powershell
dotnet test
dotnet publish src/DockerWinServer.App -c Release -p:DebugType=none -o publish
dotnet build installer/DockWhale.Installer.wixproj -c Release "-p:AppExe=$PWD\publish\DockWhale.exe"
```

The MSI lands in `installer/bin/Release/`. Installing it needs an elevated prompt (or double-click and accept UAC).

### How the exe is built

The publish settings in the app's project file apply only to `dotnet publish`:

- win-x64, self-contained, single file, compressed (native Skia and HarfBuzz libraries are packed in and
  unpacked on first launch);
- **partial trimming**: only assemblies that declare themselves trimmable, in practice the .NET framework, are
  trimmed. Docker.DotNet, Avalonia and this app keep all their code, so their reflection (JSON, XAML) is safe.
  This takes the exe from 55 MB to about 26 MB.

**Why not Native AOT or full trimming?** Docker.DotNet reads the engine's JSON with reflection, and parts of
System.Reactive and the app use reflection too. AOT or full trimming would remove code those paths need, and the
failures would only appear at runtime against a live engine. Revisit when the JSON paths use source-generated
serializers.

### The installer

`installer/` is a WiX Toolset 5 project built with the .NET SDK (it is not in the solution, so normal builds do
not need WiX). WiX 5 is used rather than 6 because WiX 6 binaries come with maintenance-fee terms; WiX 5 is plain
MS-RL. **Never change the `UpgradeCode`** in `installer/Package.wxs`: it is how a new installer finds the old
version to replace.

## Not done yet

- A connected SignPath account: the pipeline signs automatically once the secrets exist, see [SIGNING.md](SIGNING.md). Until then the exe and MSI trigger SmartScreen.
- Testing against a live Docker engine on a real Windows Server.
