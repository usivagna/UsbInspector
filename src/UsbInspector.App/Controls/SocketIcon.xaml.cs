using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UsbInspector.Core.Models;

namespace UsbInspector_App.Controls;

public sealed partial class SocketIcon : UserControl
{
    public static readonly DependencyProperty PortProperty = DependencyProperty.Register(
        nameof(Port), typeof(PhysicalPort), typeof(SocketIcon), new PropertyMetadata(null, (d, _) => ((SocketIcon)d).UpdateState()));

    public SocketIcon()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateState();
    }

    public PhysicalPort? Port
    {
        get => (PhysicalPort?)GetValue(PortProperty);
        set => SetValue(PortProperty, value);
    }

    private void UpdateState()
    {
        if (Port is not { } port)
        {
            return;
        }

        string shape = port.Role switch
        {
            PortRole.BuiltIn => "BuiltIn",
            PortRole.Unconfirmed or PortRole.Unused => "Unknown",
            _ => port.IsTypeC ? "TypeC" : "Rectangular",
        };
        string speed = port.Supports(UsbProtocol.Usb4) ? "Fabric" : port.Supports(UsbProtocol.Usb3) ? "Fast" : "Slow";
        VisualStateManager.GoToState(this, shape, useTransitions: false);
        VisualStateManager.GoToState(this, speed, useTransitions: false);
    }
}
