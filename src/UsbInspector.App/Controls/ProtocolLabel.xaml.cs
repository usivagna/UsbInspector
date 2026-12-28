using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UsbInspector.Core.Models;

namespace UsbInspector_App.Controls;

/// <summary>A short label tinted with the colour of the protocol it is about.</summary>
public sealed partial class ProtocolLabel : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(ProtocolLabel),
        new PropertyMetadata(string.Empty, (d, e) => ((ProtocolLabel)d).Label.Text = (string)e.NewValue));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(ProtocolLabel),
        new PropertyMetadata(string.Empty, (d, _) => ((ProtocolLabel)d).UpdateState()));

    public ProtocolLabel()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateState();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>The visual state to use: Usb2, Usb3, Usb4, Pcie, DisplayPort or Idle.</summary>
    public string Kind
    {
        get => (string)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public static string KindOf(UsbProtocol protocol) => protocol == UsbProtocol.Unknown ? nameof(UsbProtocol.Usb2) : protocol.ToString();

    public static string KindOf(Usb4AdapterKind adapter) => adapter.ToString();

    public static string KindOf(Usb4AdapterKind adapter, bool isInUse) => isInUse ? adapter.ToString() : "Idle";

    private void UpdateState()
    {
        if (Kind.Length > 0)
        {
            VisualStateManager.GoToState(this, Kind, useTransitions: false);
        }
    }
}
