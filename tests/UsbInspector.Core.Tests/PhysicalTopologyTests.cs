using UsbInspector.Core.Models;
using UsbInspector.Core.Services;
using static UsbInspector.Core.Models.UsbProtocol;

namespace UsbInspector.Core.Tests;

public class PhysicalTopologyTests
{
    private const string Dock = "{7d0f2b1c-3b1e-4f7a-9a57-2f5b7c1d9e10}";

    [Fact]
    public void UsbCSocketIsJoinedAcrossTwoControllers()
    {
        PhysicalTopology topology = PhysicalTopologyBuilder.Build(Usb.Snapshot(
            Usb.Controller("A", Usb.Port(5, Usb2, typeC: true).SharedWith("B", 2)),
            Usb.Controller("B", Usb.Port(2, Usb3, typeC: true).SharedWith("A", 5))));

        PhysicalPort socket = Assert.Single(topology.Ports);
        Assert.Equal("USB-C port", socket.Name);
        Assert.Equal(PortRole.External, socket.Role);
        Assert.Equal(["A5", "B2"], Wires(socket));
    }

    [Fact]
    public void EqualPortNumbersAreNotEvidence()
    {
        PhysicalTopology topology = PhysicalTopologyBuilder.Build(Usb.Snapshot(
            Usb.Controller("A", Usb.Port(1, Usb2)),
            Usb.Controller("B", Usb.Port(1, Usb3))));

        Assert.Equal(2, topology.Ports.Count);
    }

    [Fact]
    public void OneHubSeenOnTwoPortsJoinsThemWhenFirmwareIsSilent()
    {
        PhysicalTopology topology = PhysicalTopologyBuilder.Build(Usb.Snapshot(Usb.Controller("A",
            Usb.Port(3, Usb2).PlugHub("Hub", UsbSpeed.High, Dock),
            Usb.Port(16, Usb3).PlugHub("Hub", UsbSpeed.Super, Dock))));

        PhysicalPort socket = Assert.Single(topology.Ports);
        Assert.Equal(PortEvidence.SameHub | PortEvidence.InUse, socket.Evidence);
        PhysicalDevice hub = Assert.Single(socket.Devices);
        Assert.Equal([UsbSpeed.Super, UsbSpeed.High], hub.Nodes.Select(n => n.Speed));
    }

    [Fact]
    public void BeingBuiltInToTheSamePcDoesNotMakeTwoHubsOne()
    {
        // Windows files every internal device under one container ID, so here it says nothing.
        PhysicalTopology topology = PhysicalTopologyBuilder.Build(Usb.Snapshot(Usb.Controller("A",
            Usb.Port(4, Usb2).PlugHub("Card reader", UsbSpeed.High, Usb.ThisPc),
            Usb.Port(15, Usb3).PlugHub("Camera hub", UsbSpeed.Super, Usb.ThisPc))));

        Assert.Equal(["Card reader", "Camera hub"], topology.WithRole(PortRole.BuiltIn).Select(p => Assert.Single(p.Devices).Name));
    }

    [Theory]
    [InlineData(false, false, PortRole.Unused)]
    [InlineData(false, true, PortRole.BuiltIn)]
    [InlineData(true, false, PortRole.Unconfirmed)]
    [InlineData(true, true, PortRole.External)]
    public void APortThatNothingElseVouchesForIsJudgedByItsFlagAndUse(bool isUserConnectable, bool isInUse, PortRole expected)
    {
        UsbNode port = Usb.Port(1, Usb2, isUserConnectable);
        if (isInUse)
        {
            port.Plug("Device", UsbSpeed.High);
        }

        Assert.Equal(expected, Assert.Single(PhysicalTopologyBuilder.Build(Usb.Snapshot(Usb.Controller("A", port))).Ports).Role);
    }

    [Fact]
    public void SocketKeepsItsIdentityWhenSomethingIsPluggedIn()
    {
        UsbNode usb3 = Usb.Port(11, Usb3).SharedWith("A", 1);
        UsbSnapshot snapshot = Usb.Snapshot(Usb.Controller("A", Usb.Port(1, Usb2).SharedWith("A", 11), usb3));
        string empty = Assert.Single(PhysicalTopologyBuilder.Build(snapshot).Ports).Id;

        usb3.Plug("Drive", UsbSpeed.Super);

        Assert.Equal(empty, Assert.Single(PhysicalTopologyBuilder.Build(snapshot).Ports).Id);
    }

