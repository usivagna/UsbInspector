namespace UsbInspector.Core.Models;

/// <summary>
/// USB4 information for a router (or a device that identifies itself as USB4). Router presence comes from
/// PnP and needs no special rights; everything under "fabric detail" comes from the USB4 connection
/// manager's ETW rundown, which Windows only gives to administrators.
/// </summary>
public sealed class Usb4Info
{
    /// <summary>True if the node is a USB4 host router or a USB4-capable device.</summary>
    public bool IsUsb4Capable { get; set; }

    /// <summary>True if this info describes a USB4 host router devnode.</summary>
    public bool IsHostRouter { get; set; }

    /// <summary>PnP instance id of the USB4 host router devnode, where applicable.</summary>
    public string? HostRouterInstanceId { get; set; }

    // ---- Fabric detail (administrator only) ----

    /// <summary>USB4 domain ID (e.g. 0x202): one domain per host router.</summary>
    public uint? DomainId { get; set; }

    /// <summary>7-byte USB4 topology ID formatted as "a:b:c:d:e:f:g".</summary>
    public string? TopologyId { get; set; }

    public ushort? SiliconVendorId { get; set; }
    public ushort? SiliconProductId { get; set; }

    /// <summary>Hardware revision of a host router.</summary>
    public uint? SiliconRevision { get; set; }

    /// <summary>What the router was built to: "USB4 1.0", "USB4 2.0" or "Thunderbolt 3".</summary>
    public string? Usb4Version { get; set; }

    /// <summary>Router UUID (ROUTER_CS_7/8), where reported.</summary>
    public string? Uuid { get; set; }

    /// <summary>Vendor and model names from the router's DROM.</summary>
    public string? AsciiVendorName { get; set; }
    public string? AsciiModelName { get; set; }

    /// <summary>Vendor and product IDs of the finished product (as opposed to its USB4 chip).</summary>
    public ushort? UnitVendorId { get; set; }
    public ushort? UnitProductId { get; set; }

    public string? FirmwareVersion { get; set; }

    /// <summary>Bandwidth of the link towards the PC, computed from its negotiated speed and lanes.</summary>
    public double? CurrentBandwidthDownGbps { get; set; }
    public double? CurrentBandwidthUpGbps { get; set; }

    /// <summary>USB4 link generation (2, 3 or 4), where computable.</summary>
    public int? LinkGeneration { get; set; }

    /// <summary>True when the port lanes are bonded (dual-lane).</summary>
    public bool? LanesBonded { get; set; }

    /// <summary>The router's USB4 ports, as reported by the connection manager.</summary>
    public List<Usb4PortInfo> Ports { get; } = new();

    /// <summary>The protocol adapters (PCIe, USB 3, DisplayPort) the router offers for tunnelling.</summary>
    public List<Usb4AdapterInfo> Adapters { get; } = new();

    /// <summary>True when full fabric detail was unavailable because the process was not elevated.</summary>
    public bool FabricDetailRequiresElevation { get; set; }

    public bool HasFabricData =>
        DomainId is not null
        || TopologyId is not null
        || SiliconVendorId is not null
        || AsciiModelName is not null
        || CurrentBandwidthDownGbps is not null;

    public bool HasAnyData => IsUsb4Capable || IsHostRouter || HasFabricData;
}

/// <summary>One USB4 port on a router. A port is identified by the number of its first lane adapter.</summary>
public sealed class Usb4PortInfo
{
    public int? Lane0Adapter { get; set; }
    public int? Lane1Adapter { get; set; }

    /// <summary>True for ports that face away from the PC.</summary>
    public bool IsDownstream { get; set; }

    /// <summary>Topology ID of the router plugged into this port, or null when nothing is.</summary>
    public string? ConnectedTopologyId { get; set; }

    public double? DownGbps { get; set; }
    public double? UpGbps { get; set; }
    public int? Generation { get; set; }
    public int? Lanes { get; set; }

    /// <summary>The fastest link this port could have in each direction, whatever is plugged into it.</summary>
    public double? SupportedGbps { get; set; }

    /// <summary>True when the link runs in Thunderbolt 3 compatibility mode.</summary>
    public bool? IsThunderbolt3 { get; set; }
}

public enum Usb4AdapterKind
{
    Pcie,
    Usb3,
    DisplayPort,
}

/// <summary>A protocol adapter on a router: the point where PCIe, USB 3 or DisplayPort enters or leaves a tunnel.</summary>
public sealed class Usb4AdapterInfo
{
    public Usb4AdapterKind Kind { get; set; }
    public int Number { get; set; }

    /// <summary>True when the adapter faces away from the PC (PCIe/USB 3 "down", DisplayPort "out").</summary>
    public bool IsOutbound { get; set; }

    /// <summary>True while a tunnel is using the adapter.</summary>
    public bool IsTunneled { get; set; }
}