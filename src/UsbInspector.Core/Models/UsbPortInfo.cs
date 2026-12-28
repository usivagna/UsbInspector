namespace UsbInspector.Core.Models;

/// <summary>
/// What the hub driver reports about one logical port, whether or not anything is plugged in:
/// the protocols it carries, its connector type, and the other logical ports wired to the same
/// physical connector. For ports on the PC itself, Windows takes this from firmware (ACPI _UPC/_PLD).
/// </summary>
public sealed class UsbPortInfo
{
    /// <summary>True when Windows considers the port reachable by the user.</summary>
    public bool IsUserConnectable { get; set; }

    public bool IsDebugCapable { get; set; }
    public bool HasMultipleCompanions { get; set; }
    public bool IsTypeC { get; set; }

    public bool SupportsUsb1 { get; set; }
    public bool SupportsUsb2 { get; set; }
    public bool SupportsUsb3 { get; set; }

    /// <summary>Logical ports that share this port's physical connector.</summary>
    public List<UsbCompanionPort> Companions { get; set; } = new();
}

/// <summary>Points at another logical port by its hub's symbolic link and 1-based port number.</summary>
public sealed record UsbCompanionPort(string HubPath, uint PortNumber);

/// <summary>A software function Windows created for a USB device (keyboard, COM port, disk, camera…).</summary>
public sealed class UsbFunctionInfo
{
    public string Name { get; set; } = string.Empty;
    public string? Class { get; set; }
    public string? Service { get; set; }
    public string? InstanceId { get; set; }
    public uint? ProblemCode { get; set; }

    /// <summary>Nesting below the USB device itself (1 = direct child).</summary>
    public int Depth { get; set; }
}

/// <summary>Where firmware says a port or device sits on the PC (decoded ACPI _PLD).</summary>
public sealed class PhysicalLocation
{
    /// <summary>Chassis panel: Top, Bottom, Left, Right, Front or Back. Null when firmware says "unknown".</summary>
    public string? Panel { get; set; }

    public string? Vertical { get; set; }
    public string? Horizontal { get; set; }
    public bool IsUserVisible { get; set; }
    public bool IsInDock { get; set; }
    public bool IsInLid { get; set; }

    private static readonly string?[] Panels = ["Top", "Bottom", "Left", "Right", "Front", "Back", null, null];
    private static readonly string?[] VerticalPositions = ["Upper", null, "Lower", null];
    private static readonly string?[] HorizontalPositions = ["Left", null, "Right", null];

    /// <summary>Decodes the _PLD buffer (ACPI 6.x, section 6.1.8). Returns null for a malformed buffer.</summary>
    public static PhysicalLocation? Decode(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 16)
        {
            return null;
        }

        // Bits 64-73 hold the fields we need; byte 8 is bits 64-71 and byte 9 is bits 72-79.
        int bits = buffer[8] | (buffer[9] << 8);
        return new PhysicalLocation
        {
            IsUserVisible = (bits & 0x1) != 0,
            IsInDock = (bits & 0x2) != 0,
            IsInLid = (bits & 0x4) != 0,
            Panel = Panels[(bits >> 3) & 0x7],
            Vertical = VerticalPositions[(bits >> 6) & 0x3],
            Horizontal = HorizontalPositions[(bits >> 8) & 0x3],
        };
    }
}
