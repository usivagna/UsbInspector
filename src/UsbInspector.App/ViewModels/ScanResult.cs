using UsbInspector.Core.Models;
using UsbInspector.Core.Services;

namespace UsbInspector_App.ViewModels;

/// <summary>A scan and what was worked out from it.</summary>
public sealed record ScanResult(UsbSnapshot Snapshot, PhysicalTopology Topology, HealthReport Health)
{
    public static ScanResult From(UsbSnapshot snapshot, IReadOnlyDictionary<string, PortAssignment>? names = null)
    {
        PhysicalTopology topology = PhysicalTopologyBuilder.Build(snapshot, names);
        return new(snapshot, topology, HealthAnalyzer.Analyze(snapshot, topology));
    }
}

/// <summary>What a scan of this PC found, next to the scan before it.</summary>
/// <param name="Before">Null for the first scan.</param>
/// <param name="Changes">Devices that came, went or changed. Ones that keep reconnecting are left out; they are reported once, as a problem.</param>
/// <param name="Events">What Windows reported in between, about the same devices.</param>
public sealed record LiveUpdate(
    ScanResult? Before, ScanResult After, IReadOnlyList<DeviceChange> Changes, IReadOnlyList<UsbDeviceEvent> Events);
