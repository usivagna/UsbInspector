using UsbInspector.Core.Interop;
using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

/// <summary>
/// Works out which logical ports are the same physical socket.
/// <para>
/// A USB-C socket is typically a USB 2 port on one controller, a USB 3 port on the same or a different
/// controller, and possibly a USB4 port on a router. Evidence is applied from strongest to weakest:
/// companion ports named by the hub driver, then one hub seen on two ports at once (now, or when the user
/// named the socket), then a dock seen on both a socket and a USB4 router. Nothing is merged because port
/// numbers or device names look alike.
/// </para>
/// </summary>
public static class PhysicalTopologyBuilder
{
    private sealed class Entry
    {
        public required UsbNode Node { get; init; }
        public required UsbNode Hub { get; init; }
        public required string HubId { get; init; }
        public required int Controller { get; init; }
        public required bool IsOnPc { get; init; }
        public required LogicalPort Logical { get; init; }
        public int Parent { get; set; }
        public PortEvidence Evidence { get; set; }

        public bool IsConnected => Node.Kind != UsbNodeKind.EmptyPort;

        /// <summary>Something is plugged in but unusable. Enumerating and resetting are passing states, not failures.</summary>
        public bool HasFailed => !IsConnected && Node.Power?.ConnectionStatus is not (null
            or UsbPortConnectionStatus.NoDeviceConnected or UsbPortConnectionStatus.DeviceConnected
            or UsbPortConnectionStatus.DeviceEnumerating or UsbPortConnectionStatus.DeviceReset);
    }

    public static PhysicalTopology Build(UsbSnapshot snapshot, IReadOnlyDictionary<string, PortAssignment>? names = null)
    {
        var topology = new PhysicalTopology();
        foreach (UsbNode controller in snapshot.HostControllers)
        {
            AddController(topology, controller, isUsb4Router: false);
        }

        List<Entry> entries = CollectPorts(snapshot);
        MergeCompanions(entries);
        MergeSplitHubs(entries);
        MergeRemembered(entries, names);

        ILookup<int, Entry> sockets = entries.ToLookup(e => FindRoot(entries, e.Parent));
        foreach (IGrouping<int, Entry> socket in sockets.Where(g => g.Any(e => e.IsOnPc)))
        {
            topology.Ports.Add(BuildPort(socket.Where(e => e.IsOnPc).ToList(), sockets, names));
        }

        PlaceUsb4Devices(topology, snapshot.Usb4HostRouters.Select(r => AddController(topology, r, isUsb4Router: true)).ToList());
        PlaceIdleUsb4Routers(topology);
        SortAndName(topology);
        return topology;
    }

    private static UsbControllerRef AddController(PhysicalTopology topology, UsbNode node, bool isUsb4Router)
    {
        var controller = new UsbControllerRef
        {
            Tag = TagFor(topology.Controllers.Count),
            Name = node.Name,
            Node = node,
            IsUsb4Router = isUsb4Router,
        };
        topology.Controllers.Add(controller);
        return controller;
    }

    private static string TagFor(int index) => index < 26 ? ((char)('A' + index)).ToString() : $"#{index + 1}";

    private static List<Entry> CollectPorts(UsbSnapshot snapshot)
    {
        var entries = new List<Entry>();
        var labelKeys = PortMapBuilder.Build(snapshot).ToDictionary(e => e.Node, e => e.Key);
        int unnamedHubs = 0;

        for (int c = 0; c < snapshot.HostControllers.Count; c++)
        {
            foreach (UsbNode rootHub in snapshot.HostControllers[c].Children.Where(n => n.Kind == UsbNodeKind.RootHub))
            {
                Collect(rootHub, c, isOnPc: true);
            }
        }

        return entries;

        void Collect(UsbNode hub, int controller, bool isOnPc)
        {
            string hubId = UsbPaths.Normalize(hub.HubPath) ?? hub.InstanceId ?? $"hub-{++unnamedHubs}";
            foreach (UsbNode node in hub.Children)
            {
                if (node.PortNumber is not uint number)
                {
                    continue;
                }

                entries.Add(new Entry
                {
                    Node = node,
                    Hub = hub,
                    HubId = hubId,
                    Controller = controller,
                    IsOnPc = isOnPc,
                    Parent = entries.Count,
                    Logical = new LogicalPort
                    {
                        Id = $"{hubId}#{number}",
                        ControllerTag = TagFor(controller),
                        Number = number,
                        Protocol = ProtocolOf(node),
                        LabelKey = labelKeys.GetValueOrDefault(node),
                        Node = node,
                    },
                });

                if (node.Kind == UsbNodeKind.ExternalHub)
                {
                    Collect(node, controller, isOnPc: false);
                }
            }
        }
    }

