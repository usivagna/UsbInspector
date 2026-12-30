using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using UsbInspector_App.ViewModels;

namespace UsbInspector_App;

/// <summary>The app's shell: navigation, search and sharing around the pages and the shared inspector.</summary>
public sealed partial class MainPage : Page
{
    private readonly Dictionary<object, FrameworkElement> _pages;
    private Task? _start;

    public MainPage()
    {
        InitializeComponent();
        PortsPage.ViewModel = ViewModel;
        DevicesPage.ViewModel = ViewModel;
        Usb4Page.ViewModel = ViewModel;
        HealthPage.ViewModel = ViewModel;
        ActivityPage.ViewModel = ViewModel;
        Inspector.ViewModel = ViewModel;

        _pages = new()
        {
            [PortsItem] = PortsPage,
            [DevicesItem] = DevicesPage,
            [Usb4Item] = Usb4Page,
            [HealthItem] = HealthPage,
            [ActivityItem] = ActivityPage,
        };

        HealthPage.ShowRequested += ShowOnMap;

        // In a narrow window the inspector is a drawer that starts closed, so choosing something has to open it.
        // This can't be a visual state setter: closing the drawer by hand would outlive a return to a wide window.
        SizeStates.CurrentStateChanged += (_, _) => UpdateInspectorPane();
        ViewModel.Selected += () => InspectorPane.IsPaneOpen = true;
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainPageViewModel.HasUsb4) && !ViewModel.HasUsb4 && ReferenceEquals(Nav.SelectedItem, Usb4Item))
            {
                Nav.SelectedItem = PortsItem;
            }
        };
        Loaded += async (_, _) => await StartAsync();
    }

    public MainPageViewModel ViewModel { get; } = new();

    private bool IsShowingSettings => SettingsPage.Visibility == Visibility.Visible;

    /// <summary>Takes the first scan. In the background that happens before the page is ever seen.</summary>
    public Task StartAsync() => _start ??= StartOnceAsync();

    private async Task StartOnceAsync()
    {
        if (App.FileToOpen is string file)
        {
            await ViewModel.OpenFileAsync(file);
        }

        await ViewModel.ScanAsync();
    }

    /// <summary>Adds the Settings page. Only the copy of the app that runs in the background has one.</summary>
    public void UseSettings(SettingsViewModel settings)
    {
        SettingsPage.ViewModel = settings;
        Nav.IsSettingsVisible = true;
    }

    public void ShowSettings() => WhenLoaded(() => Nav.SelectedItem = Nav.SettingsItem);

    /// <summary>Goes to what a notification was about. That is always this PC, even if a saved snapshot is on screen.</summary>
    public async Task ShowAsync(NoticeTarget target)
    {
        await StartAsync();
        if (ViewModel.IsViewingFile)
        {
            await ViewModel.RefreshCommand.ExecuteAsync(null);
        }

        WhenLoaded(() =>
        {
            if (target.Page == NoticePage.Map && target.Selection.FindIn(ViewModel.Topology!) is { } selection)
            {
                ShowOnMap(selection);
            }
            else
            {
                // What is no longer there can't be on the map, but the activity list tells what became of it.
                Nav.SelectedItem = target.Page == NoticePage.Health ? HealthItem : ActivityItem;
            }
        });
    }

    /// <summary>What can be changed elsewhere, or by time going by, is looked at again when the user comes back.</summary>
    public void OnReturned()
    {
        ViewModel.UpdateDates();
        SettingsPage.ViewModel?.Refresh();
    }

    private void WhenLoaded(Action action)
    {
        if (IsLoaded)
        {
            action();
            return;
        }

        Loaded += OnLoaded;

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            action();
        }
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_pages is null || sender.SelectedItem is null)
        {
            return;
        }

        foreach ((object item, FrameworkElement page) in _pages)
        {
            page.Visibility = item == sender.SelectedItem ? Visibility.Visible : Visibility.Collapsed;
        }

        if (args.IsSettingsSelected != IsShowingSettings)
        {
            SettingsPage.Visibility = args.IsSettingsSelected ? Visibility.Visible : Visibility.Collapsed;
            UpdateInspectorPane();
        }
    }

    /// <summary>Settings are about the app, so there is nothing to inspect next to them.</summary>
    private void UpdateInspectorPane() => InspectorPane.IsPaneOpen = SizeStates.CurrentState == Wide && !IsShowingSettings;

    private void ShowOnMap(Selection selection)
    {
        Nav.SelectedItem = PortsItem;
        ViewModel.Select(selection);
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            IReadOnlyList<SearchHit> hits = ViewModel.Search(sender.Text);
            sender.ItemsSource = hits.Count > 0 || sender.Text.Trim().Length == 0
                ? hits
                : new[] { new SearchHit("Nothing found", "Try a name, drive letter, COM port or USB ID", DeviceGlyphs.Unrecognized, Selection.ThisPc) };
        }
    }

    private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        SearchHit? hit = args.ChosenSuggestion as SearchHit ?? ViewModel.Search(args.QueryText).FirstOrDefault();
        if (hit is not null && hit.Selection != Selection.ThisPc)
        {
            ShowOnMap(hit.Selection);
        }
    }

    private void Find_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        => args.Handled = SearchBox.Focus(FocusState.Keyboard);

    private void Refresh_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.RefreshCommand.Execute(null);
    }

    private void Details_Click(object sender, RoutedEventArgs e) => InspectorPane.IsPaneOpen = true;

    private void Error_Closed(InfoBar sender, InfoBarClosedEventArgs args) => ViewModel.ErrorText = null;

    private void Notice_Closed(InfoBar sender, InfoBarClosedEventArgs args) => ViewModel.Notice = null;

    private void ShowNotice_Click(object sender, RoutedEventArgs e) => ShowOnMap(ViewModel.NoticeSelection);
}
