using UsbInspector.Core.Models;
using UsbInspector.Core.Services;
using Xunit;

namespace UsbInspector.Core.Tests;

/// <summary>
/// Tests for how devices are described to people: their type, their name, the PC's power state and the
/// plain-text report.
/// </summary>
public class UsabilityTests
{
    private static UsbNode DeviceWithDeviceClass(byte cls, byte sub = 0, byte proto = 0, string name = "Test device") =>
        new()
        {
            Kind = UsbNodeKind.Device,
            Name = name,
            DeviceDescriptor = new UsbDeviceDescriptorInfo
            {
                DeviceClass = cls,
                DeviceSubClass = sub,
                DeviceProtocol = proto,
            },
        };

    private static UsbNode CompositeWithInterface(byte cls, byte sub = 0, byte proto = 0)
    {
        var node = new UsbNode
        {
            Kind = UsbNodeKind.Device,
            Name = "Composite device",
            DeviceDescriptor = new UsbDeviceDescriptorInfo { DeviceClass = 0x00 },
        };
        var config = new UsbConfigurationDescriptorInfo();
        config.Interfaces.Add(new UsbInterfaceDescriptorInfo
        {
            InterfaceClass = cls,
            InterfaceSubClass = sub,
            InterfaceProtocol = proto,
        });
        node.Configurations.Add(config);
        return node;
    }

    [Theory]
    [InlineData(0x03, 0x01, UsbDeviceCategory.Keyboard)]
    [InlineData(0x03, 0x02, UsbDeviceCategory.Mouse)]
    [InlineData(0x03, 0x00, UsbDeviceCategory.InputDevice)]
    [InlineData(0x08, 0x00, UsbDeviceCategory.Storage)]
    [InlineData(0x0E, 0x00, UsbDeviceCategory.Camera)]
    [InlineData(0x01, 0x00, UsbDeviceCategory.Audio)]
    [InlineData(0x07, 0x00, UsbDeviceCategory.Printer)]
    [InlineData(0x09, 0x00, UsbDeviceCategory.Hub)]
    [InlineData(0xE0, 0x00, UsbDeviceCategory.Wireless)]
    public void ClassifyMapsDeviceClassProtocolToCategory(byte cls, byte proto, UsbDeviceCategory expected)
    {
        UsbNode node = DeviceWithDeviceClass(cls, proto: proto);
        Assert.Equal(expected, UsbDeviceClassifier.Classify(node));
    }

    [Fact]
    public void ClassifyUsesNodeKindForControllersHubsAndRouters()
    {
        Assert.Equal(UsbDeviceCategory.HostController,
            UsbDeviceClassifier.Classify(new UsbNode { Kind = UsbNodeKind.HostController }));
        Assert.Equal(UsbDeviceCategory.Hub,
            UsbDeviceClassifier.Classify(new UsbNode { Kind = UsbNodeKind.RootHub }));
        Assert.Equal(UsbDeviceCategory.Usb4Router,
            UsbDeviceClassifier.Classify(new UsbNode { Kind = UsbNodeKind.Usb4HostRouter }));
    }

    [Fact]
    public void ClassifyFallsBackToInterfaceClassForComposite()
    {
        Assert.Equal(UsbDeviceCategory.Storage, UsbDeviceClassifier.Classify(CompositeWithInterface(0x08)));
        Assert.Equal(UsbDeviceCategory.Keyboard, UsbDeviceClassifier.Classify(CompositeWithInterface(0x03, proto: 0x01)));
    }

    [Fact]
    public void ClassifyUnknownIsGeneric()
    {
        Assert.Equal(UsbDeviceCategory.Generic, UsbDeviceClassifier.Classify(DeviceWithDeviceClass(0xFF)));
    }

    [Fact]
    public void FriendlyTypeReturnsPlainLabels()
    {
        Assert.Equal("Keyboard", UsbDeviceClassifier.FriendlyType(UsbDeviceCategory.Keyboard));
        Assert.Equal("Storage drive", UsbDeviceClassifier.FriendlyType(UsbDeviceCategory.Storage));
        Assert.Equal("USB device", UsbDeviceClassifier.FriendlyType(UsbDeviceCategory.Generic));
    }

    [Theory]
    [InlineData("Net", UsbDeviceCategory.Network)]
    [InlineData("Ports", UsbDeviceCategory.SerialPort)]
    [InlineData("Biometric", UsbDeviceCategory.Fingerprint)]
    public void VendorSpecificDevicesAreClassifiedByTheirDriver(string windowsClass, UsbDeviceCategory expected)
    {
        UsbNode node = DeviceWithDeviceClass(0xFF);
        node.Pnp = new PnpDeviceProperties { Class = windowsClass };
        Assert.Equal(expected, UsbDeviceClassifier.Classify(node));
    }

    [Theory]
    [InlineData("SanDisk", "Ultra", "SanDisk Ultra")]
    [InlineData("Logitech, Inc.", "Logitech G Pro", "Logitech G Pro")]
    [InlineData("Generic", "USB3.1 Hub", "USB3.1 Hub")]
    [InlineData("SanDisk", " ", null)]
    public void NamesCombineMakerAndProductWithoutRepeating(string maker, string product, string? expected)
        => Assert.Equal(expected, UsbDeviceNames.Compose(maker, product));

    [Theory]
    [InlineData(true, 40, "Charging at 40 W")]
    [InlineData(true, -5, "Plugged in, but still using 5 W from the battery")]
    [InlineData(false, -7, "On battery, using 7 W")]
    public void DrainingTheBatteryIsNotCalledCharging(bool isPluggedIn, double watts, string expected)
        => Assert.Equal(expected, new PowerDeliveryInfo { BatteryPresent = true, IsPluggedIn = isPluggedIn, ChargeRateWatts = watts }.Describe());

    [Fact]
    public void SnapshotReportListsWhatIsOnEachSocket()
    {
        UsbNode port = Usb.Port(1, UsbProtocol.Usb2, typeC: true).Plug("Flash drive", UsbSpeed.High);
        port.DeviceDescriptor = new UsbDeviceDescriptorInfo { DeviceClass = 0x08 };

        string report = SnapshotReport.Build(Usb.Snapshot(Usb.Controller("xHCI controller", port)));

        Assert.Contains("USB-C port  (USB 2: controller A port 1)", report);
        Assert.Contains("Flash drive: Storage drive, 480 Mbps", report);
        Assert.Contains("A  xHCI controller", report);
    }

    [Fact]
    public void SnapshotReportDoesNotThrowOnEmptySnapshot()
    {
        string report = SnapshotReport.Build(new UsbSnapshot());
        Assert.Contains("NOTHING TO FIX", report);
    }
}
