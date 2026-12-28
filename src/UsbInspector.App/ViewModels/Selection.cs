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
    public Selection UpdatedFor(PhysicalTopology topology)
    {
        IEnumerable<Selection> candidates = Kind switch
        {
            SelectionKind.Socket => topology.AllPorts().Select(For),
            SelectionKind.Device => topology.AllPorts().SelectMany(p => p.Devices).Select(For),
            _ => [],
        };
        return candidates.FirstOrDefault(IsSameAs) ?? this;
    }
}
