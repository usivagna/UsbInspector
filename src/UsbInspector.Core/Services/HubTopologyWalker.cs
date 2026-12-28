using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using UsbInspector.Core.Interop;
using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

/// <summary>
/// Recursively walks a hub's ports building the USB topology subtree: connected devices,
/// their descriptors, speed/power, USB-C link info, and nested external hubs.
/// </summary>
public sealed class HubTopologyWalker
{
    private const int MaxDepth = 12;
    private const ushort DefaultLanguageId = 0x0409; // English (US)

    private readonly PnpDeviceIndex _pnpIndex;

    public HubTopologyWalker(PnpDeviceIndex pnpIndex) => _pnpIndex = pnpIndex;

    /// <summary>Populates <paramref name="hubNode"/> with a child node for each populated port.</summary>
    public void WalkHub(UsbNode hubNode, string hubName, int depth = 0)
    {
        if (depth > MaxDepth)
        {
            hubNode.Warnings.Add("Maximum hub nesting depth reached; deeper devices were not enumerated.");
            return;
        }

        using SafeFileHandle hub = OpenHubByName(hubName);
        if (hub.IsInvalid)
        {
            hubNode.Warnings.Add($"Could not open hub '{hubName}' (error {Marshal.GetLastWin32Error()}).");
            return;
        }

        ushort? portCount = HubQueries.GetHighestPortNumber(hub);
        if (portCount is null)
        {
            hubNode.Warnings.Add("Could not read hub port count.");
            return;
        }

        var reader = new DescriptorReader(hub);
        for (uint port = 1; port <= portCount.Value; port++)
        {
            UsbNode? child = BuildPortNode(hub, reader, port, depth);
            if (child is not null)
            {
                hubNode.Children.Add(child);
            }
        }
    }

    private UsbNode? BuildPortNode(SafeFileHandle hub, DescriptorReader reader, uint port, int depth)
    {
        NodeConnection? connection = HubQueries.GetNodeConnection(hub, port);
        if (connection is null)
        {
            return null;
        }

        NodeConnectionV2? v2 = HubQueries.GetNodeConnectionV2(hub, port);
        UsbPortInfo? portInfo = HubQueries.GetPortInfo(hub, port, v2);

        if (connection.ConnectionStatus != UsbPortConnectionStatus.DeviceConnected)
        {
            // Represent empty / non-enumerated ports so the port layout is visible.
            return new UsbNode
            {
                Kind = UsbNodeKind.EmptyPort,
                Name = $"Port {port}: {DescribeStatus(connection.ConnectionStatus)}",
                PortNumber = port,
                Port = portInfo,
                Power = new PortPowerInfo { ConnectionStatus = connection.ConnectionStatus },
            };
        }

        double? superSpeedPlusGbps = v2 is { IsAtSuperSpeedPlus: true } ? HubQueries.GetSuperSpeedPlusGbps(hub, port) : null;
        UsbSpeed speed = MapSpeed(connection.SpeedByte, v2, superSpeedPlusGbps);

        var node = new UsbNode
        {
            Kind = connection.IsHub ? UsbNodeKind.ExternalHub : UsbNodeKind.Device,
            PortNumber = port,
            IsHub = connection.IsHub,
            DeviceAddress = connection.DeviceAddress,
            Speed = speed,
            Port = portInfo,
            DeviceDescriptor = connection.DeviceDescriptor,
        };

        ReadDescriptors(node, reader, port);
        AttachPnpProperties(node, hub, port);
        node.CapableSpeed = FindCapableSpeed(speed, v2, node.BosCapabilities);
        node.UsbC = BuildUsbC(node);
        node.Usb4 = BuildUsb4(node);
        node.Power = BuildPower(node, connection);
        node.Name = BuildDisplayName(node);

        if (connection.IsHub)
        {
            string? externalHubName = HubQueries.GetExternalHubName(hub, port);
            if (!string.IsNullOrEmpty(externalHubName))
            {
                node.HubPath = externalHubName;
                WalkHub(node, externalHubName, depth + 1);
            }
            else
            {
                node.Warnings.Add("Device reports as a hub but its hub name could not be read.");
            }
        }

        return node;
    }

