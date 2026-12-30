using UsbInspector.Core.Models;
using UsbInspector.Core.Services;
using static UsbInspector.Core.Models.UsbProtocol;

namespace UsbInspector.Core.Tests;

public class DeviceChangeTests
{
    private const string Dock = "{7d0f2b1c-3b1e-4f7a-9a57-2f5b7c1d9e10}";

    [Fact]
    public void UnpluggingADockIsOneChange()
    {
        UsbNode dock = Usb.Port(1, Usb2).PlugHub("Dock", UsbSpeed.High, Dock,
            Usb.Port(1, Usb2).Plug("Mouse", UsbSpeed.Full), Usb.Port(2, Usb2).Plug("Keyboard", UsbSpeed.Full));

        DeviceChange change = Assert.Single(Compare([dock], [Usb.Port(1, Usb2)]));

        Assert.Equal((DeviceChangeKind.Disconnected, "Dock", "USB port, with 2 devices"), (change.Kind, change.Device.Name, change.Detail));
    }

    [Fact]
    public void ANewDeviceOnAConnectedDockIsReportedOnItsOwn()
    {
        UsbNode before = Usb.Port(1, Usb2).PlugHub("Dock", UsbSpeed.High, Dock, Usb.Port(1, Usb2));
        UsbNode after = Usb.Port(1, Usb2).PlugHub("Dock", UsbSpeed.High, Dock, Usb.Port(1, Usb2).Plug("Mouse", UsbSpeed.Full));

        DeviceChange change = Assert.Single(Compare([before], [after]));

        Assert.Equal((DeviceChangeKind.Connected, "Mouse", "Port 1 of Dock on USB port, 12 Mbps"), (change.Kind, change.Device.Name, change.Detail));
    }

    [Fact]
    public void MovingADeviceIsNotTwoChanges()
    {
        DeviceChange change = Assert.Single(Compare(
            [Usb.Port(1, Usb2).Plug("Drive", UsbSpeed.High), Usb.Port(2, Usb2).Plug("Mouse", UsbSpeed.Full)],
            [Usb.Port(2, Usb2).Plug("Mouse", UsbSpeed.Full), Usb.Port(3, Usb2).Plug("Drive", UsbSpeed.High)]));

        Assert.Equal((DeviceChangeKind.Moved, "Drive"), (change.Kind, change.Device.Name));
    }

    [Fact]
    public void AHubFallingBackToUsb2DoesNotMoveTheDevicesOnIt()
    {
        UsbNode[] Ports(bool hasUsb3)
        {
            UsbNode usb2 = Usb.Port(1, Usb2).SharedWith("A", 11).PlugHub("Dock", UsbSpeed.High, Dock,
                Usb.Port(1, Usb2).SharedWithHub("Dock", UsbSpeed.Super, 1).Plug("Mouse", UsbSpeed.Full));
            UsbNode usb3 = Usb.Port(11, Usb3).SharedWith("A", 1);
            return [usb2, hasUsb3 ? usb3.PlugHub("Dock", UsbSpeed.Super, Dock, Usb.Port(1, Usb3).SharedWithHub("Dock", UsbSpeed.High, 1)) : usb3];
        }

        DeviceChange change = Assert.Single(Compare(Ports(hasUsb3: true), Ports(hasUsb3: false)));

        Assert.Equal((DeviceChangeKind.SpeedChanged, "Dock", "5 Gbps → 480 Mbps"), (change.Kind, change.Device.Name, change.Detail));
    }

    [Fact]
    public void LearningMoreAboutAUsb4DevicesSocketIsNotAMove()
    {
        PhysicalTopology Build(bool hasPhone)
        {
            UsbNode second = Usb.Port(2, Usb2, typeC: true);
            UsbSnapshot snapshot = Usb.Snapshot(Usb.Controller("A",
                Usb.Port(1, Usb2, typeC: true), hasPhone ? second.Plug("Phone", UsbSpeed.High) : second));
            snapshot.Usb4HostRouters.Add(Usb.Usb4Router("B", Usb.Usb4Device("SSD", "1:0:0:0:0:0:0")));
            return PhysicalTopologyBuilder.Build(snapshot);
        }

        // With the phone gone, the drive could be in either socket, so the map stops claiming to know.
        DeviceChange change = Assert.Single(SnapshotDiff.Compare(Build(hasPhone: true), Build(hasPhone: false)));

        Assert.Equal((DeviceChangeKind.Disconnected, "Phone"), (change.Kind, change.Device.Name));
    }

    [Fact]
    public void ADockThatDropsOffAndComesBackIsOneChange()
    {
        static UsbNode[] Ports() => [Usb.Port(1, Usb2).PlugHub("Dock", UsbSpeed.High, Dock, Usb.Port(1, Usb2).Plug("Mouse", UsbSpeed.Full))];
        UsbDeviceEvent[] gone = [Usb.Event("Mouse", UsbSpeed.Full, arrived: false), Usb.Event("Dock", UsbSpeed.High, arrived: false)];
        UsbDeviceEvent[] back = [Usb.Event("Dock", UsbSpeed.High, arrived: true), Usb.Event("Mouse", UsbSpeed.Full, arrived: true)];

        DeviceChange change = Assert.Single(Compare(Ports(), Ports(), [.. gone, .. back]));

        Assert.Equal((DeviceChangeKind.Reconnected, "Dock", "USB port, 480 Mbps, with 1 device"), (change.Kind, change.Device.Name, change.Detail));
        Assert.Empty(Compare(Ports(), Ports(), back)); // it was only slow to report that it is ready
    }

