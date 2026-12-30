using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

/// <summary>
/// Turns a snapshot into advice. Because it works on the physical topology, it can say which part is at
/// fault: a USB 3 drive running slowly is a cable problem on one socket and a wrong-socket problem on another.
/// </summary>
public static class HealthAnalyzer
{
    private const int Usb2BudgetMilliAmps = 500;
    private const int Usb3BudgetMilliAmps = 900;

    public static HealthReport Analyze(UsbSnapshot snapshot, PhysicalTopology topology) => new(
    [
        new HealthCheck("Recognition", "Everything plugged in was recognized.", CheckRecognition(topology).ToList()),
        new HealthCheck("Drivers", "Every device has a working driver.", CheckDrivers(topology).ToList()),
        new HealthCheck("Speed", "No device is running below the speed it supports.", CheckSpeed(topology).ToList()),
        new HealthCheck("Power", "No power or overcurrent errors.", CheckPower(snapshot, topology).ToList()),
        new HealthCheck("USB-C features", "No accessory reported a USB-C feature that failed to start.", CheckAlternateModes(topology).ToList()),
    ]);

    private static IEnumerable<Finding> CheckRecognition(PhysicalTopology topology)
    {
        foreach (Attachment at in Attached(topology))
        {
            string restart = new Restarting(at.BuiltInTo).Advice;
            (string Title, string Explanation, string NextStep)? text = at.Device.Failure switch
            {
                UsbPortConnectionStatus.DeviceFailedEnumeration => (
                    at.BuiltInTo is null ? $"Windows can't tell what is plugged into {at.Place}" : $"Windows can't identify {at.Subject}",
                    "The device didn't answer when Windows asked what it is.",
                    at.BuiltInTo is null
                        ? "Unplug it and plug it back in. If it happens again, try another cable, then another socket. If it fails everywhere, the device is faulty."
                        : restart),
                UsbPortConnectionStatus.DeviceGeneralFailure => (
                    $"{Capitalize(at.Subject)} failed to start",
                    "Windows detected it but couldn't get it running.",
                    restart),
                UsbPortConnectionStatus.DeviceNotEnoughBandwidth => (
                    $"No bandwidth left for {at.Subject}",
                    $"Other devices on controller {at.Port.LogicalPorts[0].ControllerTag} have reserved it all. Webcams, capture cards and audio interfaces reserve the most.",
                    AlternativeController(topology, at.Port) is { } other
                        ? $"Move one of those devices to {other.Name}, which is on a different controller."
                        : "Unplug one of those devices, or add a USB card with its own controller."),
                UsbPortConnectionStatus.DeviceHubNestedTooDeeply => (
                    $"Too many hubs before {at.Place}",
                    "USB allows at most five hubs between a device and the PC.",
                    "Plug the last hub closer to the PC."),
                UsbPortConnectionStatus.DeviceInLegacyHub => (
                    $"{Capitalize(at.Subject)} is behind a hub that is too old for it",
                    "The hub can't carry the kind of connection the device needs.",
                    "Plug the device directly into the PC."),
                _ => null,
            };
            if (text is { } t)
            {
                yield return new Finding
                {
                    Id = IdFor($"{at.Device.Failure}", at.Device),
                    Severity = FindingSeverity.Problem,
                    Title = t.Title,
                    Explanation = t.Explanation,
                    NextStep = t.NextStep,
                    Node = at.Device.Primary,
                };
            }
        }
    }

