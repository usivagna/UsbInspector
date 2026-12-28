using Microsoft.UI.Xaml.Controls;
using UsbInspector_App.ViewModels;

namespace UsbInspector_App.Views;

/// <summary>What was plugged in and out while the app was open, and everything Windows remembers from before.</summary>
public sealed partial class ActivityView : UserControl
{
    private MainPageViewModel? _viewModel;

    public ActivityView() => InitializeComponent();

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
