using UsbInspector.Core.Models;
using UsbInspector.Core.Services;
using UsbInspector_App.ViewModels;
using static UsbInspector.Core.Models.UsbProtocol;

namespace UsbInspector.Core.Tests;

public class WiringMapTests
{
    [Fact]
    public void ARailRunsDownToItsLastPortAndNoFurther()
    {
        PortMap map = Map(Usb.Snapshot(
            Usb.Controller("A", Usb.Port(1, Usb2, typeC: true), Usb.Port(2, Usb2, typeC: true), Usb.Port(3, Usb2, typeC: true).SharedWith("B", 1)),
            Usb.Controller("B", Usb.Port(1, Usb3, typeC: true).SharedWith("A", 3), Usb.Port(2, Usb3, typeC: true))));

        Assert.Equal([true, true, false, false], map.Rows.Select(r => r.RailContinuesBelow[0]));
        Assert.Equal([true, true, true, false], map.Rows.Select(r => r.RailStartsAbove[0]));
        Assert.Equal([true, true, true, false], map.Rows.Select(r => r.RailContinuesBelow[1]));
    }

    [Fact]
    public void PortsThatAreNotSocketsAreCountedAndShownOnRequest()
    {
        UsbSnapshot snapshot = Usb.Snapshot(
            Usb.Controller("A", Usb.Port(1, Usb2, typeC: true), Usb.Port(2, Usb2), Usb.Port(3, Usb2, userConnectable: false)),
            Usb.Controller("B", Usb.Port(1, Usb3, userConnectable: false)));

        PortMap map = Map(snapshot);

        Assert.Equal("Windows sees 4 USB ports. This PC has 1 socket.", map.Headline);
        Assert.Equal("A", Assert.Single(map.Controllers).Tag); // B would be a rail to nowhere
        Assert.Contains("1 that firmware doesn't describe and 2 wired to nothing", map.ExtraPortsText);
        Assert.Equal(4, Map(snapshot, showAll: true).Rows.Count);
    }

    [Fact]
    public void ChoosingAControllerBringsOutOnlyItsWires()
    {
        PortMap map = Map(Usb.Snapshot(
            Usb.Controller("A", Usb.Port(1, Usb2, typeC: true)),
            Usb.Controller("B", Usb.Port(1, Usb3, typeC: true))));

        map.ApplySelection(map.Controllers[1].Selection);

        Assert.Equal([false, true], map.Rows.Select(r => r.IsEmphasized));
    }

    [Fact]
    public void AUsb4RouterThatCannotBePlacedIsMentioned()
    {
        UsbSnapshot snapshot = Usb.Snapshot(Usb.Controller("A", Usb.Port(1, Usb2, typeC: true), Usb.Port(2, Usb2, typeC: true)));
        snapshot.Usb4HostRouters.Add(Usb.Usb4Router("B"));

        PortMap map = Map(snapshot);

        Assert.True(map.HasUsb4Note);
        Assert.All(map.Rows, row => Assert.Equal("USB 2 + USB4?", row.Detail));
    }

    [Fact]
    public void TheUsb4PageDrawsLinksTunnelsAndChainedDevices()
    {
        Usb4Card router = Assert.Single(Usb4Card.Build(PhysicalTopologyBuilder.Build(Samples.Load(Samples.Laptop))));

        Assert.Equal(["Port 1, connected", "Port 3, empty"], router.Ports.Select(p => p.Text));
        Usb4Link dock = Assert.Single(router.Links);
        Assert.Equal(("Port 1", "40 Gbps, two lanes"), (dock.Port, dock.Speed));
        Assert.Equal(["PCIe", "USB 3", "DisplayPort ×2"], dock.Tunnels.Select(t => t.Text));
        Usb4Link enclosure = Assert.Single(dock.Device.Links);
        Assert.Equal(("Port 3", "Fabrikam USB4 NVMe Enclosure"), (enclosure.Port, enclosure.Device.Name));
        Assert.Equal(["PCIe"], enclosure.Tunnels.Select(t => t.Text));
    }

    [Fact]
    public void ADisplayOnTheSecondDockCrossesBothLinks()
    {
        UsbNode second = Usb.Usb4Device("Second dock", "1:3:0:0:0:0:0");
        second.Usb4!.Adapters.AddRange(
        [
            new() { Kind = Usb4AdapterKind.Pcie, IsTunneled = true },
            new() { Kind = Usb4AdapterKind.DisplayPort, IsOutbound = true, IsTunneled = true },
        ]);
        UsbNode first = Usb.Usb4Device("First dock", "1:0:0:0:0:0:0", null, second);
        first.Usb4!.Adapters.AddRange(
        [
            new() { Kind = Usb4AdapterKind.Pcie, IsTunneled = true },
            new() { Kind = Usb4AdapterKind.Pcie, IsOutbound = true, IsTunneled = true },
            new() { Kind = Usb4AdapterKind.Usb3 },
        ]);
        UsbSnapshot snapshot = Usb.Snapshot();
        snapshot.Usb4HostRouters.Add(Usb.Usb4Router("A", first));

        Usb4Link link = Assert.Single(Assert.Single(Usb4Card.Build(PhysicalTopologyBuilder.Build(snapshot))).Links);

        Assert.Equal(["PCIe", "DisplayPort"], link.Tunnels.Select(t => t.Text));
        Assert.Equal(["PCIe", "DisplayPort"], Assert.Single(link.Device.Links).Tunnels.Select(t => t.Text));
    }

    private static PortMap Map(UsbSnapshot snapshot, bool showAll = false)
    {
        PhysicalTopology topology = PhysicalTopologyBuilder.Build(snapshot);
        return new PortMap(topology, HealthAnalyzer.Analyze(snapshot, topology), showAll);
    }
}
