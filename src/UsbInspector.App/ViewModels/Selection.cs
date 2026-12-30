using UsbInspector.Core.Models;

namespace UsbInspector_App.ViewModels;

public enum SelectionKind
{
    ThisPc,
    Controller,
    Socket,
    Device,
}

/// <summary>
/// What the inspector is showing, held by stable identity rather than by object, so the selection
/// survives a rescan and can be recognized as gone when the device is unplugged.
/// </summary>
public sealed record Selection(SelectionKind Kind, string Key)
{
    public static Selection ThisPc { get; } = new(SelectionKind.ThisPc, string.Empty);

    public static Selection For(UsbControllerRef controller) => new(SelectionKind.Controller, controller.Node.InstanceId ?? controller.Tag);

    public static Selection For(PhysicalPort port) => new(SelectionKind.Socket, port.Id);

    public static Selection For(PhysicalDevice device) => new(SelectionKind.Device, device.Id);

    /// <summary>True when both mean the same socket or device, even if one scan knows it by more IDs than the other.</summary>
    public bool IsSameAs(Selection other) => Kind == other.Kind && PhysicalPort.SharesId(Key, other.Key);

    /// <summary>This selection as another scan identifies it, or unchanged when the item isn't there.</summary>
    public Selection UpdatedFor(PhysicalTopology topology) => FindIn(topology) ?? this;

    /// <summary>This selection as another scan identifies it, or null when the item isn't there.</summary>
    public Selection? FindIn(PhysicalTopology topology)
    {
        return Kind switch
        {
            SelectionKind.Socket => topology.AllPorts().Select(For).FirstOrDefault(IsSameAs),
            SelectionKind.Device => topology.AllDevices().Select(d => For(d.Device)).FirstOrDefault(IsSameAs) ?? FindByPort(),
            _ => this,
        };

        // A device that was selected before Windows had installed it has an ID of its own now.
        Selection? FindByPort() => topology.AllDevices().Where(d => PhysicalPort.SharesId(PhysicalPort.JoinIds(d.Device.PortIds), Key))
            .Select(d => For(d.Device)).FirstOrDefault();
    }
}