    private static UsbProtocol ProtocolOf(UsbNode node)
    {
        if (node.Port is { SupportsUsb3: true })
        {
            return UsbProtocol.Usb3;
        }

        if (node.Port is { SupportsUsb2: true } or { SupportsUsb1: true })
        {
            return UsbProtocol.Usb2;
        }

        // Snapshots saved by older versions carry no port data; the attached device's speed still tells.
        return node.Speed == UsbSpeed.Unknown ? UsbProtocol.Unknown
            : UsbSpeeds.IsUsb3(node.Speed) ? UsbProtocol.Usb3
            : UsbProtocol.Usb2;
    }

    private static void MergeCompanions(List<Entry> entries)
    {
        var byPort = new Dictionary<(string, uint), int>();
        for (int i = 0; i < entries.Count; i++)
        {
            byPort[(entries[i].HubId, entries[i].Logical.Number!.Value)] = i;
        }

        for (int i = 0; i < entries.Count; i++)
        {
            foreach (UsbCompanionPort companion in entries[i].Node.Port?.Companions ?? [])
            {
                if (UsbPaths.Normalize(companion.HubPath) is string hubId
                    && byPort.TryGetValue((hubId, companion.PortNumber), out int other)
                    && other != i
                    && entries[other].IsOnPc == entries[i].IsOnPc)
                {
                    Merge(entries, i, other, PortEvidence.CompanionPorts);
                }
            }
        }
    }

    /// <summary>
    /// When firmware is silent, a USB 3 hub gives the game away: Windows lists its USB 2 and USB 3 halves
    /// on two different ports, but with the same container ID because they are one device.
    /// </summary>
    private static void MergeSplitHubs(List<Entry> entries)
    {
        var hubs = entries.Select((entry, index) => (entry, index))
            .Where(x => x.entry.Node.Kind == UsbNodeKind.ExternalHub
                && x.entry.Node.Port is not { Companions.Count: > 0 }
                && UsbSnapshot.IsRealContainerId(x.entry.Node.Pnp?.ContainerId))
            .GroupBy(x => (x.entry.Node.Pnp!.ContainerId!.ToUpperInvariant(), x.entry.IsOnPc));

        foreach (var sameDevice in hubs)
        {
            var usb2 = sameDevice.Where(x => x.entry.Logical.Protocol == UsbProtocol.Usb2).ToList();
            var usb3 = sameDevice.Where(x => x.entry.Logical.Protocol == UsbProtocol.Usb3).ToList();
            if (usb2.Count == 1 && usb3.Count == 1)
            {
                Merge(entries, usb2[0].index, usb3[0].index, PortEvidence.SameHub);
            }
        }
    }

    /// <summary>
    /// A hub that proved two ports to be one socket takes the proof with it when it is unplugged. If the user
    /// named the socket meanwhile, the saved name still knows.
    /// </summary>
    private static void MergeRemembered(List<Entry> entries, IReadOnlyDictionary<string, PortAssignment>? names)
    {
        if (names is null)
        {
            return;
        }

        var sockets = entries.Select((entry, index) => (entry, index))
            .Where(x => x.entry is { IsOnPc: true, Logical.LabelKey: not null } && x.entry.Node.Port is not { Companions.Count: > 0 })
            .Select(x => (x.index, socket: names.GetValueOrDefault(x.entry.Logical.LabelKey!)?.Socket))
            .Where(x => x.socket is not null)
            .GroupBy(x => x.socket!, x => x.index, StringComparer.OrdinalIgnoreCase);
        foreach (IGrouping<string, int> socket in sockets)
        {
            int first = socket.First();
            foreach (int other in socket.Skip(1))
            {
                Merge(entries, first, other, PortEvidence.Remembered);
            }
        }
    }

    private static void Merge(List<Entry> entries, int a, int b, PortEvidence evidence)
    {
        entries[a].Evidence |= evidence;
        entries[b].Evidence |= evidence;
        int rootA = FindRoot(entries, a);
        int rootB = FindRoot(entries, b);
        if (rootA != rootB)
        {
            entries[Math.Max(rootA, rootB)].Parent = Math.Min(rootA, rootB);
        }
    }

