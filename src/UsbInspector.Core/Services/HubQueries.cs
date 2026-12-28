using Microsoft.Win32.SafeHandles;
using System.Text;
using UsbInspector.Core.Interop;
using UsbInspector.Core.Models;
using Windows.Win32.Devices.Usb;

namespace UsbInspector.Core.Services;

/// <summary>Result of querying a single hub port connection.</summary>
public sealed class NodeConnection
{
    public uint Port { get; init; }
    public byte SpeedByte { get; init; }
    public bool IsHub { get; init; }
    public ushort DeviceAddress { get; init; }
    public UsbPortConnectionStatus ConnectionStatus { get; init; }
    public byte CurrentConfigurationValue { get; init; }
    public UsbDeviceDescriptorInfo? DeviceDescriptor { get; init; }
}

/// <summary>Protocol and SuperSpeed bits from USB_NODE_CONNECTION_INFORMATION_EX_V2.</summary>
public readonly record struct NodeConnectionV2(uint Protocols, uint Flags)
{
    public bool SupportsUsb1 => (Protocols & 0x1) != 0;
    public bool SupportsUsb2 => (Protocols & 0x2) != 0;
    public bool SupportsUsb3 => (Protocols & 0x4) != 0;

    public bool IsAtSuperSpeed => (Flags & 0x1) != 0;
    public bool IsSuperSpeedCapable => (Flags & 0x2) != 0;
    public bool IsAtSuperSpeedPlus => (Flags & 0x4) != 0;
    public bool IsSuperSpeedPlusCapable => (Flags & 0x8) != 0;
}

/// <summary>Low-level IOCTL queries issued against an open USB hub handle.</summary>
public static unsafe class HubQueries
{
    public static ushort? GetHighestPortNumber(SafeFileHandle hub)
    {
        int size = sizeof(USB_HUB_INFORMATION_EX);
        var buffer = new byte[size];
        if (!NativeDevice.Control(hub, UsbIoctl.IOCTL_USB_GET_HUB_INFORMATION_EX, buffer, out _))
        {
            return null;
        }

        fixed (byte* p = buffer)
        {
            var info = (USB_HUB_INFORMATION_EX*)p;
            return info->HighestPortNumber;
        }
    }

    public static NodeConnection? GetNodeConnection(SafeFileHandle hub, uint port)
    {
        int size = sizeof(USB_NODE_CONNECTION_INFORMATION_EX) + (32 * sizeof(USB_PIPE_INFO));
        var buffer = new byte[size];

        // Set ConnectionIndex (first field).
        BitConverter.TryWriteBytes(buffer.AsSpan(0, 4), port);

        if (!NativeDevice.Control(hub, UsbIoctl.IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX, buffer, out _))
        {
            return null;
        }

        fixed (byte* p = buffer)
        {
            var info = (USB_NODE_CONNECTION_INFORMATION_EX*)p;
            USB_DEVICE_DESCRIPTOR d = info->DeviceDescriptor;
            var status = (UsbPortConnectionStatus)(int)info->ConnectionStatus;

            UsbDeviceDescriptorInfo? deviceDescriptor = null;
            if (status == UsbPortConnectionStatus.DeviceConnected)
            {
                deviceDescriptor = new UsbDeviceDescriptorInfo
                {
                    BcdUsb = d.bcdUSB,
                    DeviceClass = d.bDeviceClass,
                    DeviceSubClass = d.bDeviceSubClass,
                    DeviceProtocol = d.bDeviceProtocol,
                    MaxPacketSize0 = d.bMaxPacketSize0,
                    IdVendor = d.idVendor,
                    IdProduct = d.idProduct,
                    BcdDevice = d.bcdDevice,
                    ManufacturerIndex = d.iManufacturer,
                    ProductIndex = d.iProduct,
                    SerialNumberIndex = d.iSerialNumber,
                    NumConfigurations = d.bNumConfigurations,
                };
            }

            return new NodeConnection
            {
                Port = port,
                SpeedByte = info->Speed,
                IsHub = info->DeviceIsHub != 0,
                DeviceAddress = info->DeviceAddress,
                ConnectionStatus = status,
                CurrentConfigurationValue = info->CurrentConfigurationValue,
                DeviceDescriptor = deviceDescriptor,
            };
        }
    }