    [Theory]
    [InlineData(0x6001)]
    [InlineData(0x6010, DeviceChangeKind.Disconnected, DeviceChangeKind.Connected)] // something else, plugged in faster than a scan
    public void ADeviceIsStillTheSameOnceWindowsHasInstalledIt(int productBefore, params DeviceChangeKind[] expected)
    {
        static UsbNode Adapter(int product, string? instanceId)
        {
            UsbNode port = Usb.Port(1, Usb2).Plug("Serial adapter", UsbSpeed.Full);
            port.InstanceId = instanceId;
            port.DeviceDescriptor = new UsbDeviceDescriptorInfo { IdVendor = 0x0403, IdProduct = (ushort)product };
            return port;
        }

        UsbNode installing = Adapter(productBefore, instanceId: null), installed = Adapter(0x6001, @"USB\VID_0403&PID_6001\A1");

        Assert.Equal([DeviceChangeKind.Connected], Compare([Usb.Port(1, Usb2)], [installing]).Select(c => c.Kind));
        Assert.Equal(expected, Compare([installing], [installed]).Select(c => c.Kind));
    }

    [Fact]
    public void AUsb4DeviceIsDescribedByItsLinkRatherThanByTheUsb3InsideIt()
    {
        static PhysicalTopology Build(params UsbNode[] connected)
        {
            UsbSnapshot snapshot = Usb.Snapshot(Usb.Controller("A", Usb.Port(1, Usb2, typeC: true)));
            snapshot.Usb4HostRouters.Add(Usb.Usb4Router("B", connected));
            return PhysicalTopologyBuilder.Build(snapshot);
        }

        UsbNode ssd = Usb.Usb4Device("SSD", "1:0:0:0:0:0:0");
        ssd.Speed = UsbSpeed.SuperPlus;
        ssd.Usb4!.CurrentBandwidthDownGbps = 40;

        Assert.EndsWith("40 Gbps", Assert.Single(SnapshotDiff.Compare(Build(), Build(ssd))).Detail);
    }

    [Theory]
    [InlineData(20, 3)]
    [InlineData(45, null)] // the first arrival is over a minute old by the third
    public void OnlyRapidReconnectsLookLikeAFault(int secondsApart, int? expected)
    {
        var tracker = new ConnectionStabilityTracker();
        int? result = null;
        for (int i = 0; i < 3; i++)
        {
            DateTimeOffset time = DateTimeOffset.UnixEpoch.AddSeconds(i * secondsApart);
            result = tracker.Record(Arrival(time, "{a5dcbf10-6530-11d2-901f-00c04fb951ed}"));

            // One plug raises an arrival for each interface the device offers; those are not reconnects.
            Assert.Null(tracker.Record(Arrival(time, "{4d1e55b2-f16f-11cf-88cb-001111000030}")));
        }

        Assert.Equal(expected, result);

        static UsbDeviceEvent Arrival(DateTimeOffset time, string interfaceClass)
            => new() { Kind = UsbDeviceEventKind.InterfaceArrived, TimestampUtc = time, Subject = $@"\\?\USB#VID_0781&PID_5581#4C53#{interfaceClass}" };
    }

    [Theory]
    [InlineData(@"USB\VID_0000&PID_0002\5&1", 3)]
    [InlineData(@"USB\VID_0781&PID_5581\4C53", null)] // its interface is what counts, so this would count it twice
    public void ADeviceThatWindowsCannotIdentifyCountsToo(string instanceId, int? expected)
    {
        var tracker = new ConnectionStabilityTracker();
        int? result = null;
        for (int i = 0; i < 3; i++)
        {
            result = tracker.Record(new UsbDeviceEvent
            {
                Kind = UsbDeviceEventKind.DeviceFound, Subject = instanceId, TimestampUtc = DateTimeOffset.UnixEpoch.AddSeconds(i),
            });
        }

        Assert.Equal(expected, result);
    }

    [Fact]
    public void ADeviceIsUnstableUntilItHasStayedPutForAMinute()
    {
        var tracker = new ConnectionStabilityTracker();
        DateTimeOffset start = DateTimeOffset.UnixEpoch;
        Assert.False(tracker.IsUnstable("drive", start));
        foreach (int second in new[] { 0, 10, 20, 75 }) // by 75 only one other arrival is left, but it hasn't been quiet
        {
            tracker.Record("drive", start.AddSeconds(second));
        }

        Assert.True(tracker.IsUnstable("drive", start.AddSeconds(135)));
        Assert.False(tracker.IsUnstable("drive", start.AddSeconds(136)));
    }

    private static IReadOnlyList<DeviceChange> Compare(UsbNode[] before, UsbNode[] after, UsbDeviceEvent[]? events = null) => SnapshotDiff.Compare(
        PhysicalTopologyBuilder.Build(Usb.Snapshot(Usb.Controller("A", before))),
        PhysicalTopologyBuilder.Build(Usb.Snapshot(Usb.Controller("A", after))), events);
}
