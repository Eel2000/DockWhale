using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DockerWinServer.Core.Dto;

/// <summary>A saved registry sign-in. The secret is a password or an access token.</summary>
public sealed record RegistryLogin(string Server, string Username, string Secret);
