using UsbInspector.Core.Models;
using UsbInspector.Core.Services;

namespace UsbInspector_App.ViewModels;

/// <summary>Everything the inspector shows for one selection.</summary>
public sealed class InspectorContent
{
    public required string Title { get; init; }
    public required string Subtitle { get; init; }

    /// <summary>Icon glyph; null when the socket drawing should be used instead.</summary>
    public string? Glyph { get; init; }

    /// <summary>The socket, when one is selected and can be named by the user.</summary>
    public PhysicalPort? Socket { get; init; }

    public IReadOnlyList<Finding> Findings { get; init; } = [];
    public IReadOnlyList<DetailSection> Overview { get; init; } = [];
    public IReadOnlyList<DetailSection> Driver { get; init; } = [];

    /// <summary>Descriptors and raw properties as text. Empty when there are none.</summary>
    public string Technical { get; init; } = string.Empty;

    public bool HasDriver => Driver.Count > 0;
    public bool HasTechnical => Technical.Length > 0;
}

/// <summary>
/// Describes the selected socket, device, controller or the PC itself in plain language, with driver and
/// raw technical data kept in their own tabs.
/// </summary>
public sealed class InspectorBuilder(UsbSnapshot snapshot, PhysicalTopology topology, HealthReport health)
{
    /// <summary>Returns null when the selected item is no longer there, e.g. because it was unplugged.</summary>
    public InspectorContent? Build(Selection selection) => selection.Kind switch
    {
        SelectionKind.ThisPc => ThisPc(),
        SelectionKind.Controller => topology.Controllers.FirstOrDefault(c => Selection.For(c) == selection) is { } c ? Controller(c) : null,
        SelectionKind.Socket => topology.AllPorts().FirstOrDefault(p => Selection.For(p).IsSameAs(selection)) is { } p ? Socket(p) : null,
        SelectionKind.Device => FindDevice(selection) is { } found ? Device(found.Device, found.Port) : null,
        _ => null,
    };

    private (PhysicalDevice Device, PhysicalPort Port)? FindDevice(Selection selection)
    {
        foreach (PhysicalPort port in topology.AllPorts())
        {
            if (port.Devices.FirstOrDefault(d => Selection.For(d).IsSameAs(selection)) is { } device)
            {
                return (device, port);
            }
        }

        return null;
    }

    private InspectorContent ThisPc()
    {
        var sections = new List<DetailSection>
        {
            new("Controllers", topology.Controllers.Select(c => new DetailRow(
                c.IsUsb4Router ? $"USB4 router {c.Tag}" : $"Controller {c.Tag}", c.Name) { Target = Selection.For(c) }).ToList()),
        };

        var power = new List<DetailRow>();
        if (snapshot.PowerDelivery is { BatteryPresent: true } delivery)
        {
            power.Add(new DetailRow("Battery", delivery.Describe(), "For the whole PC. Windows doesn't say which socket a charger is using."));
        }

        if (snapshot.PowerSettings is { } settings)
        {
            power.Add(new DetailRow("USB power saving", DescribeSuspend(settings))
            {
                Note = "Lets Windows switch off idle USB devices. If devices drop out at random, try turning it off in the power plan.",
            });
        }

        if (power.Count > 0)
        {
            sections.Add(new DetailSection("Power", power));
        }

        int routers = topology.Controllers.Count(c => c.IsUsb4Router);
        sections.Add(new DetailSection("System",
        [
            new DetailRow("USB4", routers > 0 ? "Available" : "Not available", "Needs a USB4 router that Windows manages. Without one, USB-C sockets carry USB 2 and USB 3."),
            new DetailRow("PC name", snapshot.MachineName),
            new DetailRow("Windows", snapshot.OsVersion),
            new DetailRow("Scanned", TimeText.Format(snapshot.CapturedAtUtc)),
        ]));

        return new InspectorContent
        {
            Title = UsbDeviceNames.ForPc(snapshot),
            Subtitle = "Select a socket or device to see its details",
            Glyph = snapshot.PowerDelivery?.BatteryPresent == false ? "\uE977" : "\uE7F8",
            Findings = health.Findings.Where(f => f.Node is null).ToList(),
            Overview = sections,
        };
    }

    private static string DescribeSuspend(UsbPowerSettings settings) => (settings.SelectiveSuspendPluggedIn, settings.SelectiveSuspendOnBattery) switch
    {
        (true, true) => "On",
        (false, false) => "Off",
        (true, false) => "On when plugged in, off on battery",
        (false, true) => "Off when plugged in, on on battery",
        _ => "Not reported",
    };

