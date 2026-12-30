using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UsbInspector_App.ViewModels;

namespace UsbInspector_App.Views;

/// <summary>What the app does while its window is closed or minimized.</summary>
public sealed partial class SettingsView : UserControl
{
    private SettingsViewModel? _viewModel;

    public SettingsView() => InitializeComponent();

    public SettingsViewModel? ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            Bindings.Update();
        }
    }

    private void Test_Click(object sender, RoutedEventArgs e) => _viewModel?.SendTest();

    private void OpenWindowsSettings_Click(object sender, RoutedEventArgs e)
        => _viewModel?.OpenWindowsSettings((string)((FrameworkElement)sender).Tag);
}
