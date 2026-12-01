using System.Globalization;
using System.Text.RegularExpressions;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Tools;

public static class HostEvents
{
    /// <summary>
    /// Maps one Docker event to a timeline entry, or null for events that would only add noise (exec, attach, health probes...).
    /// </summary>
    public static HostEvent? From(string? type, string? action, string name, string? exitCode, DateTime time)
    {
        HostEvent E(string verb, string subject, HostEventKind kind, string container = "", int code = 0)
            => new(time, verb, subject, kind, container, code, action ?? "");

        int.TryParse(exitCode, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code);

        return (type, action) switch
        {
            ("container", "die") when code != 0 => E(Strings.Event_Die, Strings.Event_Subject_Exit.Fmt(name, code), HostEventKind.Bad, name, code),
            ("container", "die") => E(Strings.Event_Die, name, HostEventKind.Neutral, name),
            ("container", "oom") => E(Strings.Event_Oom, name, HostEventKind.Bad, name),
            ("container", "start") => E(Strings.Event_Start, name, HostEventKind.Good, name),
            ("container", "restart") => E(Strings.Event_Restart, name, HostEventKind.Good, name),
            ("container", "stop") => E(Strings.Event_Stop, name, HostEventKind.Neutral, name),
            ("container", "create") => E(Strings.Event_Create, name, HostEventKind.Info, name),
            ("container", "destroy") => E(Strings.Event_Destroy, name, HostEventKind.Neutral, name),
            ("image", "pull") => E(Strings.Event_Pull, name, HostEventKind.Info),
            ("image", "delete") => E(Strings.Event_Delete, name, HostEventKind.Neutral),
            ("network", "create") => E(Strings.Event_Create, Strings.Event_Subject_Network.Fmt(name), HostEventKind.Info),
            ("network", "destroy") => E(Strings.Event_Destroy, Strings.Event_Subject_Network.Fmt(name), HostEventKind.Neutral),
            ("volume", "create") => E(Strings.Event_Create, Strings.Event_Subject_Volume.Fmt(name), HostEventKind.Info),
            ("volume", "destroy") => E(Strings.Event_Destroy, Strings.Event_Subject_Volume.Fmt(name), HostEventKind.Neutral),
            _ => null,
        };
    }
}
