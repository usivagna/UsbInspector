using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

public enum DeviceChangeKind
{
    Connected,
    Disconnected,
    Moved,
    SpeedChanged,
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
    public static IReadOnlyList<DeviceChange> Compare(PhysicalTopology before, PhysicalTopology after)
    {
        var changes = new List<DeviceChange>();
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

            var details = new List<string> { topology.DescribePlace(device.Primary) };
            if (kind == DeviceChangeKind.Connected && UsbSpeeds.Rate(FastestLink(device)) is { Length: > 0 } rate)
            {
                details.Add(rate);
            }

            int behind = device.Ports.SelectMany(p => p.Devices).Sum(CountAll);
            if (behind > 0)
            {
                details.Add(behind == 1 ? "with 1 device" : $"with {behind} devices");
            }

            changes.Add(new DeviceChange(kind, device, string.Join(", ", details), socket));
            return true;
        }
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
                foreach (string id in device.Ids)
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
        foreach (string id in device.Ids)
        {
            if (index.TryGetValue(id, out (PhysicalPort, PhysicalDevice) match))
            {
                return match;
            }
        }

        return null;
    }

    private static UsbSpeed FastestLink(PhysicalDevice device) => device.Nodes.Max(n => n.Speed);

    private static int CountAll(PhysicalDevice device) => 1 + device.Ports.SelectMany(p => p.Devices).Sum(CountAll);
}