    private InspectorContent Controller(UsbControllerRef controller)
    {
        PnpDeviceProperties? pnp = controller.Node.Pnp;
        List<LogicalPort> ports = topology.Ports.SelectMany(p => p.LogicalPorts).Where(l => l.ControllerTag == controller.Tag).ToList();
        var about = new List<DetailRow> { new("Name", controller.Name) };
        if (!controller.IsUsb4Router)
        {
            about.Add(new DetailRow("Ports Windows sees", string.Join(", ", ports.GroupBy(p => p.Protocol).OrderBy(g => g.Key)
                .Select(g => $"{g.Count()} {ProtocolNames.For(g.Key)}")), "Most controllers have more ports than the PC has sockets."));
        }

        about.Add(new DetailRow("Location", pnp?.LocationInfo));
        about.Add(new DetailRow("Right now", DescribePowerState(pnp?.PowerState)));

        var sections = new List<DetailSection> { new("About", about) };
        List<PhysicalPort> sockets = topology.Ports.Where(p => p.Role is PortRole.External or PortRole.BuiltIn
            && p.LogicalPorts.Any(l => l.ControllerTag == controller.Tag)).ToList();
        if (sockets.Count > 0)
        {
            sections.Add(new DetailSection("Where its ports lead", sockets.Select(p => new DetailRow(
                string.Join(", ", p.LogicalPorts.Where(l => l.ControllerTag == controller.Tag).Select(l => l.Number is uint n ? $"Port {n}" : "USB4")),
                p.Role == PortRole.BuiltIn ? p.Devices[0].Name : p.Name) { Target = Selection.For(p) }).ToList()));
        }

        if (controller.Node.Usb4 is { } usb4)
        {
            sections.AddRange(Usb4Sections(usb4, Usb4Tunnel.From(controller.Node)));
        }

        return new InspectorContent
        {
            Title = controller.IsUsb4Router ? $"USB4 router {controller.Tag}" : $"USB controller {controller.Tag}",
            Subtitle = controller.IsUsb4Router
                ? "Carries USB 3, PCIe and DisplayPort through USB-C sockets"
                : "Everything connected to it shares its bandwidth",
            Glyph = controller.IsUsb4Router ? "\uE945" : "\uE950",
            Findings = health.For([controller.Node]).ToList(),
            Overview = sections,
            Driver = DriverSections([controller.Node]),
            Technical = TechnicalText.Build([controller.Node]),
        };
    }

    private InspectorContent Socket(PhysicalPort port)
    {
        var sections = new List<DetailSection>
        {
            new(port.LogicalPorts.Count == 1 ? "What Windows sees" : $"One socket, {port.LogicalPorts.Count} ports to Windows",
                port.LogicalPorts.Select(l => new DetailRow(ProtocolNames.For(l.Protocol), DescribeLogicalPort(l))
                {
                    Protocol = l.Protocol,
                    Target = topology.Controllers.FirstOrDefault(c => c.Tag == l.ControllerTag) is { } c ? Selection.For(c) : null,
                }).ToList()),
        };

        sections.Add(new DetailSection("Plugged in", port.Devices.Count == 0
            ? [new DetailRow("Device", "Nothing")]
            : port.Devices.Select(d => new DetailRow(DeviceRow.Describe(d), d.Name) { Target = Selection.For(d) }).ToList()));

        var about = new List<DetailRow>();
        if (port.Role != PortRole.BuiltIn)
        {
            about.Add(new DetailRow("Connector", port.IsTypeC ? "USB-C" : "Not USB-C")
            {
                Note = port.IsTypeC ? null : "Windows only says whether a socket is USB-C. This one is probably USB-A, but it could be a docking connector.",
            });
        }

        if (port.MayCarryUsb4)
        {
            about.Add(new DetailRow("USB4", "Not confirmed")
            {
                Note = "This PC has USB4, but nothing shows whether this socket carries it. Plug a USB4 or Thunderbolt dock in here to find out.",
            });
        }

        if (port.Location?.Panel is string panel)
        {
            about.Add(new DetailRow("Position", string.Join(", ", new[] { $"{panel} of the PC", port.Location.Vertical, port.Location.Horizontal }
                .Where(s => s is not null)), "According to the PC's firmware, which isn't always filled in correctly."));
        }

        about.Add(new DetailRow("How we know", DescribeEvidence(port)));
        sections.Add(new DetailSection("About", about));

        string? side = port.Label is { Location: not ChassisSide.Unassigned } label ? ChassisSides.Describe(label.Location) : null;
        return new InspectorContent
        {
            Title = port.Role == PortRole.BuiltIn ? "Built-in connection" : port.Name,
            Subtitle = port.Role switch
            {
                PortRole.External => string.Join(", ", new[] { side, port.Devices.Count == 0 ? "Empty" : "In use" }.OfType<string>()),
                PortRole.BuiltIn => "Wired to a device inside the PC",
                PortRole.Unconfirmed => "Firmware doesn't describe this port",
                _ => "Not wired to anything",
            },
            Socket = port,
            Findings = health.For(port.Devices.SelectMany(d => d.Nodes)).ToList(),
            Overview = sections,
        };
    }