    private static int FindRoot(List<Entry> entries, int index)
    {
        while (entries[index].Parent != index)
        {
            index = entries[index].Parent;
        }

        return index;
    }

    private static PhysicalPort BuildPort(
        List<Entry> members, ILookup<int, Entry> sockets, IReadOnlyDictionary<string, PortAssignment>? names)
    {
        var port = new PhysicalPort(PhysicalPort.JoinIds(members.Select(m => m.Logical.Id).Order(StringComparer.Ordinal)))
        {
            IsTypeC = members.Any(m => m.Node.Port?.IsTypeC == true),
            Evidence = members.Aggregate(PortEvidence.None, (all, m) => all | m.Evidence),
            Location = members.Where(m => m.IsConnected).Select(m => m.Node.Pnp?.PhysicalLocation).FirstOrDefault(l => l is not null),
        };
        port.LogicalPorts.AddRange(members.OrderBy(m => m.Logical.Protocol).ThenBy(m => m.Controller).ThenBy(m => m.Logical.Number)
            .Select(m => m.Logical));
        port.Label = port.LogicalPorts
            .Select(p => p.LabelKey is not null && names is not null ? names.GetValueOrDefault(p.LabelKey) : null)
            .FirstOrDefault(label => label is not null);

        AddDevices(port, members, sockets, names);

        if (port.IsTypeC)
        {
            port.Evidence |= PortEvidence.TypeC;
        }

        if (port.Devices.Count > 0)
        {
            port.Evidence |= PortEvidence.InUse;
        }

        if (port.Label is not null)
        {
            port.Evidence |= PortEvidence.Named;
        }

        port.Role = ChooseRole(port, members);
        return port;
    }

    private static PortRole ChooseRole(PhysicalPort port, List<Entry> members)
    {
        if (port.Label is not null)
        {
            return PortRole.External;
        }

        bool inUse = port.Devices.Count > 0;
        if (inUse && members.Any(m => m.Node.Pnp?.IsPartOfComputer == true))
        {
            return PortRole.BuiltIn;
        }

        if (members.All(m => m.Node.Port is null))
        {
            return inUse ? PortRole.External : PortRole.Unconfirmed;
        }

        if (!members.Any(m => m.Node.Port?.IsUserConnectable == true))
        {
            return inUse ? PortRole.BuiltIn : PortRole.Unused;
        }

        // A hub describes its own sockets, so its word is enough. A PC's controller reports every port it
        // has silicon for, and Windows assumes "user-accessible" wherever firmware says nothing.
        return !members[0].IsOnPc || port.Evidence != PortEvidence.None ? PortRole.External : PortRole.Unconfirmed;
    }

    private static void AddDevices(
        PhysicalPort port, List<Entry> members, ILookup<int, Entry> sockets, IReadOnlyDictionary<string, PortAssignment>? names)
    {
        List<Entry> hubEntries = members.Where(m => m.Node.Kind == UsbNodeKind.ExternalHub).OrderByDescending(m => m.Node.Speed).ToList();
        if (hubEntries.Count > 0)
        {
            List<UsbNode> hubs = hubEntries.Select(m => m.Node).ToList();
            var hub = new PhysicalDevice
            {
                Name = hubs[0].Name,
                IsHub = true,
                Nodes = hubs,
                PortIds = hubEntries.Select(m => m.Logical.Id).ToList(),
            };
            foreach (IGrouping<int, Entry> group in sockets.Where(g => g.Any(e => hubs.Contains(e.Hub))))
            {
                hub.Ports.Add(BuildPort(group.Where(e => hubs.Contains(e.Hub)).ToList(), sockets, names));
            }

            hub.Ports.Sort((a, b) => Nullable.Compare(a.LogicalPorts[0].Number, b.LogicalPorts[0].Number));
            foreach (PhysicalPort child in hub.Ports)
            {
                child.Name = child.Label is { Label.Length: > 0 } label ? label.Label : $"Port {child.LogicalPorts[0].Number}";
            }

            port.Devices.Add(hub);
        }

        foreach (Entry member in members.Where(m => m.IsConnected && m.Node.Kind != UsbNodeKind.ExternalHub))
        {
            port.Devices.Add(new PhysicalDevice { Name = member.Node.Name, Nodes = [member.Node], PortIds = [member.Logical.Id] });
        }

        foreach (Entry member in members.Where(m => m.HasFailed))
        {
            port.Devices.Add(new PhysicalDevice
            {
                Name = "Unrecognized device",
                Nodes = [member.Node],
                PortIds = [member.Logical.Id],
                Failure = member.Node.Power!.ConnectionStatus,
            });
        }
    }

