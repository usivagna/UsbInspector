namespace UsbInspector.Core.Models;

/// <summary>
/// USB Type-C information for a connected device: whether it sits on a Type-C socket (reported by the
/// hub driver) and which alternate modes it advertises through a Billboard capability.
/// </summary>
public sealed class UsbCInfo
{
    public bool IsTypeCConnector { get; set; }

    /// <summary>
    /// True when the device exposes a Billboard capability. Accessories do this to explain an alternate
    /// mode (such as DisplayPort) that the socket or cable did not enter.
    /// </summary>
    public bool HasBillboardCapability { get; set; }

    public List<UsbAltModeInfo> AlternateModes { get; } = new();

    public bool HasAnyData => IsTypeCConnector || HasBillboardCapability || AlternateModes.Count > 0;
}

/// <summary>A single USB-C alternate mode advertised by a Billboard device.</summary>
public sealed class UsbAltModeInfo
{
    /// <summary>The <see cref="State"/> of a mode that was entered successfully.</summary>
    public const string Working = "Working";

    public ushort SVID { get; init; }
    public byte Index { get; init; }
    public string? Name { get; set; }

    /// <summary>What happened when the mode was negotiated, in plain words.</summary>
    public string? State { get; set; }

    public string SvidHex => $"0x{SVID:X4}";
}
