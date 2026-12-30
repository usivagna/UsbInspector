namespace UsbInspector.Core.Models;

public enum UsbProtocol
{
    Unknown,
    Usb2,
    Usb3,
    Usb4,
}

/// <summary>What a physical port is to the person using the PC.</summary>
public enum PortRole
{
    /// <summary>A socket you can plug something into.</summary>
    External,

    /// <summary>Permanently wired to a device inside the PC or hub.</summary>
    BuiltIn,

    /// <summary>
    /// Windows calls it user-accessible, but nothing confirms that a socket exists. This is the default
    /// for controller ports that firmware forgot to describe.
    /// </summary>
    Unconfirmed,

    /// <summary>A controller port that is wired to nothing.</summary>
    Unused,
}

/// <summary>Why the logical ports in a <see cref="PhysicalPort"/> are believed to be one real socket.</summary>
[Flags]
public enum PortEvidence
{
    None = 0,

    /// <summary>The hub driver (from firmware, for ports on the PC) names the ports as companions.</summary>
    CompanionPorts = 1,

    /// <summary>Firmware marks the socket as USB-C.</summary>
    TypeC = 2,

    /// <summary>One hub appeared on both ports at once.</summary>
    SameHub = 4,

    /// <summary>Something is plugged in, so the socket must exist.</summary>
    InUse = 8,

    /// <summary>The user named it.</summary>
    Named = 16,

    /// <summary>The same dock appears on this socket and on a USB4 router.</summary>
    Usb4SameDevice = 32,

    /// <summary>No other USB-C socket could be the USB4 router's.</summary>
    Usb4OnlySocket = 64,

    /// <summary>Windows ties this socket's USB 3 controller to a USB4 host router.</summary>
    Usb4LinkedController = 128,

    /// <summary>The ports were one socket when the user named it, thanks to a hub that may since have been unplugged.</summary>
    Remembered = 256,
}

/// <summary>A USB host controller, or a USB4 host router, with the short letter the UI refers to it by.</summary>
public sealed class UsbControllerRef
{
    public required string Tag { get; init; }
    public required string Name { get; init; }
    public bool IsUsb4Router { get; init; }

    public required UsbNode Node { get; init; }
}

/// <summary>One port as Windows sees it: a number on a controller, hub or USB4 router.</summary>
public sealed class LogicalPort
{
    public required string Id { get; init; }
    public required string ControllerTag { get; init; }

    /// <summary>Port number on its hub. Null for a USB4 port whose number is not known.</summary>
    public uint? Number { get; init; }

    public UsbProtocol Protocol { get; init; }

    /// <summary>Key under which a user-given name is stored for this port, when it has a stable identity.</summary>
    public string? LabelKey { get; init; }

    /// <summary>The port's node in the logical tree: the attached device, or an empty-port node.</summary>
    public required UsbNode Node { get; init; }
}

/// <summary>A real socket (or internal connection), made of every logical port wired to it.</summary>
public sealed class PhysicalPort(string id)
{
    // Windows doesn't allow commas in instance IDs or in the paths made from them.
    private const char IdSeparator = ',';

    /// <summary>
    /// The IDs of its logical ports. Plugging in a hub can reveal that two ports are one socket, and
    /// unplugging it can hide that again, so match sockets between scans with <see cref="SharesId"/>.
    /// </summary>
    public string Id { get; } = id;

    public static string JoinIds(IEnumerable<string> ids) => string.Join(IdSeparator, ids);

    /// <summary>True when two IDs of sockets or devices mean the same one, even if either has gained or lost a part.</summary>
    public static bool SharesId(string a, string b)
        => a.Split(IdSeparator).Intersect(b.Split(IdSeparator), StringComparer.OrdinalIgnoreCase).Any();

    public string Name { get; set; } = string.Empty;
    public PortRole Role { get; set; }
    public bool IsTypeC { get; set; }
    public PortEvidence Evidence { get; set; }

    /// <summary>True for a USB-C socket that might carry USB4, on a PC with USB4 ports that aren't all accounted for.</summary>
    public bool MayCarryUsb4 { get; set; }

    /// <summary>
    /// True for a stand-in: something is plugged into one of the PC's USB-C sockets, but nothing shows which.
    /// It isn't a socket of its own.
    /// </summary>
    public bool IsStandIn { get; init; }

    public PortAssignment? Label { get; set; }

    /// <summary>Where firmware says the socket is. Only known while something is plugged in.</summary>
    public PhysicalLocation? Location { get; set; }

    public List<LogicalPort> LogicalPorts { get; } = new();
    public List<PhysicalDevice> Devices { get; } = new();

    public bool Supports(UsbProtocol protocol) => LogicalPorts.Any(p => p.Protocol == protocol);
}

