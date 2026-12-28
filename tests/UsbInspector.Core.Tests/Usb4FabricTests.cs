using UsbInspector.Core.Models;
using UsbInspector.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace UsbInspector.Core.Tests;

public class Usb4FabricTests
{
    private readonly ITestOutputHelper _output;

    public Usb4FabricTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void FormatTopologyIdJoinsSevenBytesWithColons()
    {
        Assert.Equal("0:0:0:0:0:0:0", Usb4Fabric.FormatTopologyId(new byte[7]));
        Assert.Equal("1:0:0:0:0:0:0", Usb4Fabric.FormatTopologyId(new byte[] { 1, 0, 0, 0, 0, 0, 0 }));
        Assert.Equal("", Usb4Fabric.FormatTopologyId(null));
        Assert.Equal("", Usb4Fabric.FormatTopologyId(Array.Empty<byte>()));
    }

    [Fact]
    public void ParentTopologyIdClearsDeepestNonZeroHop()
    {
        // Host router (all zero) has no parent.
        Assert.Null(Usb4Fabric.ParentTopologyId(new byte[7]));

        // A first-level device router's parent is the host router (all zero).
        byte[]? parent = Usb4Fabric.ParentTopologyId(new byte[] { 1, 0, 0, 0, 0, 0, 0 });
        Assert.NotNull(parent);
        Assert.All(parent!, b => Assert.Equal(0, b));

        // A second-level router nests under its first-level parent.
        byte[]? parent2 = Usb4Fabric.ParentTopologyId(new byte[] { 1, 3, 0, 0, 0, 0, 0 });
        Assert.Equal(new byte[] { 1, 0, 0, 0, 0, 0, 0 }, parent2);
    }

    [Theory]
    [InlineData(0x8, 0x1, false, 10, 2, 1)]
    [InlineData(0x4, 0x2, true, 40, 3, 2)]
    [InlineData(0x2, 0x2, true, 80, 4, 2)]
    public void ComputeBandwidthReadsTheOneHotSpeedField(byte speed, byte width, bool bonded, double gbps, int generation, int lanes)
        => Assert.Equal(new Usb4Fabric.LinkBandwidth(gbps, gbps, generation, lanes), Usb4Fabric.ComputeBandwidth(speed, width, bonded));

    [Theory]
    [InlineData(0x4, true)] // the PC's port sends on three lanes
    [InlineData(0x8, false)] // the same link seen from the device: it receives on three
    public void ComputeBandwidthKnowsWhichWayAnAsymmetricLinkIsWider(byte width, bool isDownstreamPort)
        => Assert.Equal(new Usb4Fabric.LinkBandwidth(120, 40, 4, 4), Usb4Fabric.ComputeBandwidth(0x2, width, true, isDownstreamPort));

    [Theory]
    [InlineData(0xC, 0x3, 40.0)] // Gen 2 and 3, one lane or two
    [InlineData(0xE, 0x3, 80.0)]
    [InlineData(0x8, 0x1, 10.0)]
    [InlineData(0x0, 0x0, null)]
    public void SupportedSpeedIsTheFastestTheMasksAllow(byte speeds, byte widths, double? expected)
        => Assert.Equal(expected, Usb4Fabric.SupportedGbps(speeds, widths));

    [Theory]
    [InlineData(0x40, "USB4 2.0")]
    [InlineData(0x10, "Thunderbolt 3")]
    public void VersionByteTellsUsb4FromThunderbolt(byte version, string expected)
        => Assert.Equal(expected, Usb4Fabric.DescribeVersion(version));

    [Fact]
    public void ComputeBandwidthIsUnknownWithoutALink()
        => Assert.Null(Usb4Fabric.ComputeBandwidth(0x0, 0x0, laneBonded: false));
    [Fact]
    public void RundownReaderIsGracefulWhenNotElevated()
    {
        var warnings = new List<string>();
        Usb4RundownData data = new Usb4RundownReader().Read(warnings, TimeSpan.FromSeconds(1));

        // In a non-elevated test host this returns empty with an admin warning; never throws.
        if (data.RequiresElevation)
        {
            Assert.False(data.HasData);
            Assert.Contains(warnings, w => w.Contains("administrator", StringComparison.OrdinalIgnoreCase));
        }

        Assert.NotNull(data);
        _output.WriteLine($"RequiresElevation={data.RequiresElevation}, events={data.Events.Count}");
    }

