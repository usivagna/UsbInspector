namespace UsbInspector.Core.Models;

/// <summary>A USB accessory Windows remembers, whether or not it is connected now.</summary>
public sealed class DeviceHistoryEntry
{
    public string Name { get; set; } = string.Empty;
    public string InstanceId { get; set; } = string.Empty;
    public string? Class { get; set; }

    /// <summary>"VID:PID" in hexadecimal, for looking a device up.</summary>
    public string? HardwareId { get; set; }

    /// <summary>The device's own serial number. Null when it has none and Windows made up an ID from the port.</summary>
    public string? SerialNumber { get; set; }

    public bool IsConnected { get; set; }
    public DateTimeOffset? FirstConnected { get; set; }
    public DateTimeOffset? LastConnected { get; set; }
    public DateTimeOffset? LastDisconnected { get; set; }
}

/// <summary>Whether Windows may power down idle USB devices. Null when the setting could not be read.</summary>
public sealed class UsbPowerSettings
{
    public bool? SelectiveSuspendPluggedIn { get; set; }
    public bool? SelectiveSuspendOnBattery { get; set; }
}
