using System.ComponentModel;
using System.Runtime.CompilerServices;
using UsbInspector.Core.Models;
using UsbInspector.Core.Services;

namespace UsbInspector_App.ViewModels;

/// <summary>Anything in a diagram that can be selected.</summary>
public abstract class MapItem(Selection selection) : INotifyPropertyChanged
{
    private bool _isSelected;

    public event PropertyChangedEventHandler? PropertyChanged;

    public Selection Selection { get; } = selection;

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

/// <summary>A controller's letter at the top of its rail.</summary>
public sealed class ControllerItem(UsbControllerRef controller) : MapItem(Selection.For(controller))
{
    public string Tag => controller.Tag;
    public string Description => $"{(controller.IsUsb4Router ? "USB4 router" : "Controller")} {controller.Tag}: {controller.Name}";
}

/// <summary>A logical port as drawn on the map: its number, what it speaks and which rail it hangs on.</summary>
public sealed record PinItem(string Number, UsbProtocol Protocol, int Rail)
{
    public string ProtocolName => ProtocolNames.For(Protocol);
}

public static class ProtocolNames
{
    public static string For(UsbProtocol protocol) => protocol switch
    {
        UsbProtocol.Usb2 => "USB 2",
        UsbProtocol.Usb3 => "USB 3",
        UsbProtocol.Usb4 => "USB4",
        _ => "USB",
    };
}

/// <summary>A speed label coloured by the protocol it belongs to.</summary>
public sealed record SpeedPill(string Text, UsbProtocol Protocol);

/// <summary>One device in the tree hanging off a socket.</summary>
public sealed class DeviceRow : MapItem
{
    public DeviceRow(PhysicalDevice device, PhysicalPort port, IReadOnlyList<bool> guides, string? portName, FindingSeverity? severity)
        : base(Selection.For(device))
    {
        Guides = guides;
        PortName = portName;
        Severity = severity;
        Name = device.Name;
        Glyph = DeviceGlyphs.For(device);
        Detail = Describe(device);
        Speeds = SpeedsOf(device);
    }

    private DeviceRow(IReadOnlyList<bool> guides, string text) : base(new Selection(SelectionKind.Device, string.Empty))
    {
        Guides = guides;
        Name = text;
        Glyph = string.Empty;
        Detail = string.Empty;
        Speeds = [];
        IsNote = true;
    }

    public static DeviceRow Note(IReadOnlyList<bool> guides, string text) => new(guides, text);

    /// <summary>
    /// Tree lines to the left of the row, outermost level first. The last entry is the row's own branch;
    /// true means the line continues to a later sibling.
    /// </summary>
    public IReadOnlyList<bool> Guides { get; }

    /// <summary>True for a line of text that isn't a device, such as "2 empty ports".</summary>
    public bool IsNote { get; }
    public bool IsDevice => !IsNote;

    public string Name { get; }
    public string Glyph { get; }
    public string Detail { get; }
    public bool HasDetail => Detail.Length > 0;
    public string? PortName { get; }
    public bool HasPortName => PortName is not null;
    public FindingSeverity? Severity { get; }
    public bool NeedsAttention => Severity is FindingSeverity.Warning or FindingSeverity.Problem;
    public IReadOnlyList<SpeedPill> Speeds { get; }

    public string AccessibleName => string.Join(", ",
        new[] { Name, Detail, string.Join(" and ", Speeds.Select(s => s.Text)), PortName, NeedsAttention ? "needs attention" : null }
            .Where(s => !string.IsNullOrEmpty(s)));

    /// <summary>
    /// The speeds worth showing next to a device. The USB 2 side of a USB 3 hub always runs at 480 Mbps, so
    /// it is only mentioned when it is all there is.
    /// </summary>
    public static IReadOnlyList<SpeedPill> SpeedsOf(PhysicalDevice device)
    {
        bool hasUsb3 = device.Nodes.Any(n => UsbSpeeds.IsUsb3(n.Speed));
        var pills = new List<SpeedPill>();
        foreach (UsbNode node in device.Nodes)
        {
            if (node.Kind == UsbNodeKind.Usb4DeviceRouter)
            {
                string rate = node.Usb4?.CurrentBandwidthDownGbps is double gbps ? UsbSpeeds.Gbps(gbps) : "USB4";
                pills.Insert(0, new SpeedPill(rate, UsbProtocol.Usb4));
            }
            else if (UsbSpeeds.Rate(node.Speed) is { Length: > 0 } rate && (UsbSpeeds.IsUsb3(node.Speed) || !hasUsb3))
            {
                pills.Add(new SpeedPill(rate, ProtocolOf(node)));
            }
        }

        return pills;
    }

    public static UsbProtocol ProtocolOf(UsbNode node) => node.Kind == UsbNodeKind.Usb4DeviceRouter ? UsbProtocol.Usb4
        : UsbSpeeds.IsUsb3(node.Speed) ? UsbProtocol.Usb3
        : UsbProtocol.Usb2;

    /// <summary>
    /// What the device is, after the drive letter or COM port people know it by elsewhere. That comes first so
    /// it is the last thing to go when space is short.
    /// </summary>
    public static string Describe(PhysicalDevice device)
    {
        if (device.Failure is not null)
        {
            return "Windows can't use it";
        }

        return string.Join(" ", KnownAs(device).Append(TypeOf(device)));
    }

