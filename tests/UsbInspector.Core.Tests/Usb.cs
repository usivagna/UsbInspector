using UsbInspector.Core.Models;
using UsbInspector.Core.Services;

namespace UsbInspector.Core.Tests;

/// <summary>Builds small USB trees in the shape a scan produces.</summary>
internal static class Usb
{
    /// <summary>The container Windows puts everything built in to the PC in.</summary>
    public const string ThisPc = "{00000000-0000-0000-ffff-ffffffffffff}";

    public static UsbSnapshot Snapshot(params UsbNode[] controllers)
    {
        var snapshot = new UsbSnapshot();
        snapshot.HostControllers.AddRange(controllers);
        return snapshot;
    }

    public static UsbNode Controller(string name, params UsbNode[] ports)
    {
        var rootHub = new UsbNode { Kind = UsbNodeKind.RootHub, HubPath = $"USB#ROOT_HUB30#{name}#{{hub}}" };
        rootHub.Children.AddRange(ports);
        return new UsbNode
        {
            Kind = UsbNodeKind.HostController,
            Name = name,
            InstanceId = $@"PCI\{name}",
            Pnp = new PnpDeviceProperties(),
            Children = { rootHub },
        };
    }

    public static UsbNode Port(uint number, UsbProtocol protocol, bool userConnectable = true, bool typeC = false) => new()
    {
        Kind = UsbNodeKind.EmptyPort,
        PortNumber = number,
        Port = new UsbPortInfo
        {
            SupportsUsb2 = protocol == UsbProtocol.Usb2,
            SupportsUsb3 = protocol == UsbProtocol.Usb3,
            IsUserConnectable = userConnectable,
            IsTypeC = typeC,
        },
        Power = new PortPowerInfo { ConnectionStatus = UsbPortConnectionStatus.NoDeviceConnected },
    };

    /// <summary>Has firmware say that this port and one on a controller share a connector. Windows spells the hub's path differently here.</summary>
    public static UsbNode SharedWith(this UsbNode port, string controller, uint number)
    {
        port.Port!.Companions.Add(new UsbCompanionPort($@"\\?\usb#root_hub30#{controller.ToLowerInvariant()}#{{hub}}", number));
        return port;
    }

    /// <summary>The same for two ports of one hub, which Windows lists as a hub on each bus.</summary>
    public static UsbNode SharedWithHub(this UsbNode port, string hub, UsbSpeed half, uint number)
    {
        port.Port!.Companions.Add(new UsbCompanionPort(HubPath(hub, half), number));
        return port;
    }

    public static UsbNode Plug(this UsbNode port, string name, UsbSpeed speed, string? container = null)
    {
        port.Kind = UsbNodeKind.Device;
        port.Name = name;
        port.InstanceId = $@"USB\{name}\{speed}";
        port.Speed = speed;
        port.Pnp = new PnpDeviceProperties { ContainerId = container, IsPartOfComputer = container == ThisPc };
        port.Power!.ConnectionStatus = UsbPortConnectionStatus.DeviceConnected;
        return port;
    }

    public static UsbNode PlugHub(this UsbNode port, string name, UsbSpeed speed, string container, params UsbNode[] ports)
    {
        port.Plug(name, speed, container);
        port.Kind = UsbNodeKind.ExternalHub;
        port.HubPath = HubPath(name, speed);
        port.Children.AddRange(ports);
        return port;
    }

    private static string HubPath(string name, UsbSpeed speed) => $"USB#{name}#{speed}#{{hub}}";

    /// <summary>What Windows reports when a device made by <see cref="Plug"/> comes or goes.</summary>
    public static UsbDeviceEvent Event(string name, UsbSpeed speed, bool arrived, string interfaceClass = "{a5dcbf10-6530-11d2-901f-00c04fb951ed}") => new()
    {
        Kind = arrived ? UsbDeviceEventKind.InterfaceArrived : UsbDeviceEventKind.InterfaceRemoved,
        Subject = $@"\\?\USB#{name}#{speed}#{interfaceClass}",
    };

    public static UsbNode Usb4Router(string name, params UsbNode[] connected)
    {
        // Windows puts a stand-in for the router's own ports between it and anything plugged in.
        var root = new UsbNode { Kind = UsbNodeKind.Usb4DeviceRouter, Usb4 = new Usb4Info { TopologyId = "0:0:0:0:0:0:0" } };
        root.Children.AddRange(connected);
        return new UsbNode
        {
            Kind = UsbNodeKind.Usb4HostRouter,
            Name = name,
            InstanceId = $@"PCI\{name}",
            Usb4 = new Usb4Info { IsHostRouter = true, IsUsb4Capable = true },
            Children = { root },
        };
    }

    public static UsbNode Usb4Device(string name, string topologyId, string? container = null, params UsbNode[] connected)
    {
        var device = new UsbNode
        {
            Kind = UsbNodeKind.Usb4DeviceRouter,
            Name = name,
            InstanceId = $@"USB4\{name}",
            Pnp = new PnpDeviceProperties { ContainerId = container },
            Usb4 = new Usb4Info { IsUsb4Capable = true, TopologyId = topologyId },
        };
        device.Children.AddRange(connected);
        return device;
    }
}
