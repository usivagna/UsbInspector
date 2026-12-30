using UsbInspector.Core.Models;
using UsbInspector.Core.Services;
using UsbInspector_App.ViewModels;
using static UsbInspector.Core.Models.UsbProtocol;

namespace UsbInspector.Core.Tests;

public class InspectorTests
{
    private const string HubContainer = "{7d0f2b1c-3b1e-4f7a-9a57-2f5b7c1d9e10}";

    [Theory]
    [InlineData(null, "Not reported")]
    [InlineData(true, "On (read-only)")]
    [InlineData(false, "Off")]
    public void WriteProtectionIsNeverGuessed(bool? readOnly, string expected)
    {
        DetailRow[] rows = StorageRows(new UsbStorageInfo { IsReadOnly = readOnly });

        Assert.Equal(expected, Assert.Single(rows, r => r.Label == "Write protection").Value);
        Assert.Equal("Not reported", Assert.Single(rows, r => r.Label == "Capacity").Value);
        Assert.Equal("Not reported", Assert.Single(rows, r => r.Label == "Serial number").Value);
    }

    [Fact]
    public void EveryDiskAndVolumeIsShownSeparately()
    {
        var first = new UsbStorageInfo { DeviceId = "disk1", SerialNumber = "ONE", CapacityBytes = 1_073_741_824 };
        first.Volumes.Add(new UsbVolumeInfo { DriveLetter = "E:", FileSystem = "exFAT" });
        first.Volumes.Add(new UsbVolumeInfo { DriveLetter = "F:", FileSystem = "NTFS" });
        var second = new UsbStorageInfo { DeviceId = "disk2", SerialNumber = "TWO" };
        second.Volumes.Add(new UsbVolumeInfo());

        DetailRow[] rows = StorageRows(first, second);

        Assert.Equal(["disk1", "disk2"], rows.Where(r => r.Label == "Disk").Select(r => r.Value));
        Assert.Contains("exFAT", Assert.Single(rows, r => r.Label == "E:").Value);
        Assert.Contains("NTFS", Assert.Single(rows, r => r.Label == "F:").Value);
        Assert.Contains("unknown file system", Assert.Single(rows, r => r.Label == "No drive letter").Value);
    }

    [Fact]
    public void ASelectedHubStaysSelectedWhenItFallsBackToUsb2()
    {
        UsbSnapshot both = HubSnapshot(hasUsb2: true, hasUsb3: true);
        UsbSnapshot usb2Only = HubSnapshot(hasUsb2: true, hasUsb3: false);
        PhysicalPort socket = PhysicalTopologyBuilder.Build(both).Ports[0];
        Selection selected = Selection.For(socket.Devices[0]);

        Assert.Equal("Hub", Inspect(selected, usb2Only)?.Title);
        PhysicalPort socketAfter = PhysicalTopologyBuilder.Build(usb2Only).Ports[0];
        Assert.Equal(Selection.For(socketAfter.Devices[0]), selected.UpdatedFor(PhysicalTopologyBuilder.Build(usb2Only)));

        Assert.Null(Inspect(selected, HubSnapshot(hasUsb2: false, hasUsb3: false)));

        static UsbSnapshot HubSnapshot(bool hasUsb2, bool hasUsb3)
        {
            UsbNode usb2 = Usb.Port(1, Usb2).SharedWith("A", 11);
            UsbNode usb3 = Usb.Port(11, Usb3).SharedWith("A", 1);
            return Usb.Snapshot(Usb.Controller("A",
                hasUsb2 ? usb2.PlugHub("Hub", UsbSpeed.High, HubContainer) : usb2,
                hasUsb3 ? usb3.PlugHub("Hub", UsbSpeed.Super, HubContainer) : usb3));
        }
    }

