using UsbInspector.Core.Models;
using UsbInspector.Core.Services;
using static UsbInspector.Core.Models.UsbProtocol;

namespace UsbInspector.Core.Tests;

public class HealthAnalyzerTests
{
    [Fact]
    public void ASlowDriveInAUsb3SocketPointsAtTheCable()
    {
        Finding finding = Assert.Single(Findings(Usb.Controller("A",
            SlowDrive(Usb.Port(1, Usb2).SharedWith("A", 11)), Usb.Port(11, Usb3).SharedWith("A", 1))));

        Assert.Equal(FindingSeverity.Warning, finding.Severity);
        Assert.Contains("the cable or an adapter is the likely cause", finding.Explanation);
    }

    [Fact]
    public void ASlowDriveInAUsb2SocketIsSentToAFreeUsb3Socket()
    {
        Finding finding = Assert.Single(Findings(Usb.Controller("A",
            Usb.Port(1, Usb2).SharedWith("A", 11), SlowDrive(Usb.Port(5, Usb2)), Usb.Port(11, Usb3).SharedWith("A", 1))));

        Assert.Contains("only has a USB 2 connection", finding.Explanation);
        Assert.Contains("Move it to USB port 1", finding.NextStep);
    }

    [Fact]
    public void ASlowHubIsBlamedForTheDrivesBehindIt()
    {
        Finding finding = Assert.Single(Findings(Usb.Controller("A",
            Usb.Port(1, Usb2).PlugHub("Old hub", UsbSpeed.High, "{11111111-1111-1111-1111-111111111111}", SlowDrive(Usb.Port(2, Usb2))))));

        Assert.Contains("plugged into Old hub, which is itself connected at USB 2 speed", finding.Explanation);
    }

    [Fact]
    public void AUsb3HubIsJudgedByItsFasterHalf()
    {
        const string container = "{11111111-1111-1111-1111-111111111111}";
        UsbNode usb2Half = Usb.Port(1, Usb2).SharedWith("A", 11).PlugHub("Hub", UsbSpeed.High, container);
        usb2Half.CapableSpeed = UsbSpeed.Super;

        Assert.Empty(Findings(Usb.Controller("A", usb2Half,
            Usb.Port(11, Usb3).SharedWith("A", 1).PlugHub("Hub", UsbSpeed.Super, container))));
    }

    [Fact]
    public void BandwidthAdviceNamesASocketOnAnotherController()
    {
        UsbNode starved = Usb.Port(1, Usb2);
        starved.Power!.ConnectionStatus = UsbPortConnectionStatus.DeviceNotEnoughBandwidth;

        Finding finding = Assert.Single(Findings(
            Usb.Controller("A", starved, Usb.Port(2, Usb2).SharedWith("A", 12), Usb.Port(12, Usb3).SharedWith("A", 2)),
            Usb.Controller("B", Usb.Port(3, Usb2).SharedWith("B", 13), Usb.Port(13, Usb3).SharedWith("B", 3))));

        // USB port 2 is free too, but it is on the controller that has run out.
        Assert.Contains("Move one of those devices to USB port 3", finding.NextStep);
    }

    [Fact]
    public void NobodyIsToldToMoveOrUnplugWhatIsBuiltIn()
    {
        UsbNode camera = SlowDrive(Usb.Port(1, Usb2, userConnectable: false));
        camera.Pnp!.ProblemCode = 43;
        UsbNode network = SlowDrive(Usb.Port(4, Usb2, userConnectable: false));
        network.Name = "Dock network";
        network.Pnp!.ProblemCode = 43;

        List<Finding> findings = Findings(Usb.Controller("A", camera,
            Usb.Port(2, Usb2, typeC: true).PlugHub("Dock", UsbSpeed.High, "{11111111-1111-1111-1111-111111111111}", network)));

        // Only the faults are left: how a built-in part is wired isn't something anyone can fix.
        Assert.Equal(["Dock network isn't working", "Drive isn't working"], findings.Select(f => f.Title));
        Assert.StartsWith("Unplug Dock,", findings[0].NextStep);
        Assert.StartsWith("Shut the PC down completely", findings[1].NextStep);
    }

    [Theory]
    [InlineData(20, 20, true)]
    [InlineData(40, 40, false)]
    [InlineData(60, 20, false)] // one direction has borrowed a lane from the other
    public void AUsb4LinkSlowerThanBothItsEndsPointsAtTheCable(double down, double up, bool isSlow)
    {
        UsbNode dock = Usb.Usb4Device("Dock", "1:0:0:0:0:0:0");
        dock.Usb4!.Ports.Add(new Usb4PortInfo { DownGbps = down, UpGbps = up, SupportedGbps = 80 });
        UsbNode router = Usb.Usb4Router("B", dock);
        router.Usb4!.Ports.Add(new Usb4PortInfo { IsDownstream = true, ConnectedTopologyId = "1:0:0:0:0:0:0", SupportedGbps = 40 });
        UsbSnapshot snapshot = Usb.Snapshot(Usb.Controller("A", Usb.Port(1, Usb2, typeC: true)));
        snapshot.Usb4HostRouters.Add(router);

        List<Finding> findings = HealthAnalyzer.Analyze(snapshot, PhysicalTopologyBuilder.Build(snapshot)).Findings;

        Assert.Equal(isSlow ? ["Dock is linked at 20 Gbps"] : [], findings.Select(f => f.Title));
        Assert.All(findings, f => Assert.Contains("both support 40 Gbps, so the cable is the likely cause", f.Explanation));
    }

    [Theory]
    [InlineData("Tried, but failed", "Tried, but failed", 1)]
    [InlineData("Tried, but failed", UsbAltModeInfo.Working, 0)] // a dock offers several modes and only needs one
    [InlineData(null, null, 0)] // saved by a version that didn't record how they went
    public void AnAccessoryIsOnlyFlaggedWhenNoneOfItsModesStarted(string? firstModeState, string? secondModeState, int expected)
    {
        UsbNode adapter = Usb.Port(1, Usb2).Plug("Adapter", UsbSpeed.Full);
        adapter.UsbC = new UsbCInfo();
        adapter.UsbC.AlternateModes.AddRange(
            [new() { Name = "Thunderbolt 3", State = firstModeState }, new() { Name = "DisplayPort", State = secondModeState }]);

        Assert.Equal(expected, Findings(Usb.Controller("A", adapter)).Count);
    }

    private static UsbNode SlowDrive(UsbNode port)
    {
        port.Plug("Drive", UsbSpeed.High).CapableSpeed = UsbSpeed.Super;
        return port;
    }

    private static List<Finding> Findings(params UsbNode[] controllers)
    {
        UsbSnapshot snapshot = Usb.Snapshot(controllers);
        return HealthAnalyzer.Analyze(snapshot, PhysicalTopologyBuilder.Build(snapshot)).Findings;
    }
}