    [Fact]
    public void ANameSavedForEitherLogicalPortNamesTheSocketWithoutRenumberingOthers()
    {
        UsbSnapshot snapshot = Usb.Snapshot(Usb.Controller("A",
            Usb.Port(1, Usb2).SharedWith("A", 11), Usb.Port(2, Usb2).SharedWith("A", 12),
            Usb.Port(11, Usb3).SharedWith("A", 1), Usb.Port(12, Usb3).SharedWith("A", 2)));
        string usb3Key = PhysicalTopologyBuilder.Build(snapshot).Ports[0].LogicalPorts[1].LabelKey!;

        PhysicalTopology named = PhysicalTopologyBuilder.Build(snapshot,
            new Dictionary<string, PortAssignment> { [usb3Key] = new(ChassisSide.Left, "Near the hinge") });

        Assert.Equal(["Near the hinge", "USB port 2"], named.Ports.Select(p => p.Name));
    }

    [Fact]
    public void ANamedSocketStaysOneSocketAfterTheHubThatRevealedItIsUnplugged()
    {
        UsbNode usb2 = Usb.Port(3, Usb2).PlugHub("Hub", UsbSpeed.High, Dock);
        UsbNode usb3 = Usb.Port(16, Usb3).PlugHub("Hub", UsbSpeed.Super, Dock);
        PhysicalPort revealed = Assert.Single(PhysicalTopologyBuilder.Build(Usb.Snapshot(Usb.Controller("A", usb2, usb3))).Ports);
        Dictionary<string, PortAssignment> names = SocketNames.Rename(new Dictionary<string, PortAssignment>(), revealed, ChassisSide.Left, "Front left");
        UsbSnapshot unplugged = Usb.Snapshot(Usb.Controller("A", Usb.Port(3, Usb2), Usb.Port(16, Usb3)));

        PhysicalPort socket = Assert.Single(PhysicalTopologyBuilder.Build(unplugged, names).Ports);
        Assert.Equal(("Front left", 2), (socket.Name, socket.LogicalPorts.Count));

        // Taking the name away takes the memory with it, so a wrong one can be undone.
        names = SocketNames.Rename(names, socket, ChassisSide.Unassigned, string.Empty);
        Assert.Equal(2, PhysicalTopologyBuilder.Build(unplugged, names).Ports.Count);
    }

    [Fact]
    public void TwoSocketsWithTheSameNameStayTwoSockets()
    {
        UsbSnapshot snapshot = Usb.Snapshot(Usb.Controller("A", Usb.Port(3, Usb2), Usb.Port(16, Usb3)));
        var names = new Dictionary<string, PortAssignment>();
        foreach (PhysicalPort port in PhysicalTopologyBuilder.Build(snapshot).Ports)
        {
            names = SocketNames.Rename(names, port, ChassisSide.Front, "Front");
        }

        Assert.Equal(2, PhysicalTopologyBuilder.Build(snapshot, names).Ports.Count);
    }

    [Fact]
    public void ADockShowsWhichSocketTheUsb4RouterServes()
    {
        UsbSnapshot snapshot = Usb.Snapshot(
            Usb.Controller("A",
                Usb.Port(5, Usb2, typeC: true).SharedWith("B", 2).PlugHub("Dock", UsbSpeed.High, Dock,
                    Usb.Port(4, Usb2, userConnectable: false).Plug("Dock network", UsbSpeed.High)),
                Usb.Port(6, Usb2, typeC: true).SharedWith("B", 3)),
            Usb.Controller("B",
                Usb.Port(2, Usb3, typeC: true).SharedWith("A", 5).PlugHub("Dock", UsbSpeed.SuperPlus, Dock),
                Usb.Port(3, Usb3, typeC: true).SharedWith("A", 6)));
        UsbNode chained = Usb.Usb4Device("NVMe enclosure", "3:1:0:0:0:0:0");
        snapshot.Usb4HostRouters.Add(Usb.Usb4Router("C", Usb.Usb4Device("Dock", "3:0:0:0:0:0:0", Dock, chained)));

        PhysicalTopology topology = PhysicalTopologyBuilder.Build(snapshot);

        Assert.Equal(["A5", "B2", "C3"], Wires(topology.Ports[0]));
        Assert.True(topology.Ports[0].Evidence.HasFlag(PortEvidence.Usb4SameDevice));
        Assert.Equal(3, Assert.Single(topology.Ports[0].Devices).Nodes.Count);
        Assert.Empty(topology.UnplacedUsb4Routers);

        // Devices behind the dock are placed relative to it, whichever bus they are on.
        Assert.Equal("USB4 port 1 of Dock on USB-C port 1", topology.DescribePlace(chained));
        Assert.Equal("Built in to Dock", topology.DescribePlace(snapshot.EnumerateAll().Single(n => n.Name == "Dock network")));

        // The router may have a second port, so the other socket is an open question rather than a "no".
        Assert.Equal(["A6", "B3"], Wires(topology.Ports[1]));
        Assert.True(topology.Ports[1].MayCarryUsb4);
    }