    private static string DescribeLogicalPort(LogicalPort port) => (port.Protocol, port.Number) switch
    {
        (UsbProtocol.Usb4, uint n) => $"Router {port.ControllerTag}, port {n}",
        (UsbProtocol.Usb4, null) => $"Router {port.ControllerTag}",
        (_, uint n) => $"Controller {port.ControllerTag}, port {n}",
        _ => $"Controller {port.ControllerTag}",
    };

    public static string DescribeEvidence(PhysicalPort port)
    {
        PortEvidence evidence = port.Evidence;
        var reasons = new List<string>();
        if (evidence.HasFlag(PortEvidence.CompanionPorts))
        {
            reasons.Add("The PC's firmware says these ports share one connector.");
        }

        if (evidence.HasFlag(PortEvidence.SameHub))
        {
            reasons.Add("The same hub shows up on both ports at once.");
        }

        if (evidence.HasFlag(PortEvidence.Remembered) && !evidence.HasFlag(PortEvidence.SameHub))
        {
            reasons.Add("These ports were one socket when you named it.");
        }

        if (evidence.HasFlag(PortEvidence.Usb4SameDevice))
        {
            reasons.Add("The same device shows up on this socket and on the USB4 router.");
        }

        if (evidence.HasFlag(PortEvidence.Usb4LinkedController))
        {
            reasons.Add("Windows ties this socket's USB 3 controller to the USB4 router, so USB4 is likely here.");
        }

        if (evidence.HasFlag(PortEvidence.Usb4OnlySocket))
        {
            reasons.Add("No other USB-C socket fits, so this must be the USB4 router's.");
        }

        if (reasons.Count == 0 && evidence.HasFlag(PortEvidence.InUse))
        {
            reasons.Add("Something is connected to it.");
        }

        if (reasons.Count == 0 && evidence.HasFlag(PortEvidence.TypeC))
        {
            reasons.Add("The PC's firmware marks it as USB-C.");
        }

        if (reasons.Count == 0 && evidence.HasFlag(PortEvidence.Named))
        {
            reasons.Add("You named it.");
        }

        if (reasons.Count == 0)
        {
            reasons.Add(port.Role == PortRole.Unused
                ? "The controller has this port, but firmware says nothing is attached to it."
                : "Windows assumes a port is usable when firmware says nothing about it. Plug something in to find out.");
        }

        return string.Join(" ", reasons);
    }