    private static void ReadDescriptors(UsbNode node, DescriptorReader reader, uint port)
    {
        UsbDeviceDescriptorInfo? device = node.DeviceDescriptor;
        if (device is null)
        {
            return;
        }

        // Configuration descriptors (with interface/endpoint trees).
        for (byte i = 0; i < device.NumConfigurations; i++)
        {
            UsbConfigurationDescriptorInfo? config = reader.ReadConfiguration(port, i, UsbSpeeds.IsUsb3(node.Speed));
            if (config is not null)
            {
                node.Configurations.Add(config);
            }
        }

        // String descriptors: pick the first supported language.
        ushort[] languages = reader.ReadSupportedLanguages(port);
        ushort lang = languages.Length > 0 ? languages[0] : DefaultLanguageId;

        device.Manufacturer = AddString(node, reader, port, device.ManufacturerIndex, lang);
        device.Product = AddString(node, reader, port, device.ProductIndex, lang);
        device.SerialNumber = AddString(node, reader, port, device.SerialNumberIndex, lang);

        foreach (UsbConfigurationDescriptorInfo config in node.Configurations)
        {
            config.Description = AddString(node, reader, port, config.ConfigurationStringIndex, lang);
            foreach (UsbInterfaceDescriptorInfo iface in config.Interfaces)
            {
                iface.Description = AddString(node, reader, port, iface.InterfaceStringIndex, lang);
            }
        }

        // BOS (USB 3.x / USB 2.1+) capability descriptors.
        if (device.BcdUsb >= 0x0210)
        {
            node.BosCapabilities.AddRange(reader.ReadBos(port));
        }

        if (node.Configurations.Count == 0)
        {
            node.Warnings.Add("Configuration descriptors could not be read (elevation may be required).");
        }
    }

    private static string? AddString(UsbNode node, DescriptorReader reader, uint port, byte index, ushort lang)
    {
        if (index == 0)
        {
            return null;
        }

        string? value = reader.ReadStringDescriptor(port, index, lang);
        if (!string.IsNullOrEmpty(value))
        {
            node.StringDescriptors.Add(new UsbStringDescriptorInfo { Index = index, LanguageId = lang, Value = value });
        }

        return value;
    }

    private void AttachPnpProperties(UsbNode node, SafeFileHandle hub, uint port)
    {
        string? driverKey = HubQueries.GetDriverKeyName(hub, port);
        uint? devInst = _pnpIndex.Resolve(driverKey);
        if (devInst is uint di)
        {
            node.DevInst = di;
            node.Pnp = PnpPropertyReader.Read(di);
            node.InstanceId = node.Pnp.InstanceId;
        }
        else if (!string.IsNullOrEmpty(driverKey))
        {
            node.Warnings.Add($"Could not map device to a PnP node (driver key '{driverKey}').");
        }
    }

    private static UsbCInfo? BuildUsbC(UsbNode node)
    {
        var usbc = new UsbCInfo { IsTypeCConnector = node.Port?.IsTypeC == true };

        // A Billboard capability is how a USB-C accessory lists the alternate modes it wanted to use.
        foreach (UsbBosCapabilityInfo cap in node.BosCapabilities)
        {
            if (cap.CapabilityType == UsbIoctl.USB_DEVICE_CAPABILITY_BILLBOARD)
            {
                usbc.HasBillboardCapability = true;
                usbc.IsTypeCConnector = true;
                usbc.AlternateModes.AddRange(DescriptorParser.ParseBillboard(cap.RawData));
            }
        }

        return usbc.HasAnyData ? usbc : null;
    }

    /// <summary>Hardware IDs and names sometimes carry a USB4 marker for a peripheral or dock.</summary>
    private static Usb4Info? BuildUsb4(UsbNode node)
    {
        bool isMarked = node.Pnp is { } pnp
            && (pnp.HardwareIds.Concat(pnp.CompatibleIds).Any(id => id.Contains("USB4", StringComparison.OrdinalIgnoreCase))
                || (pnp.BusReportedDeviceDesc?.Contains("USB4", StringComparison.OrdinalIgnoreCase) ?? false));
        return isMarked ? new Usb4Info { IsUsb4Capable = true } : null;
    }

