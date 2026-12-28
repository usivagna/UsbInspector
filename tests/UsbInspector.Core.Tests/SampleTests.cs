using System.Text.Json.Nodes;
using UsbInspector.Core.Models;
using UsbInspector.Core.Services;

namespace UsbInspector.Core.Tests;

internal static class Samples
{
    public const string Laptop = "usb4-laptop-with-dock.json";
    public const string Desktop = "desktop-with-problems.json";

    public static UsbSnapshot Load(string name) => SnapshotExporter.FromJson(Read(name));

    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", name));
}

public class SampleTests
{
    [Theory]
    [InlineData(Samples.Laptop)]
    [InlineData(Samples.Desktop)]
    public void ASnapshotLosesNothingWhenOpenedAndSavedAgain(string name)
    {
        string original = Samples.Read(name);

        string saved = SnapshotExporter.ToJson(SnapshotExporter.FromJson(original));

        Assert.Equal(WithoutDerivedParts(original), WithoutDerivedParts(saved));

        // These are worked out from the rest on every save, so they change whenever the mapping improves.
        static string WithoutDerivedParts(string json)
        {
            JsonObject root = JsonNode.Parse(json)!.AsObject();
            Assert.True(root.Remove(nameof(UsbSnapshot.PhysicalPorts)) && root.Remove(nameof(UsbSnapshot.PhysicalDevices)));
            return root.ToString();
        }
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"name\":\"some other file\"}")]
    [InlineData("{\"HostControllers\":\"text\"}")]
    public void AFileThatIsNotASnapshotIsRefused(string json)
        => Assert.Throws<InvalidDataException>(() => SnapshotExporter.FromJson(json));

    [Theory]
    [InlineData(Samples.Laptop)]
    [InlineData(Samples.Desktop)]
    public void TheReportLeavesOutSerialNumbers(string name)
    {
        UsbSnapshot snapshot = Samples.Load(name);

        string report = SnapshotReport.Build(snapshot);

        List<string> serials = snapshot.EnumerateAll().Select(n => n.DeviceDescriptor?.SerialNumber)
            .Concat(snapshot.EnumerateAll().SelectMany(n => n.StorageDevices).Select(d => d.SerialNumber)).OfType<string>().ToList();
        Assert.NotEmpty(serials);
        Assert.All(serials, serial => Assert.DoesNotContain(serial, report));
    }
}
