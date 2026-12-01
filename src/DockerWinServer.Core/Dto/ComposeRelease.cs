using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Dto;

/// <summary>A published Docker Compose release, resolved for this computer's processor architecture.</summary>
/// <param name="Tag">Release tag, e.g. v2.40.3 (informational: nothing is pinned to it).</param>
/// <param name="AssetName">File name of the Windows plugin for this architecture.</param>
/// <param name="DownloadUrl">Where to download it (always under the repository's releases).</param>
/// <param name="ChecksumUrl">The release's own .sha256 asset, when it publishes one.</param>
/// <param name="Digest">The SHA-256 GitHub records for the asset, when present (fallback to the .sha256 asset).</param>
public sealed record ComposeRelease(string Tag, string AssetName, string DownloadUrl, string? ChecksumUrl, string? Digest);