    private static IEnumerable<Finding> CheckDrivers(PhysicalTopology topology)
    {
        foreach (Attachment at in Attached(topology))
        {
            foreach (UsbNode node in at.Device.Nodes)
            {
                // When the device itself has failed, its functions fail with it; one finding is enough.
                if (node.Pnp?.ProblemCode is uint code and not 0)
                {
                    yield return Problem(node, at.Device.Name, code, at.BuiltInTo, node.InstanceId ?? at.Device.Id);
                    continue;
                }

                foreach (UsbFunctionInfo function in node.Functions.Where(f => f.ProblemCode is not null))
                {
                    yield return Problem(node, $"{function.Name} ({at.Device.Name})", function.ProblemCode!.Value, at.BuiltInTo,
                        function.InstanceId ?? $"{function.Name} of {node.InstanceId ?? at.Device.Id}");
                }
            }
        }

        static Finding Problem(UsbNode node, string name, uint code, string? builtInTo, string subject)
        {
            DeviceProblem problem = DeviceProblem.FromCode(code, builtInTo);
            bool isTurnedOff = code == 22;
            return new Finding
            {
                Id = $"{(isTurnedOff ? "Disabled" : "Driver")}|{subject}",
                Severity = isTurnedOff ? FindingSeverity.Warning : FindingSeverity.Problem,
                Title = isTurnedOff ? $"{name} is turned off" : $"{name} isn't working",
                Explanation = $"{problem.Meaning.TrimEnd('.')} (Device Manager code {code}).",
                NextStep = problem.NextStep,
                Node = node,
                MayPass = problem.MayPass,
            };
        }
    }

    private static IEnumerable<Finding> CheckSpeed(PhysicalTopology topology)
    {
        foreach (Attachment at in Attached(topology))
        {
            PhysicalDevice device = at.Device;
            if (FindSlowUsb4Link(topology, device) is { } slowLink)
            {
                yield return slowLink;
            }

            // How a built-in part is wired is a design decision nobody can change, so it isn't a fault.
            if (at.BuiltInTo is not null || device.Failure is not null)
            {
                continue;
            }

            // A USB 3 hub is listed twice, once per bus, so judge it by its fastest half.
            UsbSpeed actual = device.Nodes.Max(n => n.Speed);
            UsbSpeed capable = device.Nodes.Max(n => n.CapableSpeed);
            if (actual == UsbSpeed.Unknown || capable <= actual)
            {
                continue;
            }

            if (UsbSpeeds.IsUsb3(actual))
            {
                yield return new Finding
                {
                    Id = IdFor("Usb3Speed", device),
                    Severity = FindingSeverity.Tip,
                    Title = $"{device.Name} could run at {UsbSpeeds.Rate(capable)}",
                    Explanation = $"It is connected at {UsbSpeeds.Rate(actual)}. The socket, a hub or the cable tops out below what the device supports.",
                    NextStep = "Only worth chasing if you need the extra speed: try another USB 3 socket and a cable rated for 10 Gbps.",
                    Node = device.Primary,
                };
                continue;
            }

            (string cause, string fix) = ExplainSlowLink(topology, at.Port, at.Place, device);
            yield return new Finding
            {
                Id = IdFor("Usb2Speed", device),
                Severity = FindingSeverity.Warning,
                Title = $"{device.Name} is running at USB 2 speed",
                Explanation = $"It supports {UsbSpeeds.Rate(capable)} but is connected at {UsbSpeeds.Rate(actual)}. {cause}",
                NextStep = fix,
                Node = device.Primary,
            };
        }
    }

    /// <summary>
    /// A USB4 link settles on what both ends and the cable can do. When it is slower than both ends support,
    /// that leaves the cable.
    /// </summary>
    private static Finding? FindSlowUsb4Link(PhysicalTopology topology, PhysicalDevice device)
    {
        foreach (UsbNode node in device.Nodes.Where(n => n.Kind == UsbNodeKind.Usb4DeviceRouter))
        {
            Usb4PortInfo? near = node.Usb4?.Ports.FirstOrDefault(p => !p.IsDownstream);
            Usb4PortInfo? far = topology.Usb4Routers()
                .Where(r => r.DomainId == node.Usb4?.DomainId)
                .SelectMany(r => r.Ports)
                .FirstOrDefault(p => p.ConnectedTopologyId is not null && p.ConnectedTopologyId == node.Usb4?.TopologyId);
            if (near is not { DownGbps: double down, UpGbps: double up, SupportedGbps: double nearBest } || far?.SupportedGbps is not double farBest)
            {
                continue;
            }

            // Averaged, because a link can lend one direction's lane to the other without losing any speed.
            double actual = (down + up) / 2;
            double best = Math.Min(nearBest, farBest);
            if (actual < best)
            {
                return new Finding
                {
                    Id = IdFor("Usb4Speed", device, node),
                    Severity = FindingSeverity.Warning,
                    Title = $"{device.Name} is linked at {UsbSpeeds.Gbps(actual)}",
                    Explanation = $"It and the port it is plugged into both support {UsbSpeeds.Gbps(best)}, so the cable is the likely cause.",
                    NextStep = $"Use the cable that came with it, or a short one marked {UsbSpeeds.Gbps(best)}. Then check that both plugs are pushed all the way in.",
                    Node = node,
                };
            }
        }

        return null;
    }

