using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

/// <summary>Changes the names people give their sockets.</summary>
public static class SocketNames
{
    /// <summary>
    /// Returns the names with one socket renamed, or its name removed when both side and label are empty. The
    /// name is stored for each logical port, so it holds whichever one Windows reports.
    /// </summary>
    public static Dictionary<string, PortAssignment> Rename(
        IReadOnlyDictionary<string, PortAssignment> names, PhysicalPort port, ChassisSide side, string label)
    {
        var updated = new Dictionary<string, PortAssignment>(names, StringComparer.OrdinalIgnoreCase);
        List<string> keys = port.LogicalPorts.Select(p => p.LabelKey).OfType<string>().ToList();
        string? socket = keys.Count > 1 ? keys[0] : null;
        foreach (string key in keys)
        {
            if (side == ChassisSide.Unassigned && label.Length == 0)
            {
                updated.Remove(key);
            }
            else
            {
                updated[key] = new PortAssignment(side, label, socket);
            }
        }

        return updated;
    }
}