    private static string TypeOf(PhysicalDevice device)
    {
        bool hasUsb4 = device.Nodes.Any(n => n.Kind == UsbNodeKind.Usb4DeviceRouter);
        return device.IsHub && hasUsb4 ? "USB4 dock" : UsbDeviceClassifier.FriendlyType(UsbDeviceClassifier.Classify(device.Primary));
    }

    /// <summary>Drive letters and COM ports.</summary>
    public static IEnumerable<string> KnownAs(PhysicalDevice device)
    {
        IEnumerable<string> drives = device.Nodes.SelectMany(n => n.StorageDevices).SelectMany(d => d.Volumes)
            .Select(v => v.DriveLetter).OfType<string>();
        IEnumerable<string> comPorts = device.Nodes.SelectMany(n => n.Functions)
            .Select(f => System.Text.RegularExpressions.Regex.Match(f.Name, @"\((COM\d+)\)"))
            .Where(m => m.Success).Select(m => m.Groups[1].Value);
        return drives.Concat(comPorts).Distinct(StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>One socket on the map with its logical ports on the left and its devices on the right.</summary>
public sealed class SocketRow : MapItem
{
    private bool _isEmphasized;

    public SocketRow(PhysicalPort port, IReadOnlyList<PinItem> pins, IReadOnlyList<DeviceRow> devices, int railCount) : base(Selection.For(port))
    {
        Port = port;
        Pins = pins;
        Devices = devices;
        RailStartsAbove = new bool[railCount];
        RailContinuesBelow = new bool[railCount];
        LinkProtocols = port.Devices.SelectMany(d => d.Nodes).Select(DeviceRow.ProtocolOf).Distinct().Order().ToList();
    }

    public PhysicalPort Port { get; }
    public IReadOnlyList<PinItem> Pins { get; }
    public int PinCount => Pins.Count;
    public int RailCount => RailStartsAbove.Length;
    public IReadOnlyList<DeviceRow> Devices { get; }

    /// <summary>Protocols the plugged-in device is actually using; empty when nothing is plugged in.</summary>
    public IReadOnlyList<UsbProtocol> LinkProtocols { get; }

    /// <summary>For each rail, whether its line enters this row from the row above and leaves to the one below.</summary>
    public bool[] RailStartsAbove { get; }
    public bool[] RailContinuesBelow { get; }

    /// <summary>Section title shown above the first row of a group.</summary>
    public string? Header { get; set; }
    public bool HasHeader => Header is not null;

    /// <summary>True while the row's wires should stand out because something connected to them is selected.</summary>
    public bool IsEmphasized
    {
        get => _isEmphasized;
        set => Set(ref _isEmphasized, value);
    }

    public string Name => Port.Name;
    public bool IsEmpty => Port.Devices.Count == 0;
    public bool IsInUse => !IsEmpty;
    public string EmptyText => Port.Role switch
    {
        PortRole.External => "Empty",
        PortRole.Unconfirmed => "Firmware doesn't describe this port. It may not exist.",
        _ => "Wired to nothing",
    };

    public bool HasSocketDetail => Detail.Length > 0;

    /// <summary>Where the socket is, if the user said so, and what it can do.</summary>
    public string Detail
    {
        get
        {
            var parts = new List<string>();
            if (Port.Label is { Location: not ChassisSide.Unassigned } label)
            {
                parts.Add(ChassisSides.Describe(label.Location));
            }

            if (Port.Role == PortRole.External)
            {
                string protocols = string.Join(" + ", Port.LogicalPorts.Select(p => ProtocolNames.For(p.Protocol)).Distinct()
                    .Concat(Port.MayCarryUsb4 ? ["USB4?"] : []));
                parts.Add(Port.IsTypeC && Port.Label is { Label.Length: > 0 } ? $"USB-C, {protocols}" : protocols);
            }
            else if (Port.Role == PortRole.BuiltIn)
            {
                parts.Add("Inside the PC");
            }

            return string.Join(", ", parts);
        }
    }

    public string AccessibleName => string.Join(", ", new[]
    {
        Name,
        Detail,
        "Windows ports " + string.Join(" and ", Port.LogicalPorts.Select(p => $"{p.ControllerTag} {p.Number}".Trim())),
        IsEmpty ? "empty" : $"{Port.Devices.Count} device{(Port.Devices.Count == 1 ? "" : "s")} plugged in",
    }.Where(s => s.Length > 0));
}

public static class ChassisSides
{
    /// <summary>In the order they are offered; stored values are fixed by the enum.</summary>
    public static IReadOnlyList<ChassisSide> All { get; } =
        [ChassisSide.Unassigned, ChassisSide.Left, ChassisSide.Right, ChassisSide.Front, ChassisSide.Rear, ChassisSide.Other];

    public static string Describe(ChassisSide side) => side switch
    {
        ChassisSide.Unassigned => "Not set",
        ChassisSide.Left => "Left side",
        ChassisSide.Right => "Right side",
        ChassisSide.Rear => "Back",
        ChassisSide.Other => "Somewhere else",
        _ => side.ToString(),
    };
}