    [Theory]
    [InlineData(1, false)] // the dock is on the only one
    [InlineData(2, true)]
    public void KnowingHowManyUsb4PortsExistSettlesTheOtherSockets(int routerPorts, bool mayCarryUsb4)
    {
        UsbSnapshot snapshot = Usb.Snapshot(Usb.Controller("A",
            Usb.Port(1, Usb2, typeC: true).PlugHub("Dock", UsbSpeed.High, Dock),
            Usb.Port(2, Usb2, typeC: true)));
        UsbNode router = Usb.Usb4Router("B", Usb.Usb4Device("Dock", "1:0:0:0:0:0:0", Dock));
        router.Usb4!.Ports.AddRange(Enumerable.Range(0, routerPorts).Select(i => new Usb4PortInfo { IsDownstream = true, Lane0Adapter = 1 + (2 * i) }));
        snapshot.Usb4HostRouters.Add(router);

        Assert.Equal(mayCarryUsb4, PhysicalTopologyBuilder.Build(snapshot).Ports[1].MayCarryUsb4);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void AnIdleUsb4RouterIsPlacedOnlyWhenOneSocketCouldBeIts(int usbCSockets, bool isPlaced)
    {
        UsbSnapshot snapshot = Usb.Snapshot(Usb.Controller("A",
            Enumerable.Range(1, usbCSockets).Select(n => Usb.Port((uint)n, Usb2, typeC: true)).ToArray()));
        snapshot.Usb4HostRouters.Add(Usb.Usb4Router("B"));

        PhysicalTopology topology = PhysicalTopologyBuilder.Build(snapshot);

        Assert.Equal(isPlaced, topology.Ports[0].Supports(Usb4));
        Assert.Equal(!isPlaced, topology.UnplacedUsb4Routers.Count == 1);
    }

    [Theory]
    [InlineData(1, new[] { "A1", "B1" })]
    [InlineData(2, new[] { "B1" })] // it is in one of the two, but nothing shows which
    public void AUsb4DeviceWithNoUsbSideIsNotAnExtraSocket(int usbCSockets, string[] expected)
    {
        UsbSnapshot snapshot = Usb.Snapshot(Usb.Controller("A",
            Enumerable.Range(1, usbCSockets).Select(n => Usb.Port((uint)n, Usb2, typeC: true)).ToArray()));
        snapshot.Usb4HostRouters.Add(Usb.Usb4Router("B", Usb.Usb4Device("NVMe enclosure", "1:0:0:0:0:0:0")));

        PhysicalTopology topology = PhysicalTopologyBuilder.Build(snapshot);

        Assert.Equal(usbCSockets, topology.WithRole(PortRole.External).Count(p => !p.IsStandIn));
        Assert.Equal(expected, Wires(Assert.Single(topology.Ports, p => p.Devices.Count > 0)));
    }

    [Theory]
    [InlineData(1, 1)] // nowhere else for it to be, so it is the hub's other half
    [InlineData(2, 2)] // it could also be alone in the empty socket
    public void ADockWhoseHalvesDoNotMatchIsNotPutOnTheWrongSocket(int usbCSockets, int expectedDevices)
    {
        UsbNode[] ports = Enumerable.Range(1, usbCSockets).Select(n => Usb.Port((uint)n, Usb2, typeC: true)).ToArray();
        ports[0].PlugHub("Dock hub", UsbSpeed.High, Dock);
        UsbSnapshot snapshot = Usb.Snapshot(Usb.Controller("A", ports));
        snapshot.Usb4HostRouters.Add(Usb.Usb4Router("B", Usb.Usb4Device("Dock", "1:0:0:0:0:0:0", "{22222222-2222-2222-2222-222222222222}")));

        PhysicalTopology topology = PhysicalTopologyBuilder.Build(snapshot);

        Assert.Equal(expectedDevices, topology.AllDevices().Count());
        Assert.All(topology.Ports.Skip(1).Where(p => !p.IsStandIn), p => Assert.Empty(p.Devices));
    }

    [Theory]
    [InlineData(1, new[] { "A1 B1: Dock", "B3: Drive" })] // the drive is not part of the dock
    [InlineData(2, new[] { "A1 B1: Dock", "A2 B3: Drive" })]
    public void TheOrderUsb4DevicesAreListedInMakesNoDifference(int usbCSockets, string[] expected)
    {
        Assert.Equal(expected, Sockets(Usb.Usb4Device("Dock", "1:0:0:0:0:0:0", Dock), Usb.Usb4Device("Drive", "3:0:0:0:0:0:0")));
        Assert.Equal(expected, Sockets(Usb.Usb4Device("Drive", "3:0:0:0:0:0:0"), Usb.Usb4Device("Dock", "1:0:0:0:0:0:0", Dock)));

        IEnumerable<string> Sockets(params UsbNode[] connected)
        {
            UsbNode[] ports = Enumerable.Range(1, usbCSockets).Select(n => Usb.Port((uint)n, Usb2, typeC: true)).ToArray();
            ports[0].PlugHub("Dock", UsbSpeed.High, Dock);
            UsbSnapshot snapshot = Usb.Snapshot(Usb.Controller("A", ports));
            snapshot.Usb4HostRouters.Add(Usb.Usb4Router("B", connected));
            return PhysicalTopologyBuilder.Build(snapshot).Ports.Select(p => $"{string.Join(" ", Wires(p))}: {string.Join(", ", p.Devices.Select(d => d.Name))}");
        }
    }

    [Fact]
    public void ASocketThatTwoUsb4DevicesCouldBeInIsGivenToNeither()
    {
        UsbSnapshot snapshot = Usb.Snapshot(Usb.Controller("A", Usb.Port(1, Usb2, typeC: true)));
        snapshot.Usb4HostRouters.Add(Usb.Usb4Router("B", Usb.Usb4Device("Drive", "1:0:0:0:0:0:0"), Usb.Usb4Device("Graphics", "3:0:0:0:0:0:0")));

        PhysicalTopology topology = PhysicalTopologyBuilder.Build(snapshot);

        Assert.Equal(["Drive", "Graphics"], topology.Ports.Where(p => p.IsStandIn).SelectMany(p => p.Devices).Select(d => d.Name));
    }

    [Theory]
    [InlineData(new[] { @"PCI\D" }, new[] { "A1", "B1", "D" })]
    [InlineData(new[] { @"PCI\D", @"PCI\E" }, new[] { "A1", "B1" })] // tied to both routers, so it could be either
    public void APowerRelationPlacesAnIdleUsb4RouterUnlessAmbiguous(string[] related, string[] expected)
    {
        UsbSnapshot snapshot = Usb.Snapshot(
            Usb.Controller("A", Usb.Port(1, Usb2, typeC: true).SharedWith("B", 1), Usb.Port(2, Usb2, typeC: true).SharedWith("C", 1)),
            Usb.Controller("B", Usb.Port(1, Usb3, typeC: true).SharedWith("A", 1)),
            Usb.Controller("C", Usb.Port(1, Usb3, typeC: true).SharedWith("A", 2)));
        snapshot.HostControllers[1].Pnp!.RelatedDevices = related;
        snapshot.Usb4HostRouters.AddRange([Usb.Usb4Router("D"), Usb.Usb4Router("E")]);

        Assert.Equal(expected, Wires(PhysicalTopologyBuilder.Build(snapshot).Ports[0]));
    }

    private static IEnumerable<string> Wires(PhysicalPort port) => port.LogicalPorts.Select(p => $"{p.ControllerTag}{p.Number}");
}
