using UsbInspector.Core.Interop;
using UsbInspector.Core.Models;
using Windows.Win32;

namespace UsbInspector.Core.Services;

/// <summary>
/// Discovers USB4 host routers and the routers connected to them. Windows publishes no device-interface
/// GUID for host routers, so they are located by the service bound to each present devnode
/// (<c>Usb4HostRouter</c>). Connected docks and devices are <c>Usb4DeviceRouter</c> devnodes beneath them.
/// </summary>
public sealed class Usb4Enumerator
{
    // The devnode tree is walked via the Configuration Manager. Depth-capped and cycle-guarded so a
    // pathological devnode graph can never hang or overflow.
    private const int MaxSubtreeDepth = 32;

    public IReadOnlyList<UsbNode> Enumerate(List<string> warnings)
    {
        var routers = new List<UsbNode>();

        try
        {
            foreach (DeviceInfoInstance instance in DeviceInfoEnumerator.EnumerateAllPresent())
            {
                if (!IsHostRouter(instance.DevInst))
                {
                    continue;
                }

                UsbNode router = BuildHostRouter(instance);
                AddChildren(router, instance.DevInst, new HashSet<uint>(), 0);
                routers.Add(router);
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"USB4 host router scan failed: {ex.Message}");
        }

        EnrichWithFabricRundown(routers, warnings);
        return routers;
    }

    /// <summary>
    /// Adds link speeds, ports and tunnels from the connection manager's ETW rundown (the same source as
    /// the Windows Settings "USB4 hubs and devices" page). Best-effort: requires elevation, and the PnP
    /// tree stands on its own without it.
    /// </summary>
    private static void EnrichWithFabricRundown(List<UsbNode> routers, List<string> warnings)
    {
        if (routers.Count == 0)
        {
            return;
        }

        try
        {
            Usb4RundownData data = new Usb4RundownReader().Read(warnings);
            new Usb4FabricEnricher().Enrich(routers, data);
        }
        catch (Exception ex)
        {
            warnings.Add($"USB4 fabric enrichment failed: {ex.Message}");
        }
    }

    private static bool IsHostRouter(uint devInst)
    {
        // This runs for every present device, so decide on one property whenever a driver is bound.
        string? service = DevProp.GetString(devInst, PInvoke.DEVPKEY_Device_Service);
        if (!string.IsNullOrEmpty(service))
        {
            return IsHostRouterService(service);
        }

        string? description = DevProp.GetString(devInst, PInvoke.DEVPKEY_Device_DeviceDesc);
        return Contains(description, "usb4") && Contains(description, "host router");
    }

    public static bool IsHostRouterService(string? service)
        => Contains(service, "usb4") && !IsDeviceRouterService(service) && (Contains(service, "host") || Contains(service, "router"));

    public static bool IsDeviceRouterService(string? service) => Contains(service, "usb4devicerouter");

    private static UsbNode BuildHostRouter(DeviceInfoInstance instance)
    {
        PnpDeviceProperties pnp = PnpPropertyReader.Read(instance.DevInst);
        string? instanceId = pnp.InstanceId ?? instance.InstanceId;
        return new UsbNode
        {
            Kind = UsbNodeKind.Usb4HostRouter,
            Name = pnp.BestDisplayName,
            InstanceId = instanceId,
            DevInst = instance.DevInst,
            Pnp = pnp,
            Usb4 = new Usb4Info { IsUsb4Capable = true, IsHostRouter = true, HostRouterInstanceId = instanceId },
        };
    }

    private static void AddChildren(UsbNode parentNode, uint parentDevInst, HashSet<uint> visited, int depth)
    {
        if (depth >= MaxSubtreeDepth)
        {
            parentNode.Warnings.Add("Maximum devnode nesting depth reached; deeper devices were not enumerated.");
            return;
        }

        uint? child = CmDevice.GetChild(parentDevInst);
        while (child is uint devInst)
        {
            if (visited.Add(devInst))
            {
                UsbNode childNode = BuildDevnode(devInst);
                parentNode.Children.Add(childNode);
                AddChildren(childNode, devInst, visited, depth + 1);
            }

            child = CmDevice.GetSibling(devInst);
        }
    }

    private static UsbNode BuildDevnode(uint devInst)
    {
        PnpDeviceProperties pnp = PnpPropertyReader.Read(devInst);
        bool isRouter = IsDeviceRouterService(pnp.Service);
        return new UsbNode
        {
            Kind = isRouter ? UsbNodeKind.Usb4DeviceRouter : UsbNodeKind.PnpDevice,
            Name = (isRouter ? pnp.BusReportedDeviceDesc : null) ?? pnp.BestDisplayName,
            InstanceId = pnp.InstanceId ?? CmDevice.GetDeviceId(devInst),
            DevInst = devInst,
            Pnp = pnp,
            Usb4 = isRouter ? new Usb4Info { IsUsb4Capable = true } : null,
        };
    }

    private static bool Contains(string? value, string token)
        => value is not null && value.Contains(token, StringComparison.OrdinalIgnoreCase);
}