# Releasing

## Version and publisher

Everything the exe's **Properties → Details** tab shows is set in one block of
`src/DockerWinServer.App/DockerWinServer.App.csproj`:

| Property | Value |
| --- | --- |
| `Version` / `InformationalVersion` | `0.0.1` |
| `Product`, `AssemblyTitle` | DockWale |
| `Company`, `Authors` | Eliezer Bwana |
| `Copyright` | Copyright © 2026 Eliezer Bwana |
| `ApplicationIcon` | `Assets/app.ico` (the DockWale logo, 16 to 256 px) |

## Build the exe

```powershell
dotnet test
dotnet publish src/DockerWinServer.App -c Release -p:DebugType=none -o publish
```

The publish settings only apply to `dotnet publish` (normal builds and tests are unaffected):

- **win-x64, self-contained, single file**: the server needs no .NET runtime.
- **Compressed**: native libraries (Skia, HarfBuzz) are packed in and unpacked on first launch.
- **Trimmed (partial)**: only assemblies that declare themselves trimmable, in practice the .NET framework, are trimmed.
  Docker.DotNet, Avalonia and this app keep all their code, so their reflection (JSON, XAML) is safe.

Result: about **26 MB** (55 MB without trimming).

Rename `publish/DockerWinServer.App.exe` to `DockWale-<version>-win-x64.exe` and put it in `docs/`.

### Why not Native AOT or full trimming?

Docker.DotNet serializes the engine's JSON with reflection, and System.Reactive and parts of the app
use reflection too. Native AOT and full trimming would remove code those paths need, and the failures
would only show up at runtime against a live engine. Partial trimming gets most of the size win
(55 → 26 MB) without that risk. Revisit AOT when the JSON paths use source-generated serializers.

## Checklist

1. Tests pass.
2. Bump `Version` and `InformationalVersion`.
3. Publish, start the exe once, confirm the window opens with the DockWale name and logo.
4. Update the version and size in `README.md`.
5. Tag the commit (`v0.0.1`).

## Not done yet

- Code signing (the exe triggers SmartScreen).
- Testing against a live Docker engine on a real Windows Server.
