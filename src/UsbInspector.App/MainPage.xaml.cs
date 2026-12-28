using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using UsbInspector_App.ViewModels;

namespace UsbInspector_App;

/// <summary>The app's shell: navigation, search and sharing around the pages and the shared inspector.</summary>
public sealed partial class MainPage : Page
{
    private readonly Dictionary<object, FrameworkElement> _pages;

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
        SizeStates.CurrentStateChanged += (_, e) => InspectorPane.IsPaneOpen = e.NewState == Wide;
        ViewModel.Selected += () => InspectorPane.IsPaneOpen = true;
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainPageViewModel.HasUsb4) && !ViewModel.HasUsb4 && ReferenceEquals(Nav.SelectedItem, Usb4Item))
            {
                Nav.SelectedItem = PortsItem;
            }
        };
        Loaded += OnLoaded;
    }

    public MainPageViewModel ViewModel { get; } = new();

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (App.FileToOpen is not string file || !await ViewModel.OpenFileAsync(file))
        {
            await ViewModel.RefreshCommand.ExecuteAsync(null);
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
    }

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

    private void ShowNotice_Click(object sender, RoutedEventArgs e) => ShowOnMap(ViewModel.NoticeTarget);
}