    private static (string Cause, string Fix) ExplainSlowLink(
        PhysicalTopology topology, PhysicalPort port, string place, PhysicalDevice device)
    {
        IReadOnlyList<(PhysicalPort Port, PhysicalDevice Device)> path = topology.PathTo(device.Primary);
        if (path.Count > 1 && !UsbSpeeds.IsUsb3(path[^2].Device.Nodes.Max(n => n.Speed)))
        {
            string hub = path[^2].Device.Name;
            return ($"It is plugged into {hub}, which is itself connected at USB 2 speed.", $"Plug it directly into the PC, or fix the connection of {hub} first.");
        }

        if (port.Supports(UsbProtocol.Usb3))
        {
            return ($"{place} supports USB 3, so the cable or an adapter is the likely cause.",
                "Try another cable. Many charging cables only carry USB 2. Then check that the plug is pushed all the way in.");
        }

        PhysicalPort? better = topology.WithRole(PortRole.External).FirstOrDefault(p => p.Supports(UsbProtocol.Usb3) && p.Devices.Count == 0);
        return ($"{place} only has a USB 2 connection.",
            better is not null ? $"Move it to {better.Name}, which is free and supports USB 3." : "Move it to a socket that supports USB 3.");
    }

    private static IEnumerable<Finding> CheckPower(UsbSnapshot snapshot, PhysicalTopology topology)
    {
        foreach (Attachment at in Attached(topology))
        {
            PhysicalDevice device = at.Device;
            if (device.Failure == UsbPortConnectionStatus.DeviceCausedOvercurrent)
            {
                yield return new Finding
                {
                    Id = IdFor($"{device.Failure}", device),
                    Severity = FindingSeverity.Problem,
                    Title = at.BuiltInTo is null ? $"{at.Place} was switched off to protect the PC" : $"Power was cut to {at.Subject}",
                    Explanation = "The device drew more current than it is allowed to.",
                    NextStep = at.BuiltInTo is null
                        ? "Unplug it and check the plug and cable for damage. Restart the PC to turn the socket back on."
                        : new Restarting(at.BuiltInTo).Advice,
                    Node = device.Primary,
                };
            }
            else if (device.Failure == UsbPortConnectionStatus.DeviceNotEnoughPower)
            {
                yield return new Finding
                {
                    Id = IdFor($"{device.Failure}", device),
                    Severity = FindingSeverity.Problem,
                    Title = $"Not enough power for {at.Subject}",
                    Explanation = "It asks for more current than its hub can supply.",
                    NextStep = at.BuiltInTo is null
                        ? "Plug it directly into the PC, or use a hub with its own power supply."
                        : new Restarting(at.BuiltInTo).Advice,
                    Node = device.Primary,
                };
            }

            if (device.IsHub && device.Primary.Power?.SelfPowered == false)
            {
                int budget = UsbSpeeds.IsUsb3(device.Primary.Speed) ? Usb3BudgetMilliAmps : Usb2BudgetMilliAmps;
                int requested = device.Ports.SelectMany(p => p.Devices).Sum(d => d.Nodes.Max(n => n.Power?.RequiredMilliAmps ?? 0));
                if (requested > budget)
                {
                    yield return new Finding
                    {
                        Id = IdFor("HubPower", device),
                        Severity = FindingSeverity.Tip,
                        Title = $"{device.Name} may run short of power",
                        Explanation = $"It has no power supply of its own, so its devices share {budget} mA. Together they ask for up to {requested} mA.",
                        NextStep = "If devices on it drop out, plug the hungriest one into the PC or use a powered hub.",
                        Node = device.Primary,
                    };
                }
            }
        }

        if (snapshot.PowerDelivery?.IsSupplyInadequate == true)
        {
            yield return new Finding
            {
                Id = "Charger",
                Severity = FindingSeverity.Warning,
                Title = "The charger can't keep up with this PC",
                Explanation = "Windows reports that the connected power supply delivers less than the PC needs, so the battery charges slowly or drains.",
                NextStep = "Use the charger that came with the PC, or a USB-C charger and cable with a higher watt rating.",
            };
        }
    }

