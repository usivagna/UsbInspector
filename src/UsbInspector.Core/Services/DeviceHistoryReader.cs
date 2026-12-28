using UsbInspector.Core.Interop;
using UsbInspector.Core.Models;
using Windows.Win32;

namespace UsbInspector.Core.Services;

/// <summary>
/// Reads every USB accessory Windows still has a record of. Device Manager only shows these behind
/// "Show hidden devices", and never shows when they were last connected.
/// </summary>
public static class DeviceHistoryReader
{
    public static IReadOnlyList<DeviceHistoryEntry> Read()
        => DeviceInfoEnumerator.EnumerateKnown("USB")
            .Where(d => IsAccessory(d.InstanceId))
            .Select(Describe)
            .OrderByDescending(e => e.IsConnected)
            .ThenByDescending(e => e.LastConnected)
            .ToList();

    /// <summary>Leaves out root hubs and the per-interface children of composite devices.</summary>
    public static bool IsAccessory(string instanceId)
        => instanceId.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase)
            && !instanceId.Contains("&MI_", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The serial number is the last part of the instance ID, unless it contains an ampersand: that marks
    /// an ID Windows generated from the port because the device has no serial number of its own.
    /// </summary>
    public static string? SerialNumberFrom(string instanceId)
    {
        string last = instanceId[(instanceId.LastIndexOf('\\') + 1)..];
        return last.Length > 0 && !last.Contains('&') ? last : null;
    }

    /// <summary>"USB\VID_0781&amp;PID_5581\…" → "0781:5581".</summary>
    public static string? HardwareIdFrom(string instanceId)
    {
        const string prefix = @"USB\VID_";
        const string separator = "&PID_";
        int product = instanceId.IndexOf(separator, StringComparison.OrdinalIgnoreCase);
        return instanceId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && product == prefix.Length + 4
            && instanceId.Length >= product + separator.Length + 4
                ? $"{instanceId.Substring(prefix.Length, 4)}:{instanceId.Substring(product + separator.Length, 4)}".ToUpperInvariant()
                : null;
    }

    private static DeviceHistoryEntry Describe(DeviceInfoInstance device)
    {
        uint devInst = device.DevInst;
        return new DeviceHistoryEntry
        {
            Name = DevProp.GetString(devInst, PInvoke.DEVPKEY_Device_FriendlyName)
                ?? DevProp.GetString(devInst, PInvoke.DEVPKEY_Device_BusReportedDeviceDesc)
                ?? DevProp.GetString(devInst, PInvoke.DEVPKEY_Device_DeviceDesc)
                ?? "USB device",
            InstanceId = device.InstanceId,
            Class = DevProp.GetString(devInst, PInvoke.DEVPKEY_Device_Class),
            HardwareId = HardwareIdFrom(device.InstanceId),
            SerialNumber = SerialNumberFrom(device.InstanceId),
            IsConnected = DevProp.GetBoolean(devInst, PInvoke.DEVPKEY_Device_IsPresent) == true,
            FirstConnected = DevProp.GetDate(devInst, PInvoke.DEVPKEY_Device_FirstInstallDate),
            LastConnected = DevProp.GetDate(devInst, PInvoke.DEVPKEY_Device_LastArrivalDate),
            LastDisconnected = DevProp.GetDate(devInst, PInvoke.DEVPKEY_Device_LastRemovalDate),
        };
    }
}
