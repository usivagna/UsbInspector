using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

public enum DeviceChangeKind
{
    Connected,
    Disconnected,
    Moved,
    SpeedChanged,

    /// <summary>Dropped off and came back between two scans, so the scans alone look the same.</summary>
    Reconnected,
}

/// <summary>One human-sized change between two scans, e.g. "SanDisk Ultra, connected, USB-C port at 5 Gbps".</summary>
/// <param name="Socket">The PC's own socket the device is behind, or was behind before it was unplugged.</param>
public sealed record DeviceChange(DeviceChangeKind Kind, PhysicalDevice Device, string Detail, PhysicalPort Socket);

/// <summary>
/// Compares two scans in terms of sockets and devices. Unplugging a dock is one change, not one per device
/// behind it.
/// </summary>
public static class SnapshotDiff
{
    /// <param name="events">What Windows reported between the two scans.</param>
    public static IReadOnlyList<DeviceChange> Compare(PhysicalTopology before, PhysicalTopology after, IEnumerable<UsbDeviceEvent>? events = null)
    {
        var changes = new List<DeviceChange>();
        HashSet<string> returned = FindReturned(events ?? []);
        Dictionary<string, (PhysicalPort Port, PhysicalDevice Device)> old = Index(before);
        Dictionary<string, (PhysicalPort Port, PhysicalDevice Device)> current = Index(after);

        foreach (PhysicalPort socket in before.Ports)
        {
            Walk(socket, (_, device) => Report(device, socket, current, before, DeviceChangeKind.Disconnected));
        }

        foreach (PhysicalPort socket in after.Ports)
        {
            Walk(socket, (port, device) =>
            {
                if (Report(device, socket, old, after, DeviceChangeKind.Connected))
                {
                    return true;
                }

                (PhysicalPort oldPort, PhysicalDevice oldDevice) = Match(device, old)!.Value;
                UsbSpeed was = FastestLink(oldDevice);
                UsbSpeed now = FastestLink(device);
                if (!PhysicalPort.SharesId(oldPort.Id, port.Id) && !oldPort.IsStandIn && !port.IsStandIn)
                {
                    Add(DeviceChangeKind.Moved, $"{before.DescribePlace(oldDevice.Primary)} → {after.DescribePlace(device.Primary)}");
                }
                else if (was != now && was != UsbSpeed.Unknown && now != UsbSpeed.Unknown)
                {
                    Add(DeviceChangeKind.SpeedChanged, $"{UsbSpeeds.Rate(was)} → {UsbSpeeds.Rate(now)}");
                }
                else if (returned.Overlaps(device.InstanceIds)
                    && !after.PathTo(device.Primary).SkipLast(1).Any(hub => returned.Overlaps(hub.Device.InstanceIds)))
                {
                    Add(DeviceChangeKind.Reconnected, Describe(device, after, withSpeed: true));
                }

                return false;

                void Add(DeviceChangeKind kind, string detail) => changes.Add(new DeviceChange(kind, device, detail, socket));
            });
        }

        return changes;

        bool Report(PhysicalDevice device, PhysicalPort socket, Dictionary<string, (PhysicalPort, PhysicalDevice)> other,
            PhysicalTopology topology, DeviceChangeKind kind)
        {
            if (Match(device, other) is not null)
            {
                return false;
            }

            changes.Add(new DeviceChange(kind, device, Describe(device, topology, withSpeed: kind == DeviceChangeKind.Connected), socket));
            return true;
        }
    }

    private static string Describe(PhysicalDevice device, PhysicalTopology topology, bool withSpeed)
    {
        var details = new List<string> { topology.DescribePlace(device.Primary) };
        double? usb4Link = device.Nodes.Select(n => n.Usb4?.CurrentBandwidthDownGbps).FirstOrDefault(gbps => gbps is not null);
        string rate = usb4Link is double gbps ? UsbSpeeds.Gbps(gbps) : UsbSpeeds.Rate(FastestLink(device));
        if (withSpeed && rate.Length > 0)
        {
            details.Add(rate);
        }

        int behind = device.Ports.SelectMany(p => p.Devices).Sum(CountAll);
        if (behind > 0)
        {
            details.Add(behind == 1 ? "with 1 device" : $"with {behind} devices");
        }

        return string.Join(", ", details);
    }

    /// <summary>The instance IDs of devices that went away and then came back.</summary>
    private static HashSet<string> FindReturned(IEnumerable<UsbDeviceEvent> events)
    {
        var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var returned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (UsbDeviceEvent e in events.Where(e => e.IsWholeDevice))
        {
            if (!e.Arrived)
            {
                gone.Add(e.InstanceId!);
            }
            else if (gone.Contains(e.InstanceId!))
            {
                returned.Add(e.InstanceId!);
            }
        }

        return returned;
    }

    /// <summary>Visits devices outermost first; returning true stops the walk from going behind that device.</summary>
    private static void Walk(PhysicalPort port, Func<PhysicalPort, PhysicalDevice, bool> visit)
    {
        foreach (PhysicalDevice device in port.Devices)
        {
            if (!visit(port, device))
            {
                device.Ports.ForEach(p => Walk(p, visit));
            }
        }
    }

    private static Dictionary<string, (PhysicalPort, PhysicalDevice)> Index(PhysicalTopology topology)
    {
        var index = new Dictionary<string, (PhysicalPort, PhysicalDevice)>(StringComparer.OrdinalIgnoreCase);
        foreach (PhysicalPort port in topology.AllPorts())
        {
            foreach (PhysicalDevice device in port.Devices)
            {
                foreach (string id in device.InstanceIds.Concat(device.PortIds))
                {
                    index[id] = (port, device);
                }
            }
        }

        return index;
    }

    private static (PhysicalPort Port, PhysicalDevice Device)? Match(
        PhysicalDevice device, Dictionary<string, (PhysicalPort, PhysicalDevice)> index)
    {
        foreach (string id in device.InstanceIds.Concat(device.PortIds))
        {
            if (index.TryGetValue(id, out (PhysicalPort, PhysicalDevice Device) match) && IsSame(device, match.Device))
            {
                return match;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether two devices that have an ID in common are the same one. If all they share is the port, that takes
    /// more: a new device has no instance ID until Windows has installed it, but must be of the same model.
    /// </summary>
    private static bool IsSame(PhysicalDevice a, PhysicalDevice b)
    {
        if (a.InstanceIds.Any() && b.InstanceIds.Any())
        {
            return a.InstanceIds.Intersect(b.InstanceIds, StringComparer.OrdinalIgnoreCase).Any();
        }

        return (a.Failure, b.Failure) switch
        {
            (null, null) => a.Nodes.Select(Model).Intersect(b.Nodes.Select(Model)).Any(),
            (not null, not null) => true,
            _ => false,
        };

        static (ushort?, ushort?) Model(UsbNode node) => (node.DeviceDescriptor?.IdVendor, node.DeviceDescriptor?.IdProduct);
    }

    private static UsbSpeed FastestLink(PhysicalDevice device) => device.Nodes.Max(n => n.Speed);

    private static int CountAll(PhysicalDevice device) => 1 + device.Ports.SelectMany(p => p.Devices).Sum(CountAll);
}