    [Fact]
    public void ASelectedDeviceStaysSelectedOnceWindowsHasInstalledIt()
    {
        UsbNode installing = Usb.Port(1, Usb2).Plug("Drive", UsbSpeed.High), installed = Usb.Port(1, Usb2).Plug("Drive", UsbSpeed.High);
        installing.InstanceId = null;
        static PhysicalTopology Build(UsbNode port) => PhysicalTopologyBuilder.Build(Usb.Snapshot(Usb.Controller("A", port)));

        Selection selected = Selection.For(Build(installing).Ports[0].Devices[0]);

        Assert.Equal(new Selection(SelectionKind.Device, installed.InstanceId!), selected.UpdatedFor(Build(installed)));
        Assert.Null(selected.FindIn(Build(Usb.Port(1, Usb2))));
    }

    [Fact]
    public void ASelectedSocketStaysSelectedWhenAHubRevealsItsOtherPort()
    {
        UsbSnapshot empty = Usb.Snapshot(Usb.Controller("A", Usb.Port(3, Usb2), Usb.Port(16, Usb3)));
        UsbSnapshot withHub = Usb.Snapshot(Usb.Controller("A",
            Usb.Port(3, Usb2).PlugHub("Hub", UsbSpeed.High, HubContainer), Usb.Port(16, Usb3).PlugHub("Hub", UsbSpeed.Super, HubContainer)));
        Selection selected = Selection.For(PhysicalTopologyBuilder.Build(empty).Ports[1]);

        PhysicalTopology after = PhysicalTopologyBuilder.Build(withHub);

        Assert.Equal(Selection.For(Assert.Single(after.Ports)), selected.UpdatedFor(after));
        Assert.Equal("USB port", Inspect(selected, withHub)?.Title);
    }

    [Fact]
    public void Usb4DetailsSayWhenOnlyAnAdministratorCanSeeThem()
    {
        DetailSection section = Assert.Single(InspectorBuilder.Usb4Sections(new Usb4Info { IsHostRouter = true, FabricDetailRequiresElevation = true }, []));

        Assert.Contains("administrator", Assert.Single(section.Rows).Value);
    }

    [Theory]
    [InlineData("Contoso Thunderbolt 4 Dock", "Link to the PC", "PCIe, USB 3, DisplayPort ×2")] // the PCIe it passes on isn't on this link
    [InlineData("Fabrikam USB4 NVMe Enclosure", "Link to the dock", "PCIe")]
    public void Usb4DetailsAreAboutTheDevicesOwnLink(string name, string link, string carrying)
    {
        UsbSnapshot snapshot = Samples.Load(Samples.Laptop);
        SearchHit device = Assert.Single(SearchHit.Find(PhysicalTopologyBuilder.Build(snapshot), name));

        DetailSection usb4 = Assert.Single(Inspect(device.Selection, snapshot)!.Overview, s => s.Title == "USB4");

        Assert.Equal(link, usb4.Rows[0].Label);
        Assert.Equal(carrying, Assert.Single(usb4.Rows, r => r.Label == "Carrying now").Value);
    }

    [Theory]
    [InlineData("COM5", "Arduino Uno R4")]
    [InlineData("f:", "Samsung PSSD T7")] // and not the dock, whose USB ID 17EF:30B0 also contains it
    [InlineData("17ef:30", "Contoso Thunderbolt 4 Dock")]
    [InlineData("S5TBNS0R801234", "Samsung PSSD T7")]
    public void SearchFindsADeviceByWhateverItIsKnownAs(string text, string expected)
    {
        PhysicalTopology topology = PhysicalTopologyBuilder.Build(Samples.Load(Samples.Laptop));

        Assert.Equal(expected, Assert.Single(SearchHit.Find(topology, text)).Title);
    }

    private static DetailRow[] StorageRows(params UsbStorageInfo[] disks)
    {
        var node = new UsbNode();
        node.StorageDevices.AddRange(disks);
        return InspectorBuilder.StorageRows(new PhysicalDevice { Name = "Drive", Nodes = [node] }).ToArray();
    }

    private static InspectorContent? Inspect(Selection selection, UsbSnapshot snapshot)
    {
        PhysicalTopology topology = PhysicalTopologyBuilder.Build(snapshot);
        return new InspectorBuilder(snapshot, topology, HealthAnalyzer.Analyze(snapshot, topology)).Build(selection);
    }
}
