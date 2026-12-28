using System.Text;
using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

/// <summary>
/// Builds a plain-text report for pasting into an email or support ticket: what is plugged into which
/// socket, how each socket is wired, and anything that needs attention. Serial numbers are left out.
/// </summary>
public static class SnapshotReport
{
    public static string Build(UsbSnapshot snapshot, PhysicalTopology? topology = null)
    {
        topology ??= PhysicalTopologyBuilder.Build(snapshot);
        HealthReport health = HealthAnalyzer.Analyze(snapshot, topology);
        var sb = new StringBuilder();

        sb.AppendLine("USB Inspector report");
        sb.AppendLine($"PC:        {UsbDeviceNames.ForPc(snapshot)}");
        sb.AppendLine($"Windows:   {snapshot.OsVersion}");
        sb.AppendLine($"Captured:  {snapshot.CapturedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
        if (snapshot.PowerDelivery is { } power)
        {
            sb.AppendLine($"Power:     {power.Describe()}");
        }

        sb.AppendLine();
        sb.AppendLine(health.Findings.Count == 0 ? "NOTHING TO FIX" : "THINGS TO CHECK");
        foreach (Finding finding in health.Findings)
        {
            sb.AppendLine($"  [{finding.Severity}] {finding.Title}");
            sb.AppendLine($"      {finding.Explanation}");
            sb.AppendLine($"      Next: {finding.NextStep}");
        }

        AppendPorts(sb, "SOCKETS", topology.WithRole(PortRole.External), describeEmpty: true);
        AppendPorts(sb, "BUILT IN", topology.WithRole(PortRole.BuiltIn), describeEmpty: false);

        sb.AppendLine();
        sb.AppendLine("CONTROLLERS");
        foreach (UsbControllerRef controller in topology.Controllers)
        {
            string driver = controller.Node.Pnp?.DriverVersion is string version ? $", driver {version}" : string.Empty;
            sb.AppendLine($"  {controller.Tag}  {controller.Name}{driver}");
        }

        return sb.ToString();
    }

    private static void AppendPorts(StringBuilder sb, string heading, IEnumerable<PhysicalPort> ports, bool describeEmpty)
    {
        List<PhysicalPort> list = ports.ToList();
        if (list.Count == 0)
        {
            return;
        }

        sb.AppendLine();
        sb.AppendLine(heading);
        foreach (PhysicalPort port in list)
        {
            string usb4 = port.MayCarryUsb4 ? ", USB4 not confirmed" : string.Empty;
            sb.AppendLine($"  {port.Name}  ({string.Join(" + ", port.LogicalPorts.Select(DescribeLogicalPort))}{usb4})");
            if (port.Devices.Count == 0 && describeEmpty)
            {
                sb.AppendLine("      Nothing plugged in");
            }

            foreach (PhysicalDevice device in port.Devices)
            {
                AppendDevice(sb, device, "      ");
            }
        }
    }

    private static void AppendDevice(StringBuilder sb, PhysicalDevice device, string indent)
    {
        if (device.Failure is { } failure)
        {
            sb.AppendLine($"{indent}{device.Name}: {failure}");
            return;
        }

        var facts = new List<string> { UsbDeviceClassifier.FriendlyType(UsbDeviceClassifier.Classify(device.Primary)) };
        facts.AddRange(device.Nodes.Select(n => UsbSpeeds.Rate(n.Speed)).Where(rate => rate.Length > 0).Distinct());
        facts.AddRange(device.Nodes.Where(n => n.Usb4?.CurrentBandwidthDownGbps is not null)
            .Select(n => $"USB4 at {UsbSpeeds.Gbps(n.Usb4!.CurrentBandwidthDownGbps!.Value)}"));
        facts.AddRange(device.Nodes.SelectMany(n => n.StorageDevices).SelectMany(d => d.Volumes)
            .Select(v => v.DriveLetter).OfType<string>());
        sb.AppendLine($"{indent}{device.Name}: {string.Join(", ", facts)}");

        foreach (PhysicalPort port in device.Ports.Where(p => p.Devices.Count > 0))
        {
            sb.AppendLine($"{indent}  {port.Name}");
            foreach (PhysicalDevice child in port.Devices)
            {
                AppendDevice(sb, child, indent + "      ");
            }
        }
    }

    private static string DescribeLogicalPort(LogicalPort port)
    {
        string protocol = port.Protocol switch
        {
            UsbProtocol.Usb2 => "USB 2",
            UsbProtocol.Usb3 => "USB 3",
            UsbProtocol.Usb4 => "USB4",
            _ => "USB",
        };
        return port.Number is uint number ? $"{protocol}: controller {port.ControllerTag} port {number}" : $"{protocol}: controller {port.ControllerTag}";
    }
}
