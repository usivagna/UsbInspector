using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UsbInspector.Core.Models;
using UsbInspector_App.ViewModels;

namespace UsbInspector_App.Views;

/// <summary>What needs attention and what to do about it, plus the checks that passed.</summary>
public sealed partial class HealthView : UserControl
{
    private MainPageViewModel? _viewModel;

    public HealthView() => InitializeComponent();

    /// <summary>Raised when the user asks to see the device a finding is about.</summary>
    public event Action<Selection>? ShowRequested;

    public MainPageViewModel? ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            Bindings.Update();
        }
    }

    private void Show_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Finding { Node: { } node } } && _viewModel?.Topology is { } topology)
        {
            if (topology.PathTo(node).LastOrDefault().Device is { } device)
            {
                ShowRequested?.Invoke(Selection.For(device));
            }
        }
    }
}
