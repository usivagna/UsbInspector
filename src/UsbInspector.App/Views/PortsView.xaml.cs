using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UsbInspector_App.Controls;
using UsbInspector_App.ViewModels;

namespace UsbInspector_App.Views;

/// <summary>The wiring diagram: which of Windows' ports meet at which socket, and what is plugged in.</summary>
public sealed partial class PortsView : UserControl
{
    private MainPageViewModel? _viewModel;

    public PortsView() => InitializeComponent();

    public MainPageViewModel? ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            Bindings.Update();
        }
    }

    public static string Headline(PortMap? map) => map?.Headline ?? "Looking at this PC's USB ports…";

    public static double MapMinWidth(PortMap? map) => MapMetrics.MapMinWidth(map?.Controllers.Count ?? 1);

    private void ExtraPorts_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.ShowAllPorts = !ViewModel.ShowAllPorts;
        }
    }

    private void Item_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MapItem item })
        {
            ViewModel?.Select(item.Selection);
        }
    }
}