    private InspectorContent Device(PhysicalDevice device, PhysicalPort port)
    {
        UsbNode node = device.Primary;
        if (device.Failure is not null)
        {
            return new InspectorContent
            {
                Title = device.Name,
                Subtitle = topology.DescribePlace(node),
                Glyph = DeviceGlyphs.For(device),
                Findings = health.For(device.Nodes).ToList(),
                Overview = [new DetailSection("Connection", [PluggedInto(device, port), new DetailRow("Status", device.Failure.ToString())])],
            };
        }

        var sections = new List<DetailSection> { new("Connection", ConnectionRows(device, port).ToList()) };
        foreach (UsbNode router in device.Nodes.Where(n => n.Kind == UsbNodeKind.Usb4DeviceRouter))
        {
            (UsbNode? dock, IReadOnlyList<Usb4Tunnel> tunnels) = LinkTo(router);
            sections.AddRange(Usb4Sections(router.Usb4!, tunnels, dock is null ? "Link to the PC" : "Link to the dock"));
        }

        List<DetailRow> storage = StorageRows(device).ToList();
        if (storage.Count > 0)
        {
            sections.Add(new DetailSection("Storage", storage));
        }

        if (device.IsHub)
        {
            sections.Add(new DetailSection("Ports", device.Ports.Where(p => p.Role != PortRole.Unused).Select(p => p.Devices.Count > 0
                ? new DetailRow(p.Name, p.Devices[0].Name) { Target = Selection.For(p.Devices[0]) }
                : new DetailRow(p.Name, "Empty")).ToList()));
        }

        List<DetailRow> functions = FunctionRows(device).ToList();
        if (functions.Count > 0)
        {
            sections.Add(new DetailSection("Appears in Windows as", functions));
        }

        sections.Add(new DetailSection("Power", PowerRows(node).ToList()));

        foreach (UsbNode withModes in device.Nodes.Where(n => n.UsbC is { AlternateModes.Count: > 0 }))
        {
            sections.Add(new DetailSection("USB-C features", withModes.UsbC!.AlternateModes
                .Select(m => new DetailRow(m.Name ?? $"Mode {m.SvidHex}", m.State)).ToList()));
        }

        sections.Add(new DetailSection("Identity", IdentityRows(device).ToList()));
        return new InspectorContent
        {
            Title = device.Name,
            Subtitle = DeviceRow.Describe(device),
            Glyph = DeviceGlyphs.For(device),
            Findings = health.For(device.Nodes).ToList(),
            Overview = sections,
            Driver = DriverSections(device.Nodes),
            Technical = TechnicalText.Build(device.Nodes),
        };
    }

    /// <summary>The dock a USB4 device is chained to, or null if it is on the PC itself, and what crosses the link between them.</summary>
    private (UsbNode? Dock, IReadOnlyList<Usb4Tunnel> Tunnels) LinkTo(UsbNode router)
        => topology.Controllers.Where(c => c.IsUsb4Router)
            .Select(c => PhysicalTopologyBuilder.ConnectedRouters(c.Node).ToLookup(x => x.Parent, x => x.Router))
            .SelectMany(children => children.Where(g => g.Contains(router)).Select(g => (g.Key, Usb4Tunnel.To(router, children))))
            .First();

    private DetailRow PluggedInto(PhysicalDevice device, PhysicalPort port)
    {
        // Behind a hub, the useful next step is the hub; otherwise it is the socket.
        IReadOnlyList<(PhysicalPort Port, PhysicalDevice Device)> path = topology.PathTo(device.Primary);
        return new DetailRow(port.Role == PortRole.BuiltIn ? "Location" : "Plugged into", topology.DescribePlace(device.Primary))
        {
            Target = path.Count > 1 ? Selection.For(path[^2].Device) : Selection.For(port),
        };
    }

    private IEnumerable<DetailRow> ConnectionRows(PhysicalDevice device, PhysicalPort port)
    {
        yield return PluggedInto(device, port);
        List<UsbNode> usb = device.Nodes.Where(n => n.Kind != UsbNodeKind.Usb4DeviceRouter).ToList();
        if (usb.Count > 1)
        {
            foreach (UsbNode half in usb)
            {
                UsbProtocol protocol = DeviceRow.ProtocolOf(half);
                yield return new DetailRow($"{ProtocolNames.For(protocol)} side", UsbSpeeds.Describe(half.Speed))
                {
                    Protocol = protocol,
                    Note = half == usb[^1] ? "A USB 3 hub is two hubs in one, on separate wires. Windows lists each on its own." : null,
                };
            }
        }
        else if (usb.Count == 1)
        {
            yield return new DetailRow("Speed", UsbSpeeds.Describe(usb[0].Speed));
        }

        UsbSpeed capable = device.Nodes.Max(n => n.CapableSpeed);
        if (capable > device.Nodes.Max(n => n.Speed))
        {
            yield return new DetailRow("Can run at", UsbSpeeds.Describe(capable), "The fastest speed the device says it supports.");
        }

        if (usb.FirstOrDefault()?.DeviceDescriptor is { } descriptor)
        {
            yield return new DetailRow("Built for", $"USB {descriptor.UsbVersion}", "The USB version the device was designed for. It doesn't say how fast it is.");
        }

        if (device.Primary.Pnp?.LastArrived is DateTimeOffset arrived)
        {
            yield return new DetailRow("Connected since", TimeText.Format(arrived));
        }

        if (device.Primary.Pnp?.FirstInstalled is DateTimeOffset first)
        {
            yield return new DetailRow("First seen", TimeText.Format(first), "When this device was first connected to this PC.");
        }
    }

