using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Services;

/// <summary>
/// Saved registry sign-ins. Secrets are encrypted with Windows DPAPI for the current user, so the file is useless
/// on another account or machine. Nothing is ever written in plain text.
/// </summary>
public sealed class RegistryStore(string? path = null)
{
    private readonly string _path = path ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DockerWinServer", "registries.dat");

    private static readonly byte[] Entropy = "DockWhale.registries"u8.ToArray();

    public IReadOnlyList<RegistryLogin> Load()
    {
        try
        {
            if (!File.Exists(_path)) return [];
            var plain = Unprotect(File.ReadAllBytes(_path));
            return JsonSerializer.Deserialize<List<RegistryLogin>>(plain) ?? [];
        }
        catch
        {
            return []; // unreadable (another user, corrupted): behave as if signed out
        }
    }

    public void Save(IEnumerable<RegistryLogin> logins)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var json = JsonSerializer.SerializeToUtf8Bytes(logins.ToList());
        File.WriteAllBytes(_path, Protect(json));
    }

    public RegistryLogin? Find(string server) =>
        Load().FirstOrDefault(l => l.Server == RegistryNames.Normalize(server));

    public void Upsert(RegistryLogin login)
    {
        var server = RegistryNames.Normalize(login.Server);
        Save(Load().Where(l => l.Server != server).Append(login with { Server = server }));
    }

    public void Remove(string server)
    {
        var normalized = RegistryNames.Normalize(server);
        Save(Load().Where(l => l.Server != normalized));
    }

    private static byte[] Protect(byte[] data) =>
        OperatingSystem.IsWindows() ? ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser) : data;

    private static byte[] Unprotect(byte[] data) =>
        OperatingSystem.IsWindows() ? ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser) : data;
}