    private static IEnumerable<Finding> CheckAlternateModes(PhysicalTopology topology)
    {
        foreach ((PhysicalDevice device, _) in topology.AllDevices())
        {
            foreach (UsbNode node in device.Nodes)
            {
                // Snapshots from older versions list the modes without saying how they went.
                List<UsbAltModeInfo> failed = node.UsbC?.AlternateModes.Where(m => m.State is not (null or UsbAltModeInfo.Working)).ToList() ?? [];
                if (failed.Count == 0 || node.UsbC!.AlternateModes.Count > failed.Count)
                {
                    continue;
                }

                string features = string.Join(" or ", failed.Select(m => m.Name ?? "an extra USB-C feature").Distinct());
                yield return new Finding
                {
                    Id = IdFor("AlternateMode", device, node),
                    Severity = FindingSeverity.Warning,
                    Title = $"{device.Name} couldn't start {features}",
                    Explanation = "The accessory needs a USB-C feature that the socket or cable didn't provide. Video adapters and docks depend on these.",
                    NextStep = "Try another USB-C socket, because not all of them support video or Thunderbolt. Then try the cable that came with the accessory.",
                    Node = node,
                };
            }
        }
    }

    /// <summary>A free socket on a different controller, so moving a device there really frees bandwidth.</summary>
    private static PhysicalPort? AlternativeController(PhysicalTopology topology, PhysicalPort port)
        => topology.WithRole(PortRole.External).FirstOrDefault(p => p.Devices.Count == 0
            && !p.LogicalPorts.Select(l => l.ControllerTag).Intersect(port.LogicalPorts.Select(l => l.ControllerTag)).Any());

    /// <summary>A device that Windows couldn't identify is known by its port.</summary>
    private static string IdFor(string check, PhysicalDevice device, UsbNode? node = null)
        => $"{check}|{(node ?? device.Primary).InstanceId ?? device.Id}";

    private static string Capitalize(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>A device and how to talk about it: the port it is on, or what it is part of if it has no plug of its own.</summary>
    private sealed record Attachment(PhysicalPort Port, string Place, PhysicalDevice Device, string? BuiltInTo)
    {
        /// <summary>For use mid-sentence, when the device itself has no name.</summary>
        public string Subject => BuiltInTo switch
        {
            null => $"the device on {Place}",
            Restarting.ThePc => "a device inside the PC",
            _ => $"a part of {BuiltInTo}",
        };
    }

    private static IEnumerable<Attachment> Attached(PhysicalTopology topology)
    {
        return topology.Ports.SelectMany(p => Walk(p, p.Name, Restarting.ThePc));

        static IEnumerable<Attachment> Walk(PhysicalPort port, string place, string container)
        {
            string? builtInTo = port.Role == PortRole.BuiltIn ? container : null;
            foreach (PhysicalDevice device in port.Devices)
            {
                yield return new Attachment(port, place, device, builtInTo);

                // Whatever is built in to a hub that is itself built in to the PC is part of the PC too.
                foreach (Attachment nested in device.Ports.SelectMany(p => Walk(p, $"{p.Name} of {device.Name}", builtInTo ?? device.Name)))
                {
                    yield return nested;
                }
            }
        }
    }
}