    /// <summary>
    /// Reads the protocols a port supports and the attached device's SuperSpeed state. This is the only
    /// query that reveals SuperSpeed: the older one reports USB 3 devices as High Speed.
    /// </summary>
    public static NodeConnectionV2? GetNodeConnectionV2(SafeFileHandle hub, uint port)
    {
        const uint usb1AndUsb2AndUsb3 = 0x7;
        var buffer = new byte[16];
        BitConverter.TryWriteBytes(buffer.AsSpan(0, 4), port);                 // ConnectionIndex
        BitConverter.TryWriteBytes(buffer.AsSpan(4, 4), (uint)buffer.Length);  // Length

        // SupportedUsbProtocols is in/out: the caller must say which protocols it understands,
        // otherwise the hub driver rejects the request with ERROR_INVALID_PARAMETER.
        BitConverter.TryWriteBytes(buffer.AsSpan(8, 4), usb1AndUsb2AndUsb3);

        return NativeDevice.Control(hub, UsbIoctl.IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX_V2, buffer, out _)
            ? new NodeConnectionV2(BitConverter.ToUInt32(buffer, 8), BitConverter.ToUInt32(buffer, 12))
            : null;
    }

    /// <summary>Reads the negotiated SuperSpeedPlus rate in Gbps (Windows 10 1809+), or null when unavailable.</summary>
    public static double? GetSuperSpeedPlusGbps(SafeFileHandle hub, uint port)
    {
        var buffer = new byte[24];
        BitConverter.TryWriteBytes(buffer.AsSpan(0, 4), port);
        BitConverter.TryWriteBytes(buffer.AsSpan(4, 4), (uint)buffer.Length);
        if (!NativeDevice.Control(hub, UsbIoctl.IOCTL_USB_GET_NODE_CONNECTION_SUPERSPEEDPLUS_INFORMATION, buffer, out _))
        {
            return null;
        }

        double gbps = Math.Max(
            SublinkGbps(BitConverter.ToUInt32(buffer, 8), BitConverter.ToUInt32(buffer, 12)),
            SublinkGbps(BitConverter.ToUInt32(buffer, 16), BitConverter.ToUInt32(buffer, 20)));
        return gbps > 0 ? gbps : null;
    }

    /// <summary>
    /// Decodes a bmSublinkSpeedAttr value: per-lane speed is a mantissa (bits 16-31) scaled by
    /// 1000^exponent (bits 4-5); the lane count is zero-based.
    /// </summary>
    public static double SublinkGbps(uint attribute, uint zeroBasedLaneCount)
    {
        uint mantissa = attribute >> 16;
        int exponent = (int)((attribute >> 4) & 0x3);
        return mantissa * Math.Pow(1000, exponent) / 1e9 * (zeroBasedLaneCount + 1);
    }

    /// <summary>
    /// Reads what kind of connector a port has and which other logical ports share it. Works for empty
    /// ports and without administrator rights, so it is the basis of the physical port map.
    /// </summary>
    public static UsbPortInfo? GetPortInfo(SafeFileHandle hub, uint port, NodeConnectionV2? v2)
    {
        const int maxCompanions = 16;
        UsbPortInfo? info = null;
        for (ushort index = 0; index < maxCompanions; index++)
        {
            var buffer = new byte[2048];
            BitConverter.TryWriteBytes(buffer.AsSpan(0, 4), port);     // ConnectionIndex
            BitConverter.TryWriteBytes(buffer.AsSpan(12, 2), index);   // CompanionIndex
            if (!NativeDevice.Control(hub, UsbIoctl.IOCTL_USB_GET_PORT_CONNECTOR_PROPERTIES, buffer, out _))
            {
                break;
            }

            info ??= ParsePortProperties(BitConverter.ToUInt32(buffer, 8));
            if (ParseCompanion(buffer) is not { } companion)
            {
                break;
            }

            info.Companions.Add(companion);
        }

        if (info is not null && v2 is { } protocols)
        {
            info.SupportsUsb1 = protocols.SupportsUsb1;
            info.SupportsUsb2 = protocols.SupportsUsb2;
            info.SupportsUsb3 = protocols.SupportsUsb3;
        }

        return info;
    }