    private static PortPowerInfo BuildPower(UsbNode node, NodeConnection connection)
    {
        UsbConfigurationDescriptorInfo? current = node.Configurations
            .FirstOrDefault(c => c.ConfigurationValue == connection.CurrentConfigurationValue)
            ?? node.Configurations.FirstOrDefault();

        return new PortPowerInfo
        {
            RequiredMilliAmps = current?.MaxPowerMilliAmps,
            SelfPowered = current?.SelfPowered,
            RemoteWakeupCapable = current?.RemoteWakeup,
            ConnectionStatus = connection.ConnectionStatus,
        };
    }

    private static string BuildDisplayName(UsbNode node)
    {
        string? friendly = node.Pnp?.BestDisplayName;
        return UsbDeviceNames.Compose(node.DeviceDescriptor?.Manufacturer, node.DeviceDescriptor?.Product)
            ?? (friendly is not null && friendly != node.InstanceId ? friendly : null)
            ?? (node.IsHub ? "USB hub" : "USB device");
    }

    private static SafeFileHandle OpenHubByName(string hubName)
    {
        string path = hubName.StartsWith(@"\\", StringComparison.Ordinal) ? hubName : @"\\.\" + hubName;
        return NativeDevice.Open(path, writeAccess: true);
    }

    /// <summary>
    /// Combines the legacy speed byte with the V2 flags. The legacy query reports SuperSpeed devices as
    /// High Speed, so the V2 flags win whenever they are present.
    /// </summary>
    public static UsbSpeed MapSpeed(byte speedByte, NodeConnectionV2? v2, double? superSpeedPlusGbps)
    {
        if (v2 is { IsAtSuperSpeedPlus: true })
        {
            return superSpeedPlusGbps >= 20 ? UsbSpeed.SuperPlus20 : UsbSpeed.SuperPlus;
        }

        if (v2 is { IsAtSuperSpeed: true })
        {
            return UsbSpeed.Super;
        }

        return speedByte switch
        {
            0 => UsbSpeed.Low,
            1 => UsbSpeed.Full,
            2 => UsbSpeed.High,
            3 => UsbSpeed.Super,
            _ => UsbSpeed.Unknown,
        };
    }

    /// <summary>The fastest tier the device advertises, if that is faster than the link it actually has.</summary>
    public static UsbSpeed FindCapableSpeed(UsbSpeed actual, NodeConnectionV2? v2, IEnumerable<UsbBosCapabilityInfo> bos)
    {
        const byte superSpeedBit = 0x08;
        UsbSpeed capable = UsbSpeed.Unknown;
        if (v2 is { IsSuperSpeedPlusCapable: true }
            || bos.Any(c => c.CapabilityType == UsbIoctl.USB_DEVICE_CAPABILITY_SUPERSPEEDPLUS_USB))
        {
            capable = UsbSpeed.SuperPlus;
        }
        else if (v2 is { IsSuperSpeedCapable: true }
            || bos.Any(c => c.CapabilityType == UsbIoctl.USB_DEVICE_CAPABILITY_SUPERSPEED_USB
                && c.RawData.Length > 4 && (c.RawData[4] & superSpeedBit) != 0))
        {
            capable = UsbSpeed.Super;
        }

        return capable > actual ? capable : UsbSpeed.Unknown;
    }

    private static string DescribeStatus(UsbPortConnectionStatus status) => status switch
    {
        UsbPortConnectionStatus.NoDeviceConnected => "(empty)",
        UsbPortConnectionStatus.DeviceFailedEnumeration => "device failed enumeration",
        UsbPortConnectionStatus.DeviceGeneralFailure => "device general failure",
        UsbPortConnectionStatus.DeviceCausedOvercurrent => "device caused overcurrent",
        UsbPortConnectionStatus.DeviceNotEnoughPower => "not enough power",
        UsbPortConnectionStatus.DeviceNotEnoughBandwidth => "not enough bandwidth",
        UsbPortConnectionStatus.DeviceHubNestedTooDeeply => "hub nested too deeply",
        UsbPortConnectionStatus.DeviceInLegacyHub => "in legacy hub",
        UsbPortConnectionStatus.DeviceEnumerating => "enumerating",
        _ => status.ToString(),
    };
}
