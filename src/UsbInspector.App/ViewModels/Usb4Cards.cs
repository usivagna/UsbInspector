using System.Windows.Input;
using UsbInspector.Core.Models;
using UsbInspector.Core.Services;

namespace UsbInspector_App.ViewModels;

/// <summary>A router in the USB4 fabric diagram, with the links leading away from the PC.</summary>
public sealed class Usb4Card(string name, string detail, Selection selection) : MapItem(selection)
{
    public string Name { get; } = name;
    public string Detail { get; } = detail;
    public string AccessibleName => Detail.Length > 0 ? $"{Name}, {Detail}" : Name;

    /// <summary>Selects this router; takes <see cref="MapItem.Selection"/> as its parameter.</summary>
    public ICommand? SelectCommand { get; init; }

    public IReadOnlyList<Usb4PortChip> Ports { get; init; } = [];
    public IReadOnlyList<Usb4AdapterChip> Adapters { get; init; } = [];
    public IReadOnlyList<Usb4Link> Links { get; init; } = [];
    public bool HasPorts => Ports.Count > 0;
    public bool HasAdapters => Adapters.Count > 0;

    /// <summary>Marks the selected router, whether it is this one or one further down the chain.</summary>
    public void ApplySelection(Selection selection)
    {
        IsSelected = Selection == selection;
        foreach (Usb4Link link in Links)
        {
            link.Device.ApplySelection(selection);
        }
    }

    public static IReadOnlyList<Usb4Card> Build(PhysicalTopology topology, ICommand? select = null)
    {
        Dictionary<UsbNode, Selection> devices = topology.AllPorts()
            .SelectMany(p => p.Devices).SelectMany(d => d.Nodes.Select(n => (n, selection: Selection.For(d))))
            .ToDictionary(x => x.n, x => x.selection);

        return topology.Controllers.Where(c => c.IsUsb4Router).Select(controller =>
        {
            ILookup<UsbNode?, UsbNode> children = PhysicalTopologyBuilder.ConnectedRouters(controller.Node).ToLookup(x => x.Parent, x => x.Router);
            Usb4Info host = controller.Node.Usb4!;
            return new Usb4Card($"USB4 router {controller.Tag}", controller.Name, Selection.For(controller))
            {
                SelectCommand = select,
                Ports = PortsOf(host),
                Adapters = AdaptersOf(host),
                Links = children[null].Select(r => Link(r, host)).ToList(),
            };

            Usb4Link Link(UsbNode router, Usb4Info upstream)
            {
                Usb4Info info = router.Usb4!;
                string detail = string.Join(", ", new[]
                {
                    info.SiliconVendorId is ushort v ? $"chip {v:X4}:{info.SiliconProductId:X4}" : null,
                    info.FirmwareVersion is string firmware ? $"firmware {firmware}" : null,
                }.OfType<string>());
                var card = new Usb4Card(router.Name, detail, devices.GetValueOrDefault(router, Selection.For(controller)))
                {
                    SelectCommand = select,
                    Ports = PortsOf(info),
                    Adapters = AdaptersOf(info),
                    Links = children[router].Select(r => Link(r, info)).ToList(),
                };
                return new Usb4Link(PortOf(info, upstream), SpeedOf(info), Usb4Tunnel.To(router, children), card);
            }
        }).ToList();
    }

    private static IReadOnlyList<Usb4PortChip> PortsOf(Usb4Info router)
        => router.Ports.Where(p => p.IsDownstream).Select(p => new Usb4PortChip(
            $"Port {p.Lane0Adapter}", p.ConnectedTopologyId is not null)).ToList();

    private static IReadOnlyList<Usb4AdapterChip> AdaptersOf(Usb4Info router)
        => router.Adapters.Select(a => new Usb4AdapterChip(a.Kind, a.Number, DirectionOf(a), a.IsTunneled)).ToList();

    private static string DirectionOf(Usb4AdapterInfo adapter) => adapter.Kind == Usb4AdapterKind.DisplayPort
        ? adapter.IsOutbound ? "out" : "in"
        : adapter.IsOutbound ? "down" : "up";

    private static string PortOf(Usb4Info router, Usb4Info upstream)
        => upstream.Ports.FirstOrDefault(p => p.ConnectedTopologyId is not null && p.ConnectedTopologyId == router.TopologyId)?.Lane0Adapter is int port
            ? $"Port {port}"
            : Usb4Fabric.HostPort(router.TopologyId) is int hop && upstream.TopologyId is not null && Usb4Fabric.IsRoot(upstream.TopologyId)
                ? $"Port {hop}"
                : string.Empty;

    private static string SpeedOf(Usb4Info router) => router.CurrentBandwidthDownGbps is double gbps
        ? $"{UsbSpeeds.Gbps(gbps)}, {(router.LanesBonded == true ? "two lanes" : "one lane")}"
        : "Speed not available";
}

public sealed record Usb4PortChip(string Name, bool IsConnected)
{
    public string Text => IsConnected ? $"{Name}, connected" : $"{Name}, empty";
}

public sealed record Usb4AdapterChip(Usb4AdapterKind Kind, int Number, string Direction, bool IsTunneled)
{
    public string Text => $"{(Kind == Usb4AdapterKind.DisplayPort ? "DP" : Usb4Names.For(Kind))} {Direction} {Number}";
    public string Hint => $"{Usb4Names.For(Kind)} adapter {Number}: {(IsTunneled ? "carrying a tunnel" : "idle")}";
}

/// <summary>PCIe, USB 3 or a display signal travelling through a USB4 link.</summary>
public sealed record Usb4Tunnel(Usb4AdapterKind Kind, string Text)
{
    /// <summary>Everything a USB4 router in the PC sends out. Each of its adapters in use is one tunnel.</summary>
    public static IReadOnlyList<Usb4Tunnel> From(UsbNode hostRouter)
        => Describe(kind => hostRouter.Usb4!.Adapters.Count(a => a.IsTunneled && a.Kind == kind));

    /// <summary>
    /// What crosses the link to a device. PCIe and USB 3 are handed on hop by hop, so each router has an end of
    /// its own. DisplayPort runs straight from the PC to the router the monitor is on, through every link before it.
    /// </summary>
    public static IReadOnlyList<Usb4Tunnel> To(UsbNode router, ILookup<UsbNode?, UsbNode> children)
    {
        return Describe(kind => kind == Usb4AdapterKind.DisplayPort ? Displays(router) : InUse(router, kind, isOutbound: false));

        int Displays(UsbNode node) => InUse(node, Usb4AdapterKind.DisplayPort, isOutbound: true) + children[node].Sum(Displays);

        static int InUse(UsbNode node, Usb4AdapterKind kind, bool isOutbound)
            => node.Usb4!.Adapters.Count(a => a.IsTunneled && a.Kind == kind && a.IsOutbound == isOutbound);
    }

    private static IReadOnlyList<Usb4Tunnel> Describe(Func<Usb4AdapterKind, int> countOf)
        => new[] { Usb4AdapterKind.Pcie, Usb4AdapterKind.Usb3, Usb4AdapterKind.DisplayPort }
            .Select(kind => (Kind: kind, Count: countOf(kind)))
            .Where(t => t.Count > 0)
            .Select(t => new Usb4Tunnel(t.Kind, t.Count == 1 ? Usb4Names.For(t.Kind) : $"{Usb4Names.For(t.Kind)} ×{t.Count}"))
            .ToList();
}

public sealed record Usb4Link(string Port, string Speed, IReadOnlyList<Usb4Tunnel> Tunnels, Usb4Card Device);
