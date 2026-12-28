namespace UsbInspector.Core.Models;

/// <summary>A complete point-in-time snapshot of the system's USB topology.</summary>
public sealed class UsbSnapshot
{
    public DateTimeOffset CapturedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public string MachineName { get; init; } = Environment.MachineName;
    public string OsVersion { get; init; } = Services.WindowsVersion.Describe();
    public bool IsElevated { get; init; }
    public string? ComputerManufacturer { get; set; }
    public string? ComputerModel { get; set; }

    /// <summary>System-wide charging / USB-C Power Delivery state, where the OS exposes it.</summary>
    public Services.PowerDeliveryInfo? PowerDelivery { get; set; }

    /// <summary>Root of the topology: one node per USB host controller.</summary>
    public List<UsbNode> HostControllers { get; } = new();

    /// <summary>USB4 host router devnodes discovered on the system (a separate top-level section).</summary>
    public List<UsbNode> Usb4HostRouters { get; } = new();

    /// <summary>Every USB accessory this PC remembers, including ones that are not connected now.</summary>
    public List<DeviceHistoryEntry> History { get; } = new();

    /// <summary>Windows' USB selective-suspend setting, a common reason for devices dropping out.</summary>
    public UsbPowerSettings? PowerSettings { get; set; }

    /// <summary>Global, non-fatal issues encountered during the scan.</summary>
    public List<string> Warnings { get; } = new();

    /// <summary>Flattens the tree into every node, depth-first.</summary>
    public IEnumerable<UsbNode> EnumerateAll()
    {
        IEnumerable<UsbNode> Walk(UsbNode node)
        {
            yield return node;
            foreach (UsbNode child in node.Children)
            {
                foreach (UsbNode descendant in Walk(child))
                {
                    yield return descendant;
                }
            }
        }

        return HostControllers.Concat(Usb4HostRouters).SelectMany(Walk);
    }

    public int DeviceCount => EnumerateAll().Count(n => n.Kind == UsbNodeKind.Device);
    public int HubCount => EnumerateAll().Count(n => n.Kind is UsbNodeKind.RootHub or UsbNodeKind.ExternalHub);
    public int Usb4RouterCount => Usb4HostRouters.Count;

    /// <summary>
    /// Groups otherwise-independent devnodes that Windows reports as one physical device/enclosure,
    /// keyed by <c>DEVPKEY_Device_ContainerId</c>. Only containers spanning more than one devnode are
    /// returned (a single-function container is not a meaningful "group"). Serialized with the
    /// snapshot so JSON exports include the physical grouping.
    /// </summary>
    public IReadOnlyList<PhysicalDeviceGroup> PhysicalDevices => BuildPhysicalGroups();

    /// <summary>
    /// The PC's sockets, each listing the logical ports wired to it and what is plugged in. Derived on
    /// demand; included in JSON exports so the mapping can be read without this app.
    /// </summary>
    public IReadOnlyList<PhysicalPortSummary> PhysicalPorts => PhysicalPortSummary.Describe(this);

    /// <summary>The container Windows puts everything built into the PC in, however unrelated.</summary>
    private static readonly Guid ThisComputer = new("00000000-0000-0000-ffff-ffffffffffff");

    /// <summary>
    /// True when a container ID identifies one accessory. The all-zero ID means "none", and the
    /// this-computer ID is shared by every built-in device, so neither says two nodes are one device.
    /// </summary>
    public static bool IsRealContainerId(string? containerId)
        => Guid.TryParse(containerId, out Guid id) && id != Guid.Empty && id != ThisComputer;

    /// <summary>Clusters all nodes sharing a real ContainerId into physical-device groups.</summary>
    public IReadOnlyList<PhysicalDeviceGroup> BuildPhysicalGroups()
    {
        var groups = new Dictionary<string, PhysicalDeviceGroup>(StringComparer.OrdinalIgnoreCase);

        foreach (UsbNode node in EnumerateAll())
        {
            string? containerId = node.Pnp?.ContainerId;
            if (!IsRealContainerId(containerId))
            {
                continue;
            }

            if (!groups.TryGetValue(containerId!, out PhysicalDeviceGroup? group))
            {
                group = new PhysicalDeviceGroup { ContainerId = containerId! };
                groups[containerId!] = group;
            }

            group.Members.Add(new PhysicalDeviceMember
            {
                Name = node.Name,
                Kind = node.Kind,
                InstanceId = node.InstanceId,
            });
        }

        var result = groups.Values.Where(g => g.Members.Count > 1).ToList();
        foreach (PhysicalDeviceGroup group in result)
        {
            group.Name = DeriveGroupName(group);
        }

        return result;
    }

    private static string DeriveGroupName(PhysicalDeviceGroup group)
    {
        // Prefer a real device/hub/router name over infrastructure (host controllers) or generic entries.
        PhysicalDeviceMember best =
            group.Members.FirstOrDefault(m => m.Kind is UsbNodeKind.Device or UsbNodeKind.ExternalHub
                                              or UsbNodeKind.Usb4HostRouter)
            ?? group.Members[0];
        return best.Name;
    }
}
