using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Models;

/// <summary>A Docker network on the Windows host (NAT, transparent, L2 bridge, ...).</summary>
public sealed record NetworkItem(
    string Id,
    string Name,
    string Driver,
    string Subnet,
    string Gateway,
    int ContainerCount,
    string Note)
{
    public bool IsNat => Driver.Equals("nat", StringComparison.OrdinalIgnoreCase);
    public bool IsTransparent => Driver.Equals("transparent", StringComparison.OrdinalIgnoreCase);
    public bool IsL2Bridge => Driver.Equals("l2bridge", StringComparison.OrdinalIgnoreCase);

    public string ModeText => Driver.ToLowerInvariant() switch
    {
        "nat" => Strings.Network_Mode_Nat,
        "transparent" => Strings.Network_Mode_Transparent,
        "l2bridge" => Strings.Network_Mode_L2Bridge,
        "overlay" => Strings.Network_Mode_Overlay,
        "l2tunnel" => Strings.Network_Mode_L2Tunnel,
        _ => Driver,
    };

    public string SubnetText => Subnet.Length > 0 ? Subnet : Strings.Common_NotAvailable;
    public string GatewayText => Gateway.Length > 0 ? Gateway : Strings.Common_NotAvailable;
}
