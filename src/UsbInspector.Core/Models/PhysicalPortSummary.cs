using UsbInspector.Core.Services;

namespace UsbInspector.Core.Models;

/// <summary>A flat, self-explanatory description of one socket for JSON exports.</summary>
public sealed record PhysicalPortSummary(
    string Name,
    PortRole Role,
    bool IsTypeC,
    PortEvidence Evidence,
    bool MayCarryUsb4,
    IReadOnlyList<string> LogicalPorts,
    IReadOnlyList<string> Devices)
{
    public static IReadOnlyList<PhysicalPortSummary> Describe(UsbSnapshot snapshot)
        => PhysicalTopologyBuilder.Build(snapshot).Ports.Select(port => new PhysicalPortSummary(
            port.Name,
            port.Role,
            port.IsTypeC,
            port.Evidence,
            port.MayCarryUsb4,
            port.LogicalPorts.Select(p => $"{p.Protocol}: controller {p.ControllerTag}, port {p.Number?.ToString() ?? "unknown"}").ToList(),
            port.Devices.Select(d => d.Name).ToList())).ToList();
}
