using System.Text.Json;

namespace DockerWinServer.Core.Models;

public sealed record StackItem(string Name, string Status, string ConfigFiles)
{
    public bool IsRunning => Status.StartsWith("running", StringComparison.OrdinalIgnoreCase);
}
