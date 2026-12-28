using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using UsbInspector.Core.Models;
using UsbInspector_App.ViewModels;
using Windows.System;

namespace UsbInspector_App.Controls;

/// <summary>Shows everything known about the current selection. Shared by every page.</summary>
public sealed partial class InspectorView : UserControl
{
    private sealed record SideOption(ChassisSide Side, string Text);

    private static readonly List<SideOption> Sides = ChassisSides.All.Select(s => new SideOption(s, ChassisSides.Describe(s))).ToList();

    private MainPageViewModel? _viewModel;
    private PhysicalPort? _socket;

    public InspectorView()
    {
        InitializeComponent();
        SideBox.ItemsSource = Sides;
    }

    public MainPageViewModel? ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            if (value is not null)
            {
                value.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(MainPageViewModel.Inspector))
                    {
                        Show(value.Inspector);
                    }
                };
                Show(value.Inspector);
            }
        }
    }

    public static InfoBarSeverity SeverityOf(FindingSeverity severity) => severity switch
    {
        FindingSeverity.Problem => InfoBarSeverity.Error,
        FindingSeverity.Warning => InfoBarSeverity.Warning,
        _ => InfoBarSeverity.Informational,
    };

    private void Show(InspectorContent? content)
    {
        bool isSameItem = TitleText.Text == content?.Title;
        TitleText.Text = content?.Title ?? string.Empty;
        SubtitleText.Text = content?.Subtitle ?? string.Empty;
        SubtitleText.Visibility = Visible.When(SubtitleText.Text.Length > 0);
        GlyphIcon.Glyph = content?.Glyph ?? string.Empty;
        GlyphIcon.Visibility = Visible.WhenSet(content?.Glyph);

        _socket = content?.Socket;
        SocketShape.Port = _socket;
        SocketShape.Visibility = Visible.WhenSet(_socket);
        NameButton.Visibility = Visible.When(_viewModel?.CanName(_socket) == true);
        NameButton.Content = _socket?.Label is null ? "Name it" : "Rename";

        FindingsList.ItemsSource = content?.Findings;
        FindingsList.Visibility = Visible.WhenAny(content?.Findings.Count ?? 0);
        OverviewList.ItemsSource = content?.Overview;
        DriverList.ItemsSource = content?.Driver;
        TechnicalText.Text = content?.Technical ?? string.Empty;

        DriverTab.Visibility = Visible.When(content?.HasDriver == true);
        TechnicalTab.Visibility = Visible.When(content?.HasTechnical == true);
        Tabs.Visibility = Visible.When(content is { HasDriver: true } or { HasTechnical: true });
        if (Tabs.SelectedItem is null or { Visibility: Visibility.Collapsed })
        {
            Tabs.SelectedItem = OverviewTab;
        }

        if (!isSameItem)
        {
            OverviewPage.ChangeView(null, 0, null, disableAnimation: true);
            DriverPage.ChangeView(null, 0, null, disableAnimation: true);
        }
    }

    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        OverviewPage.Visibility = Visible.When(sender.SelectedItem == OverviewTab);
        DriverPage.Visibility = Visible.When(sender.SelectedItem == DriverTab);
        TechnicalPage.Visibility = Visible.When(sender.SelectedItem == TechnicalTab);
    }

    private void Link_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DetailRow { Target: { } target } })
        {
            _viewModel?.Select(target);
        }
    }

    private void CopyTechnical_Click(object sender, RoutedEventArgs e) => MainPageViewModel.CopyText(TechnicalText.Text);

    private void NameFlyout_Opening(object sender, object e)
    {
        NameBox.Text = _socket?.Label?.Label ?? string.Empty;
        SideBox.SelectedItem = Sides.First(s => s.Side == (_socket?.Label?.Location ?? ChassisSide.Unassigned));
        RemoveNameButton.Visibility = Visible.WhenSet(_socket?.Label);
    }

    private void NameBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            SaveName(((SideOption)SideBox.SelectedItem).Side, NameBox.Text);
        }
    }

    private void SaveName_Click(object sender, RoutedEventArgs e) => SaveName(((SideOption)SideBox.SelectedItem).Side, NameBox.Text);

    private void RemoveName_Click(object sender, RoutedEventArgs e) => SaveName(ChassisSide.Unassigned, string.Empty);

    private void SaveName(ChassisSide side, string name)
    {
        if (_socket is not null)
        {
            _viewModel?.NameSocket(_socket, side, name);
        }

        NameFlyout.Hide();
    }
}
