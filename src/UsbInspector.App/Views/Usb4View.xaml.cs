using Microsoft.UI.Xaml.Controls;
using UsbInspector_App.ViewModels;

namespace UsbInspector_App.Views;

/// <summary>Routers, links and tunnels, in the spirit of the USB4 domain viewer in Windows Device Portal.</summary>
public sealed partial class Usb4View : UserControl
{
    private MainPageViewModel? _viewModel;

    public Usb4View() => InitializeComponent();

    public MainPageViewModel? ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            Bindings.Update();
        }
    }
}
