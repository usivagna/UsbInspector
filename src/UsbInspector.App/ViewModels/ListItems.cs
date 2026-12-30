using UsbInspector.Core.Models;
using UsbInspector.Core.Services;

namespace UsbInspector_App.ViewModels;

/// <summary>A row in the Devices table.</summary>
public sealed class DeviceListItem
{
    public DeviceListItem(PhysicalDevice device, PhysicalPort port, PhysicalTopology topology, HealthReport health)
    {
        Selection = Selection.For(device);
        Name = device.Name;
        Glyph = DeviceGlyphs.For(device);
        Detail = DeviceRow.Describe(device);
        Place = topology.DescribePlace(device.Primary);
        Speeds = DeviceRow.SpeedsOf(device);
        int? milliAmps = device.Nodes.Max(n => n.Power?.RequiredMilliAmps);
        Power = device.Primary.Power?.SelfPowered == true ? "Own supply" : milliAmps is > 0 ? $"Up to {milliAmps} mA" : "Not reported";
        Finding? finding = health.For(device.Nodes).FirstOrDefault();
        NeedsAttention = finding?.Severity is FindingSeverity.Warning or FindingSeverity.Problem;
        Status = NeedsAttention ? finding!.Title : "Working";
    }

    public Selection Selection { get; }
    public string Name { get; }
    public string Glyph { get; }
    public string Detail { get; }
    public string Place { get; }
    public IReadOnlyList<SpeedPill> Speeds { get; }
    public string Power { get; }
    public string Status { get; }
    public string ShortStatus => NeedsAttention ? "Needs attention" : "Working";
    public bool NeedsAttention { get; }

    // ListView reads this to screen readers.
    public override string ToString() => $"{Name}, {Detail}, {Place}, {string.Join(" and ", Speeds.Select(s => s.Text))}, {Status}";
}

/// <summary>A device this PC remembers.</summary>
public sealed class HistoryItem(DeviceHistoryEntry entry)
{
    public string Name => entry.Name;
    public string Detail => string.Join(", ", new[] { entry.HardwareId, entry.SerialNumber is null ? null : $"serial {entry.SerialNumber}" }.OfType<string>());
    public string First => TimeText.Format(entry.FirstConnected);
    public string Last => entry.IsConnected ? "Connected now" : TimeText.Format(entry.LastConnected);
    public string Gone => entry.IsConnected ? string.Empty : TimeText.Format(entry.LastDisconnected);
    public bool IsConnected => entry.IsConnected;
    public override string ToString() => $"{Name}, last connected {Last}";
}

/// <summary>Something that happened while the app was open.</summary>
public sealed class ActivityItem
{
    public ActivityItem(DeviceChange change)
    {
        Text = $"{change.Device.Name} {Verb(change.Kind)}";
        Detail = change.Detail;
        Glyph = change.Kind switch
        {
            DeviceChangeKind.Connected => "\uE710",
            DeviceChangeKind.Disconnected => "\uE738",
            DeviceChangeKind.Reconnected => "\uE72C",
            _ => "\uE8AB",
        };
    }

    public ActivityItem(string text, string detail)
    {
        Text = text;
        Detail = detail;
        Glyph = "\uE7BA";
        IsWarning = true;
    }

    public DateTimeOffset Time { get; init; } = DateTimeOffset.Now;

    /// <summary>The time, with the day once that isn't today any more. The app can run for days in the background.</summary>
    public string TimeLabel => Time.Date == DateTimeOffset.Now.Date ? Time.ToString("T") : $"{Time:d MMM}, {Time:t}";
    public string Text { get; }
    public string Detail { get; }
    public string Glyph { get; }
    public bool IsWarning { get; }
    public override string ToString() => $"{TimeLabel}, {Text}, {Detail}";

    public static string Verb(DeviceChangeKind kind) => kind switch
    {
        DeviceChangeKind.Connected => "connected",
        DeviceChangeKind.Disconnected => "disconnected",
        DeviceChangeKind.Moved => "moved",
        DeviceChangeKind.Reconnected => "reconnected",
        _ => "changed speed",
    };
}

/// <summary>A search suggestion.</summary>
public sealed record SearchHit(string Title, string Detail, string Glyph, Selection Selection)
{
    public override string ToString() => Title;

    public static IEnumerable<SearchHit> Find(PhysicalTopology topology, string text)
    {
        text = text.Trim();
        if (text.Length == 0)
        {
            yield break;
        }

        foreach (PhysicalPort port in topology.AllPorts())
        {
            foreach (PhysicalDevice device in port.Devices.Where(d => SearchText(d).Any(Matches) || UsbIds(d).Any(IsUsbId)))
            {
                yield return new SearchHit(device.Name, $"{DeviceRow.Describe(device)}, {topology.DescribePlace(device.Primary)}",
                    DeviceGlyphs.For(device), Selection.For(device));
            }
        }

        foreach (PhysicalPort socket in topology.WithRole(PortRole.External).Where(p => Matches(p.Name)))
        {
            yield return new SearchHit(socket.Name, socket.Devices.Count == 0 ? "Empty socket" : $"Socket with {socket.Devices[0].Name}", "\uE7F8", Selection.For(socket));
        }

        bool Matches(string? candidate) => candidate?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true;

        // Only from the start, or looking for drive F: would also find a device whose ID is 174F:1176.
        bool IsUsbId(string id) => id.StartsWith(text, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> UsbIds(PhysicalDevice device)
        => device.Nodes.Select(n => n.DeviceDescriptor).OfType<UsbDeviceDescriptorInfo>().Select(d => $"{d.IdVendor:X4}:{d.IdProduct:X4}");

    private static IEnumerable<string?> SearchText(PhysicalDevice device)
    {
        yield return device.Name;
        yield return DeviceRow.Describe(device);
        foreach (UsbNode node in device.Nodes)
        {
            yield return node.Name;
            yield return node.InstanceId;
            yield return node.DeviceDescriptor?.SerialNumber;
            foreach (UsbFunctionInfo function in node.Functions)
            {
                yield return function.Name;
            }

            foreach (UsbVolumeInfo volume in node.StorageDevices.SelectMany(s => s.Volumes))
            {
                yield return volume.Label;
            }
        }
    }
}