    /// <summary>
    /// Puts each connected USB4 device on its socket. Those that also show up on the USB side go first, because
    /// that settles their sockets. The others can then only be in one that is left.
    /// </summary>
    private static void PlaceUsb4Devices(PhysicalTopology topology, IReadOnlyList<UsbControllerRef> routers)
    {
        var deviceFor = new Dictionary<UsbNode, PhysicalDevice>();
        var unmatched = new List<(UsbControllerRef Router, UsbNode Node, UsbNode? Parent)>();
        foreach (UsbControllerRef router in routers)
        {
            foreach ((UsbNode node, UsbNode? parent) in ConnectedRouters(router.Node))
            {
                if (!JoinSameDevice(router, node, parent))
                {
                    unmatched.Add((router, node, parent));
                }
            }
        }

        // Storage and graphics enclosures often have no USB side at all, and a dock's hub can have a container
        // ID of its own, so there may be nothing to match. A socket that two of them could be in settles neither.
        Dictionary<UsbNode, (PhysicalPort Socket, PortEvidence Evidence)> onlySocketFor = unmatched
            .Where(u => u.Parent is null)
            .Select(u => (u.Node, Only: FindOnlyPossibleSocket(topology, u.Router)))
            .Where(x => x.Only is not null)
            .GroupBy(x => x.Only!.Value.Socket)
            .Where(claims => claims.Count() == 1)
            .Select(claims => claims.Single())
            .ToDictionary(x => x.Node, x => x.Only!.Value);

        foreach ((UsbControllerRef router, UsbNode node, UsbNode? parent) in unmatched)
        {
            // Two routers can share a case, in which case the first one has just been placed.
            if (JoinSameDevice(router, node, parent))
            {
                continue;
            }

            uint? portNumber = (uint?)HopNumber(node);
            bool isKnown = onlySocketFor.TryGetValue(node, out (PhysicalPort Socket, PortEvidence Evidence) only);
            if (isKnown && only.Socket.Devices.FirstOrDefault() is { } hub)
            {
                Join(hub, node);
                AddUsb4Port(only.Socket, router, portNumber, node, only.Evidence);
                continue;
            }

            string id = $"usb4:{router.Node.InstanceId}#{node.InstanceId ?? node.Usb4?.TopologyId}";
            var device = new PhysicalDevice { Name = node.Name, Nodes = [node], PortIds = [id] };
            deviceFor[node] = device;
            if (isKnown)
            {
                AddUsb4Port(only.Socket, router, portNumber, node, only.Evidence | PortEvidence.InUse);
                only.Socket.Devices.Add(device);
                continue;
            }

            var socket = new PhysicalPort(id)
            {
                Name = parent is null ? "USB-C port (which one is unknown)" : $"USB4 port {portNumber}",
                Role = PortRole.External,
                IsTypeC = true,
                IsStandIn = parent is null,
                Evidence = PortEvidence.InUse,
            };
            socket.LogicalPorts.Add(Usb4Port(router, portNumber, node));
            socket.Devices.Add(device);
            if (parent is not null && deviceFor.TryGetValue(parent, out PhysicalDevice? upstream))
            {
                upstream.Ports.Add(socket);
            }
            else
            {
                topology.Ports.Add(socket);
            }
        }

        bool JoinSameDevice(UsbControllerRef router, UsbNode node, UsbNode? parent)
        {
            string? container = node.Pnp?.ContainerId;
            (PhysicalDevice Device, PhysicalPort Socket) match = UsbSnapshot.IsRealContainerId(container)
                ? topology.AllDevices().FirstOrDefault(d => d.Device.Nodes.Any(n =>
                    string.Equals(n.Pnp?.ContainerId, container, StringComparison.OrdinalIgnoreCase)))
                : default;
            if (match.Device is null)
            {
                return false;
            }

            Join(match.Device, node);
            if (parent is null)
            {
                AddUsb4Port(match.Socket, router, (uint?)HopNumber(node), node, PortEvidence.Usb4SameDevice);
            }

            return true;
        }
        void Join(PhysicalDevice device, UsbNode node)
        {
            device.Nodes.Add(node);
            deviceFor[node] = device;
            if (node.Usb4?.AsciiModelName is not null || node.Pnp?.BusReportedDeviceDesc is not null)
            {
                device.Name = node.Name;
            }
        }
    }