    [Fact]
    public void FabricEnricherMapsEventsOntoHostRouterAndBuildsDeviceRouter()
    {
        var host = new UsbNode
        {
            Kind = UsbNodeKind.Usb4HostRouter,
            Name = "USB4 Host Router",
            InstanceId = "ACPI\\NVDA8100\\2",
            Usb4 = new Usb4Info { IsHostRouter = true, IsUsb4Capable = true, HostRouterInstanceId = "ACPI\\NVDA8100\\2" },
        };

        var data = new Usb4RundownData();

        var hostInfo = new Usb4Event
        {
            EventName = "DeviceRouterInformation",
            DomainId = 0x202,
            TopologyId = new byte[7],
            DeviceInstancePath = "ACPI\\NVDA8100\\2",
        };
        hostInfo.Fields["DeviceInstancePath"] = "ACPI\\NVDA8100\\2";
        hostInfo.Fields["VendorId"] = "0x0955";
        hostInfo.Fields["ProductId"] = "0x1372";
        hostInfo.Fields["RouterUSB4Version"] = "32";
        data.Events.Add(hostInfo);

        var devInfo = new Usb4Event
        {
            EventName = "DeviceRouterInformation",
            DomainId = 0x202,
            TopologyId = new byte[] { 1, 0, 0, 0, 0, 0, 0 },
            DeviceInstancePath = "USB4\\VID_8087&PID_0B26",
        };
        devInfo.Fields["AsciiVendorName"] = "Microsoft";
        devInfo.Fields["AsciiModelName"] = "Surface Thunderbolt(TM) 4 Dock";
        devInfo.Fields["DeviceFirmwareVersion"] = "10241";
        data.Events.Add(devInfo);

        var port = new Usb4Event
        {
            EventName = "PortInformation",
            DomainId = 0x202,
            TopologyId = new byte[] { 1, 0, 0, 0, 0, 0, 0 },
        };
        port.Fields["IsDFP"] = "False";
        port.Fields["CurrentLinkSpeed"] = "4";
        port.Fields["NegotiatedLinkWidth"] = "2";
        port.Fields["LaneBonded"] = "True";
        data.Events.Add(port);

        new Usb4FabricEnricher().Enrich(new[] { host }, data);

        Assert.Equal((uint)0x202, host.Usb4!.DomainId);
        Assert.Equal("0:0:0:0:0:0:0", host.Usb4.TopologyId);
        Assert.Equal((ushort)0x0955, host.Usb4.SiliconVendorId);
        Assert.Equal("USB4 1.0", host.Usb4.Usb4Version);

        UsbNode? deviceRouter = host.Children.FirstOrDefault(c => c.Kind == UsbNodeKind.Usb4DeviceRouter);
        Assert.NotNull(deviceRouter);
        Assert.Equal("Microsoft", deviceRouter!.Usb4!.AsciiVendorName);
        Assert.Equal("Surface Thunderbolt(TM) 4 Dock", deviceRouter.Usb4.AsciiModelName);
        Assert.Equal("0x2801", deviceRouter.Usb4.FirmwareVersion);
        Assert.Equal(40, deviceRouter.Usb4.CurrentBandwidthDownGbps);
        Assert.Equal(3, deviceRouter.Usb4.LinkGeneration);
        Assert.True(deviceRouter.Usb4.LanesBonded);
    }

    [Fact]
    public void FabricEnricherFlagsElevationRequirement()
    {
        var host = new UsbNode
        {
            Kind = UsbNodeKind.Usb4HostRouter,
            Name = "USB4 Host Router",
            Usb4 = new Usb4Info { IsHostRouter = true },
        };
        var data = new Usb4RundownData { RequiresElevation = true };

        new Usb4FabricEnricher().Enrich(new[] { host }, data);

        Assert.True(host.Usb4!.FabricDetailRequiresElevation);
        Assert.Empty(host.Children);
    }

    [Fact]
    public void EachHostRouterGetsItsOwnDomain()
    {
        UsbNode first = Usb.Usb4Router("FIRST");
        UsbNode second = Usb.Usb4Router("SECOND");
        UsbNode silent = Usb.Usb4Router("SILENT");
        second.Children[0].InstanceId = @"USB4\ROOT\2";
        first.Children[0].InstanceId = @"USB4\ROOT\1";
        var data = new Usb4RundownData();
        data.Events.Add(new() { EventName = "DeviceRouterInformation", DomainId = 0x2, TopologyId = new byte[7], DeviceInstancePath = @"USB4\ROOT\2" });
        data.Events.Add(new() { EventName = "DeviceRouterInformation", DomainId = 0x1, TopologyId = new byte[7], DeviceInstancePath = @"USB4\ROOT\1" });

        new Usb4FabricEnricher().Enrich([first, second, silent], data);

        Assert.Equal([0x1u, 0x2u, null], new[] { first, second, silent }.Select(r => r.Usb4!.DomainId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EventsAboutAWholeDomainDoNotHideItsPorts(bool domainEventsFirst)
    {
        // These carry a domain ID but no topology ID, and may come before or after the root router's own events.
        Usb4Event hostInfo = new() { EventName = "HostRouterInformationPci", DomainId = 0x7, DeviceInstancePath = @"PCI\HOST" };
        hostInfo.Fields["RevisionId"] = "4";
        Usb4Event[] aboutDomain = [hostInfo, new() { EventName = "DomainSleepInformation", DomainId = 0x7 }];
        Usb4Event port = new() { EventName = "PortInformation", DomainId = 0x7, TopologyId = new byte[7] };
        port.Fields["IsDFP"] = "True";
        port.Fields["Lane0AdapterNumber"] = "1";
        var data = new Usb4RundownData();
        data.Events.AddRange(domainEventsFirst ? [.. aboutDomain, port] : [port, .. aboutDomain]);
        UsbNode host = Usb.Usb4Router("HOST");

        // A second router proves the domain is matched by name rather than by being the only candidate.
        new Usb4FabricEnricher().Enrich([Usb.Usb4Router("OTHER"), host], data);

        Assert.Equal((0x7u, 4u), (host.Usb4!.DomainId, host.Usb4.SiliconRevision));
        Assert.Equal(1, Assert.Single(host.Usb4.Ports).Lane0Adapter);
    }

    [Fact]
    public void ExportIncludesPhysicalPorts()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(SnapshotExporter.ToJson(new UsbSnapshot()));
        Assert.True(doc.RootElement.TryGetProperty("PhysicalPorts", out _));
    }
}
