using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UsbInspector_App.ViewModels;

namespace UsbInspector_App.Controls;

public sealed partial class Usb4CardView : UserControl
{
    public static readonly DependencyProperty CardProperty = DependencyProperty.Register(
        nameof(Card), typeof(Usb4Card), typeof(Usb4CardView), new PropertyMetadata(null, (d, _) => ((Usb4CardView)d).Show()));

    public Usb4CardView() => InitializeComponent();

    public Usb4Card? Card
    {
        get => (Usb4Card?)GetValue(CardProperty);
        set => SetValue(CardProperty, value);
    }

    private void Show()
    {
        NameText.Text = Card?.Name ?? string.Empty;
        DetailText.Text = Card?.Detail ?? string.Empty;
        DetailText.Visibility = Visible.When(DetailText.Text.Length > 0);
        AdapterList.ItemsSource = Card?.Adapters;
        AdapterList.Visibility = Visible.When(Card?.HasAdapters == true);
        PortList.ItemsSource = Card?.Ports;
        PortList.Visibility = Visible.When(Card?.HasPorts == true);
        LinkList.ItemsSource = Card?.Links;
        RouterButton.Command = Card?.SelectCommand;
        RouterButton.CommandParameter = Card?.Selection;
    }
}
