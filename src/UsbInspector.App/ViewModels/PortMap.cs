using UsbInspector.Core.Models;

namespace UsbInspector_App.ViewModels;

/// <summary>
/// The wiring diagram: controllers are vertical rails, each logical port is a tap off a rail, and taps that
/// belong to one socket meet at it. Built once per scan and independent of the UI framework.
/// </summary>
public sealed class PortMap
{
    private static readonly PortRole[] MainRoles = [PortRole.External, PortRole.BuiltIn];

    public PortMap(PhysicalTopology topology, HealthReport health, bool showAll)
    {
        ExtraPortsAction = showAll ? "Hide them" : "Show them";
        List<PhysicalPort> visible = topology.Ports.Where(p => showAll || MainRoles.Contains(p.Role)).ToList();

        // A rail with nothing on it would only add noise, so controllers without visible ports are left out.
        HashSet<string> usedTags = visible.SelectMany(p => p.LogicalPorts).Select(l => l.ControllerTag).ToHashSet();
        List<UsbControllerRef> rails = topology.Controllers.Where(c => usedTags.Contains(c.Tag)).ToList();
        Dictionary<string, int> railOf = rails.Select((c, i) => (c.Tag, i)).ToDictionary(x => x.Tag, x => x.i);

        Controllers = rails.Select(c => new ControllerItem(c)).ToList();
        Rows = visible.Select(port => new SocketRow(
            port,
            port.LogicalPorts.Select(l => new PinItem(l.Number?.ToString() ?? "?", l.Protocol, railOf[l.ControllerTag])).ToList(),
            Flatten(port, health),
            rails.Count)).ToList();

        ConnectRails(rails.Count);
        AddHeaders();

        SocketCount = topology.WithRole(PortRole.External).Count(p => !p.IsStandIn);
        LogicalPortCount = topology.Ports.SelectMany(p => p.LogicalPorts).Count(l => l.Protocol != UsbProtocol.Usb4);
        UnconfirmedCount = topology.WithRole(PortRole.Unconfirmed).Count();
        UnusedCount = topology.WithRole(PortRole.Unused).Count();
        Usb4Note = topology.UnplacedUsb4Routers.Count switch
        {
            0 => string.Empty,
            1 => "This PC also has a USB4 router, but nothing shows which socket it serves. Plug in a USB4 or Thunderbolt dock to find out.",
            int n => $"This PC also has {n} USB4 routers, but nothing shows which sockets they serve. Plug in a USB4 or Thunderbolt dock to find out.",
        };
    }

    public IReadOnlyList<ControllerItem> Controllers { get; }
    public IReadOnlyList<SocketRow> Rows { get; }

    public int SocketCount { get; }
    public int LogicalPortCount { get; }
    public int UnconfirmedCount { get; }
    public int UnusedCount { get; }

    public IEnumerable<MapItem> Items => Controllers.Concat<MapItem>(Rows).Concat(Rows.SelectMany(r => r.Devices).Where(d => d.IsDevice));

    public string Headline => (SocketCount, LogicalPortCount) switch
    {
        (_, 0) => "No USB ports found",
        (0, _) => $"Windows sees {Text.Count(LogicalPortCount, "USB port")}",
        _ => $"Windows sees {Text.Count(LogicalPortCount, "USB port")}. This PC has {Text.Count(SocketCount, "socket")}.",
    };

    public string ExtraPortsText
    {
        get
        {
            var parts = new List<string>();
            if (UnconfirmedCount > 0)
            {
                parts.Add($"{UnconfirmedCount} that firmware doesn't describe");
            }

            if (UnusedCount > 0)
            {
                parts.Add($"{UnusedCount} wired to nothing");
            }

            return parts.Count == 0 ? string.Empty : $"Windows also lists ports that aren't sockets: {string.Join(" and ", parts)}.";
        }
    }

    /// <summary>Owns up to USB4 routers that couldn't be drawn because no socket is known to be theirs.</summary>
    public string Usb4Note { get; }
    public bool HasUsb4Note => Usb4Note.Length > 0;

    public string ExtraPortsAction { get; }

    public bool HasExtraPorts => UnconfirmedCount + UnusedCount > 0;

    /// <summary>Marks the selected item and brings out the wires that lead to it.</summary>
    public void ApplySelection(Selection selection)
    {
        foreach (MapItem item in Items)
        {
            item.IsSelected = item.Selection == selection;
        }

        int rail = Controllers.ToList().FindIndex(c => c.IsSelected);
        foreach (SocketRow row in Rows)
        {
            row.IsEmphasized = row.IsSelected || row.Devices.Any(d => d.IsSelected) || row.Pins.Any(p => p.Rail == rail);
        }
    }

    private void ConnectRails(int railCount)
    {
        for (int rail = 0; rail < railCount; rail++)
        {
            int last = Rows.ToList().FindLastIndex(r => r.Pins.Any(p => p.Rail == rail));
            for (int row = 0; row <= last; row++)
            {
                Rows[row].RailStartsAbove[rail] = true;
                Rows[row].RailContinuesBelow[rail] = row < last;
            }
        }
    }

    private void AddHeaders()
    {
        PortRole? previous = null;
        foreach (SocketRow row in Rows)
        {
            if (row.Port.Role != previous)
            {
                row.Header = row.Port.Role switch
                {
                    PortRole.BuiltIn => "Built in to this PC",
                    PortRole.Unconfirmed => "Not described by firmware",
                    PortRole.Unused => "Not wired to anything",
                    _ => null,
                };
                previous = row.Port.Role;
            }
        }
    }

    private static List<DeviceRow> Flatten(PhysicalPort socket, HealthReport health)
    {
        var rows = new List<DeviceRow>();
        foreach (PhysicalDevice device in socket.Devices)
        {
            Add(device, socket, [], null);
        }

        return rows;

        void Add(PhysicalDevice device, PhysicalPort port, IReadOnlyList<bool> guides, string? portName)
        {
            Finding? worst = health.For(device.Nodes).FirstOrDefault();
            rows.Add(new DeviceRow(device, port, guides, portName, worst?.Severity));

            List<(PhysicalPort Port, PhysicalDevice Device)> children =
                device.Ports.SelectMany(p => p.Devices.Select(d => (p, d))).ToList();
            int empty = device.Ports.Count(p => p.Devices.Count == 0 && p.Role != PortRole.Unused);
            for (int i = 0; i < children.Count; i++)
            {
                bool isLast = i == children.Count - 1 && empty == 0;
                Add(children[i].Device, children[i].Port, [.. guides, !isLast], children[i].Port.Name);
            }

            if (empty > 0)
            {
                rows.Add(DeviceRow.Note([.. guides, false], Text.Count(empty, "empty port")));
            }
        }
    }
}