    /// <summary>
    /// Finds the socket of a USB4 device that matches nothing on the USB side. Seen from there its socket is
    /// either empty or holds a hub, which would be the dock's own. When only one socket fits, that is the one.
    /// </summary>
    private static (PhysicalPort Socket, PortEvidence Evidence)? FindOnlyPossibleSocket(PhysicalTopology topology, UsbControllerRef router)
    {
        List<PhysicalPort> all = UsbCSockets(topology).ToList();
        List<PhysicalPort> linked = all.Where(p => IsLinked(topology, router.Node, p)).ToList();
        (List<PhysicalPort> candidates, PortEvidence evidence) =
            linked.Count > 0 ? (linked, PortEvidence.Usb4LinkedController) : (all, PortEvidence.Usb4OnlySocket);
        List<PhysicalPort> possible = candidates.Where(p => p.Devices.All(d => d.IsHub) && !p.Supports(UsbProtocol.Usb4)).ToList();
        return possible.Count == 1 ? (possible[0], evidence) : null;
    }

    private static IEnumerable<PhysicalPort> UsbCSockets(PhysicalTopology topology)
        => topology.WithRole(PortRole.External).Where(p => p.IsTypeC && !p.IsStandIn);

    /// <summary>Works out which USB-C sockets can do USB4 when nothing plugged in proves it.</summary>
    private static void PlaceIdleUsb4Routers(PhysicalTopology topology)
    {
        List<UsbControllerRef> routers = topology.Controllers.Where(c => c.IsUsb4Router).ToList();
        List<PhysicalPort> usbC = UsbCSockets(topology).ToList();

        foreach (PhysicalPort socket in usbC.Where(p => !p.Supports(UsbProtocol.Usb4)))
        {
            // A socket belongs to exactly one router, so a controller tied to several proves nothing.
            List<UsbControllerRef> linked = routers.Where(r => IsLinked(topology, r.Node, socket)).ToList();
            if (linked.Count == 1)
            {
                AddUsb4Port(socket, linked[0], null, linked[0].Node, PortEvidence.Usb4LinkedController);
            }
        }

        if (routers.Count == 1 && usbC.Count == 1 && !usbC[0].Supports(UsbProtocol.Usb4))
        {
            AddUsb4Port(usbC[0], routers[0], null, routers[0].Node, PortEvidence.Usb4OnlySocket);
        }

        topology.UnplacedUsb4Routers.AddRange(
            routers.Where(r => !topology.Ports.SelectMany(p => p.LogicalPorts).Any(l => l.ControllerTag == r.Tag)));

        // Saying nothing would read as "no USB4 here", which is only certain once every router port has a socket.
        // Windows tells administrators how many there are; without that number, any USB-C socket could be one.
        bool isCountKnown = routers.All(r => r.Node.Usb4?.Ports.Count > 0);
        int placed = usbC.Count(p => p.Supports(UsbProtocol.Usb4));
        bool isAnyMissing = routers.Count > 0
            && (!isCountKnown || placed < routers.Sum(r => r.Node.Usb4!.Ports.Count(p => p.IsDownstream)));
        foreach (PhysicalPort socket in usbC)
        {
            socket.MayCarryUsb4 = isAnyMissing && !socket.Supports(UsbProtocol.Usb4);
        }
    }

    /// <summary>
    /// Firmware tells Windows which USB 3 ports tunnel through which USB4 router so it can coordinate their
    /// power; that shows up as a relation between the router and the port's controller or root hub.
    /// </summary>
    private static bool IsLinked(PhysicalTopology topology, UsbNode router, PhysicalPort socket)
    {
        IEnumerable<string> usb3Controllers = socket.LogicalPorts.Where(p => p.Protocol == UsbProtocol.Usb3).Select(p => p.ControllerTag);
        return topology.Controllers.Where(c => usb3Controllers.Contains(c.Tag))
            .SelectMany(c => c.Node.Children.Where(n => n.Kind == UsbNodeKind.RootHub).Prepend(c.Node))
            .Any(node => Relates(node, router) || Relates(router, node));

        static bool Relates(UsbNode from, UsbNode to) => to.InstanceId is not null
            && from.Pnp?.RelatedDevices.Contains(to.InstanceId, StringComparer.OrdinalIgnoreCase) == true;
    }