    public static UsbPortInfo ParsePortProperties(uint properties) => new()
    {
        IsUserConnectable = (properties & 0x1) != 0,
        IsDebugCapable = (properties & 0x2) != 0,
        HasMultipleCompanions = (properties & 0x4) != 0,
        IsTypeC = (properties & 0x8) != 0,
    };

    /// <summary>Parses the companion fields of USB_PORT_CONNECTOR_PROPERTIES; port 0 means "no more companions".</summary>
    public static UsbCompanionPort? ParseCompanion(ReadOnlySpan<byte> buffer)
    {
        const int nameOffset = 16;
        ushort companionPort = BitConverter.ToUInt16(buffer.Slice(14, 2));
        if (companionPort == 0)
        {
            return null;
        }

        string hubPath = Encoding.Unicode.GetString(buffer[nameOffset..]);
        int end = hubPath.IndexOf('\0');
        return new UsbCompanionPort(end >= 0 ? hubPath[..end] : hubPath, companionPort);
    }

    public static string? GetExternalHubName(SafeFileHandle hub, uint port)
        => ReadConnectionString(hub, port, UsbIoctl.IOCTL_USB_GET_NODE_CONNECTION_NAME);

    public static string? GetDriverKeyName(SafeFileHandle hub, uint port)
        => ReadConnectionString(hub, port, UsbIoctl.IOCTL_USB_GET_NODE_CONNECTION_DRIVERKEY_NAME);

    /// <summary>Reads a host controller's root hub name (USB_ROOT_HUB_NAME: name at offset 4).</summary>
    public static string? GetRootHubName(SafeFileHandle controller)
    {
        const int stringOffset = 4;
        var buffer = new byte[2048];
        if (!NativeDevice.Control(controller, UsbIoctl.IOCTL_USB_GET_ROOT_HUB_NAME, buffer, out uint returned)
            || returned <= stringOffset)
        {
            return null;
        }

        uint actualLength = BitConverter.ToUInt32(buffer, 0);
        int stringBytes = (int)Math.Min(actualLength, returned) - stringOffset;
        if (stringBytes <= 0)
        {
            return null;
        }

        return Encoding.Unicode.GetString(buffer, stringOffset, stringBytes).TrimEnd('\0');
    }

    // Both USB_NODE_CONNECTION_NAME and USB_NODE_CONNECTION_DRIVERKEY_NAME share the layout:
    // uint ConnectionIndex; uint ActualLength; WCHAR Name[1]; -> string starts at byte offset 8.
    private static string? ReadConnectionString(SafeFileHandle hub, uint port, uint ioctl)
    {
        const int stringOffset = 8;
        var buffer = new byte[2048];
        BitConverter.TryWriteBytes(buffer.AsSpan(0, 4), port);

        if (!NativeDevice.Control(hub, ioctl, buffer, out uint returned) || returned <= stringOffset)
        {
            return null;
        }

        uint actualLength = BitConverter.ToUInt32(buffer, 4);
        int stringBytes = (int)Math.Min(actualLength, returned) - stringOffset;
        if (stringBytes <= 0)
        {
            return null;
        }

        return Encoding.Unicode.GetString(buffer, stringOffset, stringBytes).TrimEnd('\0');
    }
}
