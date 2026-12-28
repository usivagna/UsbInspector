using Microsoft.UI.Xaml.Controls;
using UsbInspector_App.ViewModels;

namespace UsbInspector_App.Views;

/// <summary>Every connected device in one table.</summary>
public sealed partial class DevicesView : UserControl
{
    private MainPageViewModel? _viewModel;
    private bool _isSyncing;

    public DevicesView() => InitializeComponent();

    public MainPageViewModel? ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            Bindings.Update();
            if (value is not null)
            {
                value.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName is nameof(MainPageViewModel.Selection) or nameof(MainPageViewModel.Devices))
                    {
                        ShowSelection();
                    }
                };
            }
        }
    }

    public static string Heading(IReadOnlyList<DeviceListItem>? devices) => devices?.Count switch
    {
        null or 0 => "No USB devices connected",
        int n => $"{Text.Count(n, "USB device")} connected",
    };

    private void ShowSelection()
    {
        // The list must follow a selection made elsewhere without reporting it back as a new one.
        _isSyncing = true;
        List.SelectedItem = _viewModel?.Devices.FirstOrDefault(d => d.Selection == _viewModel.Selection);
        _isSyncing = false;
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isSyncing && List.SelectedItem is DeviceListItem item)
        {
            _viewModel?.Select(item.Selection);
        }
    }

    private void List_ItemClick(object sender, ItemClickEventArgs e)
    {
        // Clicking the selected row again doesn't change the list, but the inspector may have been closed since.
        if (e.ClickedItem is DeviceListItem item && item.Selection == _viewModel?.Selection)
        {
            _viewModel.Select(item.Selection);
        }
    }
}