    private static void AddUsb4Port(PhysicalPort socket, UsbControllerRef router, uint? number, UsbNode node, PortEvidence evidence)
    {
        if (!socket.LogicalPorts.Any(p => p.Protocol == UsbProtocol.Usb4 && p.ControllerTag == router.Tag))
        {
            socket.LogicalPorts.Add(Usb4Port(router, number, node));
            socket.Evidence |= evidence;
        }
    }

    private static LogicalPort Usb4Port(UsbControllerRef router, uint? number, UsbNode node) => new()
    {
        Id = $"usb4:{router.Node.InstanceId}#{number}",
        ControllerTag = router.Tag,
        Number = number,
        Protocol = UsbProtocol.Usb4,
        Node = node,
    };

    /// <summary>
    /// Docks and devices on a USB4 host router, each with the dock it is chained to. The first router
    /// beneath the host is skipped: it is Windows' stand-in for the host's own ports, not a device.
    /// </summary>
    public static IEnumerable<(UsbNode Router, UsbNode? Parent)> ConnectedRouters(UsbNode hostRouter)
    {
        return Walk(hostRouter, null);

        IEnumerable<(UsbNode, UsbNode?)> Walk(UsbNode node, UsbNode? parent)
        {
            foreach (UsbNode child in node.Children)
            {
                bool isDevice = child.Kind == UsbNodeKind.Usb4DeviceRouter
                    && (!ReferenceEquals(node, hostRouter) || IsAwayFromHost(child));
                if (isDevice)
                {
                    yield return (child, parent);
                }

                foreach ((UsbNode, UsbNode?) descendant in Walk(child, isDevice ? child : parent))
                {
                    yield return descendant;
                }
            }
        }

        static bool IsAwayFromHost(UsbNode router)
            => router.Usb4?.TopologyId is { Length: > 0 } topology && !Usb4Fabric.IsRoot(topology);
    }

    /// <summary>The number of the port this router is plugged into, from the last hop of its topology ID.</summary>
    private static int? HopNumber(UsbNode router)
        => router.Usb4?.TopologyId?.Split(':').LastOrDefault(hop => hop != "0") is string hop && int.TryParse(hop, out int number)
            ? number
            : null;

    private static void SortAndName(PhysicalTopology topology)
    {
        Dictionary<string, int> controllerOrder = topology.Controllers.Select((c, i) => (c.Tag, i)).ToDictionary(x => x.Tag, x => x.i);
        List<PhysicalPort> sorted = topology.Ports
            .OrderBy(p => p.Role)
            .ThenBy(p => p.LogicalPorts.Min(l => controllerOrder[l.ControllerTag]))
            .ThenBy(p => p.LogicalPorts.Where(l => l.ControllerTag == p.LogicalPorts[0].ControllerTag).Min(l => l.Number))
            .ToList();
        topology.Ports.Clear();
        topology.Ports.AddRange(sorted);

        List<PhysicalPort> external = topology.WithRole(PortRole.External).ToList();
        NameAll(external.Where(p => p.IsTypeC), "USB-C port");
        NameAll(external.Where(p => !p.IsTypeC), "USB port");
        foreach (PhysicalPort port in topology.Ports.Where(p => p.Role != PortRole.External))
        {
            port.Name = port.Role switch
            {
                PortRole.BuiltIn => "Built in",
                PortRole.Unconfirmed => "Unconfirmed port",
                _ => "Unused port",
            };
        }

        static void NameAll(IEnumerable<PhysicalPort> ports, string kind)
        {
            // Number every socket of a kind, even named ones, so naming one never renumbers the others.
            List<PhysicalPort> list = ports.Where(p => p.Name.Length == 0).ToList();
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Label is { Label.Length: > 0 } label)
                {
                    list[i].Name = label.Label;
                }
                else
                {
                    list[i].Name = list.Count == 1 ? kind : $"{kind} {i + 1}";
                }
            }
        }
    }
}