    /// <summary>
    /// Storage details, for telling similar drives apart before acting on one. Anything Windows didn't
    /// report is shown as such, never left out or guessed.
    /// </summary>
    public static IEnumerable<DetailRow> StorageRows(PhysicalDevice device)
    {
        List<UsbStorageInfo> disks = device.Nodes.SelectMany(n => n.StorageDevices).ToList();
        if (disks.Count == 0)
        {
            if (UsbDeviceClassifier.Classify(device.Primary) == UsbDeviceCategory.Storage)
            {
                yield return new DetailRow("Disk", "None reported. The reader may be empty.");
            }

            yield break;
        }

        foreach (UsbStorageInfo disk in disks)
        {
            yield return new DetailRow("Disk", disk.Model ?? disk.DeviceId);
            yield return new DetailRow("Capacity", FormatBytes(disk.CapacityBytes));
            yield return new DetailRow("Serial number", disk.SerialNumber);
            yield return new DetailRow("Write protection", disk.IsReadOnly switch
            {
                true => "On (read-only)",
                false => "Off",
                null => null,
            }, "What the disk reports. It doesn't cover file permissions.");
            if (disk.Volumes.Count == 0)
            {
                yield return new DetailRow("Volumes", "None. It may be unformatted.");
            }

            foreach (UsbVolumeInfo volume in disk.Volumes)
            {
                yield return new DetailRow(volume.DriveLetter ?? "No drive letter", string.Join(", ", new[]
                {
                    string.IsNullOrWhiteSpace(volume.Label) ? "No label" : volume.Label,
                    volume.FileSystem ?? "unknown file system",
                    FormatBytes(volume.CapacityBytes) ?? "unknown size",
                }));
            }
        }
    }

    private static IEnumerable<DetailRow> FunctionRows(PhysicalDevice device)
        => device.Nodes.SelectMany(n => n.Functions)
            .GroupBy(f => (f.Name, f.Class))
            .Select(g => new DetailRow(g.Key.Class ?? "Other", g.Count() > 1 ? $"{g.Key.Name} ×{g.Count()}" : g.Key.Name));

    private static IEnumerable<DetailRow> PowerRows(UsbNode node)
    {
        yield return new DetailRow("Right now", DescribePowerState(node.Pnp?.PowerState));
        if (node.Power is { } power)
        {
            yield return new DetailRow("Powered by", power.SelfPowered switch
            {
                true => "Its own supply",
                false => "The USB socket",
                null => null,
            });
            if (power.RequiredMilliAmps is int milliAmps and > 0)
            {
                yield return new DetailRow("Asks for", $"Up to {milliAmps} mA", "The most the device says it will draw, not what it is drawing now.");
            }

            if (power.RemoteWakeupCapable == true)
            {
                yield return new DetailRow("Can wake the PC", "Yes");
            }
        }
    }

    private static string? DescribePowerState(string? state) => state switch
    {
        "D0" => "Awake",
        "D1" or "D2" => $"Dozing to save power ({state})",
        "D3" => "Asleep to save power (D3)",
        _ => null,
    };

    private static IEnumerable<DetailRow> IdentityRows(PhysicalDevice device)
    {
        UsbNode node = device.Nodes.FirstOrDefault(n => n.DeviceDescriptor is not null) ?? device.Primary;
        UsbDeviceDescriptorInfo? descriptor = node.DeviceDescriptor;
        yield return new DetailRow("Maker", descriptor?.Manufacturer ?? node.Usb4?.AsciiVendorName ?? node.Pnp?.Manufacturer);
        yield return new DetailRow("Model", descriptor?.Product ?? node.Usb4?.AsciiModelName ?? node.Pnp?.BusReportedDeviceDesc);
        yield return new DetailRow("Serial number", descriptor?.SerialNumber);
        if (descriptor is not null)
        {
            yield return new DetailRow("USB ID", $"{descriptor.IdVendor:X4}:{descriptor.IdProduct:X4}", "Vendor and product number. Useful for finding the right driver.");
        }

        foreach (string id in device.InstanceIds)
        {
            yield return new DetailRow("Windows ID", id);
        }
    }

