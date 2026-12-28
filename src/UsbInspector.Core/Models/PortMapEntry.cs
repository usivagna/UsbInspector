namespace UsbInspector.Core.Models;

/// <summary>The side of the PC the user says a socket is on. Values are saved to disk, so only append.</summary>
public enum ChassisSide
{
    Unassigned,
    Front,
    Rear,
    Other,
    Left,
    Right,
}

/// <summary>A name the user gave a socket, saved for each of its logical ports.</summary>
/// <param name="Socket">The same for every port that was part of the socket when it was named; null when there was only one.</param>
public sealed record PortAssignment(ChassisSide Location, string Label, string? Socket = null);

/// <summary>A logical hub port, not a firmware-verified chassis receptacle.</summary>
public sealed class PortMapEntry
{
    public required UsbNode Node { get; init; }
    public required string Route { get; init; }
    public string? Key { get; init; }
    public bool IsConnected => Node.Kind is UsbNodeKind.Device or UsbNodeKind.ExternalHub;
}
