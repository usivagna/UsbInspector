using System.Globalization;
using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

/// <summary>
/// Maps USB4 connection-manager rundown events onto the routers found through PnP. A router that the
/// rundown describes but PnP did not list is added, so the result is always at least as complete as
/// either source. With no rundown data (e.g. not elevated) the PnP tree is left untouched.
/// </summary>
public sealed class Usb4FabricEnricher
{
    /// <summary>One router reconstructed from the rundown, keyed by domain and topology ID.</summary>
    private sealed class RouterRecord
    {
        public required uint DomainId { get; init; }
        public required byte[] Topology { get; init; }
        public string TopologyKey => Usb4Fabric.FormatTopologyId(Topology);
        public bool IsRoot => Topology.All(b => b == 0);
        public Usb4Event? Info { get; set; }
        public List<Usb4PortInfo> Ports { get; } = new();
        public List<Usb4AdapterInfo> Adapters { get; } = new();
        public string? DeviceInstancePath { get; set; }
    }

    public void Enrich(IReadOnlyList<UsbNode> hostRouters, Usb4RundownData data)
    {
        if (data.RequiresElevation)
        {
            foreach (UsbNode router in hostRouters)
            {
                if (router.Usb4 is not null)
                {
                    router.Usb4.FabricDetailRequiresElevation = true;
                }
            }

            return;
        }

        List<RouterRecord> records = GroupRouters(data);
        var claimedDomains = new HashSet<uint>();
        foreach (UsbNode host in hostRouters)
        {
            Dictionary<string, UsbNode> known = Subtree(host)
                .Where(n => n.InstanceId is not null)
                .GroupBy(n => n.InstanceId!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            Usb4Event? hostEvent = data.Events.FirstOrDefault(e => IsAbout(e, "HostRouterInformation")
                && string.Equals(e.DeviceInstancePath, host.InstanceId, StringComparison.OrdinalIgnoreCase));
            if ((hostEvent?.DomainId ?? FindDomain(records, known, claimedDomains, isOnlyHost: hostRouters.Count == 1)) is uint domain)
            {
                claimedDomains.Add(domain);
                ApplyDomain(host, records.Where(r => r.DomainId == domain).ToList(), known);
                if (host.Usb4 is not null)
                {
                    host.Usb4.DomainId = domain;
                    host.Usb4.SiliconRevision = (uint?)ParseNumber(hostEvent?.Get("RevisionId") ?? hostEvent?.Get("HardwareRevision"));
                }
            }
        }
    }

    /// <summary>
    /// Finds which domain belongs to a host router whose own event is missing: the one that names a device in
    /// its PnP subtree. Guessing is only safe when there is a single host router.
    /// </summary>
    private static uint? FindDomain(
        List<RouterRecord> records, Dictionary<string, UsbNode> known, HashSet<uint> claimed, bool isOnlyHost)
    {
        List<RouterRecord> available = records.Where(r => !claimed.Contains(r.DomainId)).ToList();
        RouterRecord? match = available.FirstOrDefault(r => r.DeviceInstancePath is not null && known.ContainsKey(r.DeviceInstancePath));
        return match?.DomainId ?? (isOnlyHost ? available.FirstOrDefault(r => r.IsRoot)?.DomainId : null);
    }

    private static void ApplyDomain(UsbNode host, List<RouterRecord> records, Dictionary<string, UsbNode> known)
    {
        var byTopology = new Dictionary<string, UsbNode>();
        foreach (RouterRecord record in records.OrderBy(r => r.Topology.Count(b => b != 0)))
        {
            UsbNode? node = record.DeviceInstancePath is not null ? known.GetValueOrDefault(record.DeviceInstancePath) : null;
            if (record.IsRoot)
            {
                // The root router is Windows' stand-in for the host router's own ports, so both show its data.
                host.Usb4 ??= new Usb4Info { IsUsb4Capable = true, IsHostRouter = true };
                Apply(host.Usb4, record);
                byTopology[record.TopologyKey] = node ?? host;
                if (node is not null && !ReferenceEquals(node, host))
                {
                    Apply(node.Usb4 ??= new Usb4Info { IsUsb4Capable = true }, record);
                }

                continue;
            }

            if (node is null)
            {
                node = new UsbNode { InstanceId = record.DeviceInstancePath };
                string parentKey = Usb4Fabric.FormatTopologyId(Usb4Fabric.ParentTopologyId(record.Topology));
                byTopology.GetValueOrDefault(parentKey, host).Children.Add(node);
            }

            node.Kind = UsbNodeKind.Usb4DeviceRouter;
            Apply(node.Usb4 ??= new Usb4Info { IsUsb4Capable = true }, record);
            node.Name = UsbDeviceNames.Compose(node.Usb4.AsciiVendorName, node.Usb4.AsciiModelName)
                ?? (string.IsNullOrEmpty(node.Name) ? "USB4 device" : node.Name);
            byTopology[record.TopologyKey] = node;
        }
    }

    private static List<RouterRecord> GroupRouters(Usb4RundownData data)
    {
        var routers = new Dictionary<(uint, string), RouterRecord>();
        foreach (Usb4Event e in data.Events)
        {
            Action<RouterRecord>? apply =
                IsAbout(e, "DeviceRouterInformation") ? r => r.Info = e :
                IsAbout(e, "PCIeAdapterInformation") ? r => AddAdapter(r, e, Usb4AdapterKind.Pcie, "IsDownstream") :
                IsAbout(e, "USB3AdapterInformation") ? r => AddAdapter(r, e, Usb4AdapterKind.Usb3, "IsDownstream") :
                IsAbout(e, "DPAdapterInformation") ? r => AddAdapter(r, e, Usb4AdapterKind.DisplayPort, "IsDPOut") :
                IsAbout(e, "PortInformation") ? r => AddPort(r, e) :
                null;

            // Events about a whole domain, such as its host router or sleep state, name no router. Filing them
            // under an empty topology ID would create a second root router that hides the real one's ports.
            if (apply is null || e.TopologyId is not { Length: > 0 } topology)
            {
                continue;
            }

            (uint, string) key = (e.DomainId ?? 0, Usb4Fabric.FormatTopologyId(topology));
            if (!routers.TryGetValue(key, out RouterRecord? record))
            {
                routers[key] = record = new RouterRecord { DomainId = key.Item1, Topology = topology };
            }

            record.DeviceInstancePath ??= e.DeviceInstancePath;
            apply(record);
        }

        return routers.Values.ToList();
    }

    private static bool IsAbout(Usb4Event e, string eventName) => e.EventName.Contains(eventName, StringComparison.OrdinalIgnoreCase);

    private static void AddAdapter(RouterRecord record, Usb4Event e, Usb4AdapterKind kind, string outboundField)
    {
        // The same adapter is reported again whenever its state changes; the latest event wins.
        int number = (int)(ParseNumber(e.Get("AdapterNumber")) ?? 0);
        record.Adapters.RemoveAll(a => a.Kind == kind && a.Number == number && number != 0);
        record.Adapters.Add(new Usb4AdapterInfo
        {
            Kind = kind,
            Number = number,
            IsOutbound = e.GetBool(outboundField),
            IsTunneled = e.GetBool("IsTunneled"),
        });
    }

    private static void AddPort(RouterRecord record, Usb4Event e)
    {
        bool isDownstream = e.GetBool("IsDFP");
        int? lane0 = (int?)ParseNumber(e.Get("Lane0AdapterNumber"));
        Usb4Fabric.LinkBandwidth? link = Usb4Fabric.ComputeBandwidth(
            (byte)(ParseNumber(e.Get("CurrentLinkSpeed")) ?? 0),
            (byte)(ParseNumber(e.Get("NegotiatedLinkWidth")) ?? 0),
            e.GetBool("LaneBonded"),
            isDownstream);
        string? connected = e.Get("DownstreamRouterTopologyID");

        record.Ports.RemoveAll(p => lane0 is not null && p.Lane0Adapter == lane0);
        record.Ports.Add(new Usb4PortInfo
        {
            Lane0Adapter = lane0,
            Lane1Adapter = (int?)ParseNumber(e.Get("Lane1AdapterNumber")),
            IsDownstream = isDownstream,
            ConnectedTopologyId = isDownstream && !string.IsNullOrEmpty(connected) && !Usb4Fabric.IsRoot(connected) ? connected : null,
            DownGbps = link?.DownGbps,
            UpGbps = link?.UpGbps,
            Generation = link?.Generation,
            Lanes = link?.Lanes,
            SupportedGbps = Usb4Fabric.SupportedGbps(
                (byte)(ParseNumber(e.Get("SupportedLinkSpeeds")) ?? 0),
                (byte)(ParseNumber(e.Get("SupportedLinkWidths")) ?? 0)),
            IsThunderbolt3 = e.Get("Tbt3CompatibleMode") is null ? null : e.GetBool("Tbt3CompatibleMode"),
        });
    }

    private static void Apply(Usb4Info usb4, RouterRecord record)
    {
        usb4.DomainId = record.DomainId;
        usb4.TopologyId = record.TopologyKey;

        if (record.Info is { } info)
        {
            usb4.SiliconVendorId = (ushort?)ParseNumber(info.Get("VendorId"));
            usb4.SiliconProductId = (ushort?)ParseNumber(info.Get("ProductId"));
            usb4.Usb4Version = ParseNumber(info.Get("RouterUSB4Version")) is long version ? Usb4Fabric.DescribeVersion((byte)version) : null;
            usb4.Uuid = Hex(info.Get("UUID"));
            usb4.AsciiVendorName = NullIfEmpty(info.Get("AsciiVendorName"));
            usb4.AsciiModelName = NullIfEmpty(info.Get("AsciiModelName"));
            usb4.UnitVendorId = (ushort?)ParseNumber(info.Get("DeviceID"));
            usb4.UnitProductId = (ushort?)ParseNumber(info.Get("ModelID"));
            usb4.FirmwareVersion = Hex(info.Get("DeviceFirmwareVersion"));
        }

        usb4.Ports.Clear();
        usb4.Ports.AddRange(record.Ports.OrderBy(p => p.Lane0Adapter));
        usb4.Adapters.Clear();
        usb4.Adapters.AddRange(record.Adapters.OrderBy(a => a.Kind).ThenBy(a => a.Number));

        // A device's own speed is that of its link towards the PC; the root router has no such link.
        if (record.Ports.FirstOrDefault(p => !p.IsDownstream && p.Generation is not null) is { } upstream)
        {
            usb4.CurrentBandwidthDownGbps = upstream.DownGbps;
            usb4.CurrentBandwidthUpGbps = upstream.UpGbps;
            usb4.LinkGeneration = upstream.Generation;
            usb4.LanesBonded = upstream.Lanes >= 2;
        }
    }

    private static IEnumerable<UsbNode> Subtree(UsbNode node) => node.Children.SelectMany(Subtree).Prepend(node);

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>These values are documented as hexadecimal, but the tracing library hands them over in decimal.</summary>
    private static string? Hex(string? text) => ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ulong value) ? $"0x{value:X}" : text;

    private static long? ParseNumber(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long hex) ? hex : null
            : long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) ? value : null;
    }
}