    public static IReadOnlyList<DetailSection> Usb4Sections(Usb4Info usb4, IReadOnlyList<Usb4Tunnel> tunnels, string linkName = "Link to the PC")
    {
        if (!usb4.HasFabricData)
        {
            return usb4.FabricDetailRequiresElevation
                ? [new DetailSection("USB4", [new DetailRow("Links and tunnels", "Run as administrator to see these")])]
                : [];
        }

        var rows = new List<DetailRow>();
        if (usb4.CurrentBandwidthDownGbps is double down)
        {
            string lanes = usb4.LanesBonded == true ? "two lanes" : "one lane";
            string rate = usb4.CurrentBandwidthUpGbps is double up && up != down
                ? $"{UsbSpeeds.Gbps(down)} to the device, {UsbSpeeds.Gbps(up)} back"
                : UsbSpeeds.Gbps(down);
            rows.Add(new DetailRow(linkName, $"{rate} (Gen {usb4.LinkGeneration}, {lanes})") { Protocol = UsbProtocol.Usb4 });
        }

        rows.Add(new DetailRow("Carrying now", tunnels.Count == 0 ? "Nothing" : string.Join(", ", tunnels.Select(t => t.Text)),
            "USB4 packs USB 3, PCIe and DisplayPort into one cable. Each one in use is a tunnel."));
        rows.Add(new DetailRow("Built to", usb4.Usb4Version, "Thunderbolt 4 is USB4 1.0 and Thunderbolt 5 is USB4 2.0, each with more of it required."));
        rows.Add(new DetailRow("Firmware", usb4.FirmwareVersion));
        rows.Add(new DetailRow("USB4 chip", usb4.SiliconVendorId is ushort v ? $"{v:X4}:{usb4.SiliconProductId:X4}" : null));
        rows.Add(new DetailRow("Domain", usb4.DomainId is uint domain ? $"0x{domain:X}" : null, "One per USB4 router in the PC."));
        rows.Add(new DetailRow("Topology ID", usb4.TopologyId, "The route from the PC: the port number taken at each hop."));
        return [new DetailSection("USB4", rows)];
    }

    private static IReadOnlyList<DetailSection> DriverSections(IEnumerable<UsbNode> nodes)
    {
        var sections = new List<DetailSection>();
        List<UsbNode> withDriver = nodes.Where(n => n.Pnp is not null).ToList();
        foreach (UsbNode node in withDriver)
        {
            PnpDeviceProperties pnp = node.Pnp!;
            string suffix = withDriver.Count > 1 ? $", {(node.Kind == UsbNodeKind.Usb4DeviceRouter ? "USB4" : UsbSpeeds.IsUsb3(node.Speed) ? "USB 3" : "USB 2")} side" : string.Empty;
            sections.Add(new DetailSection($"Driver{suffix}",
            [
                new DetailRow("Status", pnp.ProblemCode is uint code and not 0 ? $"Code {code}: {DeviceProblem.FromCode(code).Meaning}" : "Working"),
                new DetailRow("Windows calls it", pnp.DeviceDescription),
                new DetailRow("Service", pnp.Service, "The driver that runs this device."),
                new DetailRow("Version", pnp.DriverVersion),
                new DetailRow("Date", pnp.DriverDate),
                new DetailRow("From", pnp.DriverProvider),
                new DetailRow("INF file", pnp.DriverInf, "The setup file it was installed from, in C:\\Windows\\INF."),
            ]));

            if (pnp.DriverStack.Length > 0)
            {
                sections.Add(new DetailSection($"Driver stack{suffix}", pnp.DriverStack
                    .Select((driver, i) => new DetailRow(i == 0 ? "Top" : i == pnp.DriverStack.Length - 1 ? "Bottom" : "Then", driver.Replace(@"\Driver\", string.Empty),
                        i == 0 ? "Requests pass through each driver in order, from the top down." : null)).ToList()));
            }
        }

        return sections;
    }

    private static string? FormatBytes(ulong? bytes)
    {
        const double gigabyte = 1_000_000_000;
        return bytes switch
        {
            null => null,
            >= 1_000_000_000_000 => $"{bytes / (gigabyte * 1000):0.##} TB",
            >= 1_000_000_000 => $"{bytes / gigabyte:0.#} GB",
            _ => $"{bytes / 1_000_000d:0.#} MB",
        };
    }
}

public static class Usb4Names
{
    public static string For(Usb4AdapterKind kind) => kind switch
    {
        Usb4AdapterKind.Pcie => "PCIe",
        Usb4AdapterKind.Usb3 => "USB 3",
        _ => "DisplayPort",
    };
}