/// <summary>
/// One thing plugged into a socket. A USB 3 hub or dock is one device here even though Windows lists it
/// as separate USB 2 and USB 3 hubs, plus a USB4 router if it has one.
/// </summary>
public sealed class PhysicalDevice
{
    public required string Name { get; set; }
    public bool IsHub { get; init; }

    /// <summary>Set when Windows detected something but could not identify it.</summary>
    public UsbPortConnectionStatus? Failure { get; init; }

    /// <summary>The device's nodes in the logical tree, fastest first.</summary>
    public required List<UsbNode> Nodes { get; init; }

    public UsbNode Primary => Nodes[0];

    public IEnumerable<string> InstanceIds => Nodes.Select(n => n.InstanceId).OfType<string>();

    /// <summary>The same, and those of the parts Windows lists on their own, such as the disk in a drive.</summary>
    public IEnumerable<string> InstanceIdsWithParts
        => InstanceIds.Concat(Nodes.SelectMany(n => n.Functions).Select(f => f.InstanceId).OfType<string>());

    /// <summary>
    /// The logical ports it is on, which is all there is to know it by when Windows couldn't identify it or hasn't
    /// installed it yet.
    /// </summary>
    public IReadOnlyList<string> PortIds { get; init; } = [];

    /// <summary>Its instance IDs, or else its ports.</summary>
    public IEnumerable<string> Ids => InstanceIds.Any() ? InstanceIds : PortIds;

    /// <summary>
    /// Its <see cref="Ids"/> in one string. A hub that falls back to USB 2 loses one of them but is still the
    /// same hub, so match devices between scans with <see cref="PhysicalPort.SharesId"/>.
    /// </summary>
    public string Id => PhysicalPort.JoinIds(Ids);

    /// <summary>For hubs and docks: their own physical ports.</summary>
    public List<PhysicalPort> Ports { get; } = new();
}

/// <summary>The USB system described the way a person sees it: sockets and the things plugged into them.</summary>
public sealed class PhysicalTopology
{
    public List<UsbControllerRef> Controllers { get; } = new();
    public List<PhysicalPort> Ports { get; } = new();

    /// <summary>USB4 host routers that no evidence ties to a particular socket.</summary>
    public List<UsbControllerRef> UnplacedUsb4Routers { get; } = new();

    public IEnumerable<PhysicalPort> WithRole(PortRole role) => Ports.Where(p => p.Role == role);

    /// <summary>Every port, including those on hubs and docks.</summary>
    public IEnumerable<PhysicalPort> AllPorts() => Ports.SelectMany(PortsWithin);

    /// <summary>Every device with the root socket it hangs off, hubs included.</summary>
    public IEnumerable<(PhysicalDevice Device, PhysicalPort Socket)> AllDevices()
        => Ports.SelectMany(socket => PortsWithin(socket).SelectMany(p => p.Devices).Select(d => (d, socket)));

    /// <summary>What is known about every USB4 router, both the PC's own and connected ones.</summary>
    public IEnumerable<Usb4Info> Usb4Routers() => Controllers.Where(c => c.IsUsb4Router).Select(c => c.Node)
        .Concat(AllDevices().SelectMany(d => d.Device.Nodes).Where(n => n.Kind == UsbNodeKind.Usb4DeviceRouter))
        .Select(n => n.Usb4).OfType<Usb4Info>();

    /// <summary>The ports and hubs between the PC and a device, outermost socket first.</summary>
    public IReadOnlyList<(PhysicalPort Port, PhysicalDevice Device)> PathTo(UsbNode node)
    {
        var path = new List<(PhysicalPort, PhysicalDevice)>();
        return Ports.Any(p => Find(p)) ? path : [];

        bool Find(PhysicalPort port)
        {
            foreach (PhysicalDevice device in port.Devices)
            {
                path.Add((port, device));
                if (device.Nodes.Contains(node) || device.Ports.Any(Find))
                {
                    return true;
                }

                path.RemoveAt(path.Count - 1);
            }

            return false;
        }
    }

    /// <summary>Where a device is, in words: "USB-C port", or "Port 3 of Dock on USB-C port" when it is behind a hub.</summary>
    public string DescribePlace(UsbNode node)
    {
        IReadOnlyList<(PhysicalPort Port, PhysicalDevice Device)> path = PathTo(node);
        if (path.Count == 0)
        {
            return "Unknown port";
        }

        // A dock's own network adapter is on one of its ports too, but not one anybody can unplug.
        PhysicalPort port = path[^1].Port;
        return (port.Role == PortRole.BuiltIn, path.Count) switch
        {
            (true, 1) => "Built in to the PC",
            (true, _) => $"Built in to {path[^2].Device.Name}",
            (false, 1) => port.Name,
            _ => $"{port.Name} of {path[^2].Device.Name} on {path[0].Port.Name}",
        };
    }

    private static IEnumerable<PhysicalPort> PortsWithin(PhysicalPort port)
        => port.Devices.SelectMany(d => d.Ports).SelectMany(PortsWithin).Prepend(port);
}
