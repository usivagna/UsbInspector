using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.Storage.Pickers;
using UsbInspector.Core.Interop;
using UsbInspector.Core.Models;
using UsbInspector.Core.Services;

namespace UsbInspector_App.ViewModels;

/// <summary>
/// Owns the current scan and the selection, and derives everything the pages show from them. One selection
/// is shared by every page, so picking a device in a list also picks it on the map.
/// </summary>
public sealed partial class MainPageViewModel : ObservableObject
{
    private const int MaxLogEntries = 200;

    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DeviceWatcher _watcher = new();
    private readonly ConnectionStabilityTracker _stability = new();
    private readonly PortLayoutStore _nameStore = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UsbInspector", "port-layout.json"));
    private readonly DispatcherQueueTimer _rescan;

    private Dictionary<string, PortAssignment> _names = new(StringComparer.OrdinalIgnoreCase);
    private UsbSnapshot? _snapshot;
    private bool _rescanWhenDone;
    private bool _isLeavingFile;
    private bool _namesAreReadable = true;

    public MainPageViewModel()
    {
        try
        {
            _names = _nameStore.Load();
        }
        catch (Exception ex)
        {
            // Saving now would replace a file that may still be recoverable, so naming stays off.
            _namesAreReadable = false;
            ErrorText = $"Your saved socket names couldn't be read: {ex.Message}";
        }

        // Plugging one device in raises a burst of notifications; scan once they settle.
        _rescan = _dispatcher.CreateTimer();
        _rescan.Interval = TimeSpan.FromMilliseconds(800);
        _rescan.IsRepeating = false;
        _rescan.Tick += (_, _) => RescanAfterChange();

        _watcher.DeviceChanged += e => _dispatcher.TryEnqueue(() => OnDeviceEvent(e));
        _watcher.Start();
    }

    /// <summary>Raised on every choice, even of what is already selected, so a closed inspector can open again.</summary>
    public event Action? Selected;

    public ObservableCollection<ActivityItem> Activity { get; } = new();
    public ObservableCollection<string> RawEvents { get; } = new();

    [ObservableProperty] private PhysicalTopology? _topology;
    [ObservableProperty] private PortMap? _map;
    [ObservableProperty] private InspectorContent? _inspector;
    [ObservableProperty] private IReadOnlyList<DeviceListItem> _devices = [];
    [ObservableProperty] private IReadOnlyList<HistoryItem> _history = [];
    [ObservableProperty] private IReadOnlyList<Usb4Card> _usb4Routers = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IssueCount), nameof(HasIssues), nameof(HealthTitle), nameof(HealthDetail), nameof(ScanNotes))]
    private HealthReport? _health;

    [ObservableProperty] private Selection _selection = Selection.ThisPc;
    [ObservableProperty] private bool _showAllPorts;

    [ObservableProperty] private bool _isScanning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorText;

    /// <summary>The latest plug or unplug, offered as a shortcut to the device or socket involved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice), nameof(NoticeText))]
    private DeviceChange? _notice;

    /// <summary>Describes the opened file while a saved snapshot is shown instead of this PC.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewingFile), nameof(IsLive))]
    private string? _fileText;

    public bool HasError => ErrorText is not null;
    public bool HasNotice => Notice is not null;
    public string NoticeText => Notice is { } n ? new ActivityItem(n).Text + ": " + n.Detail : string.Empty;

    /// <summary>The device the notice is about or, once it is unplugged, the socket it was on.</summary>
    public Selection NoticeTarget => Notice switch
    {
        null => Selection.ThisPc,
        { Kind: DeviceChangeKind.Disconnected, Socket.IsStandIn: true } => Selection.ThisPc,
        { Kind: DeviceChangeKind.Disconnected } n => Selection.For(n.Socket),
        { } n => Selection.For(n.Device),
    };

    public bool IsViewingFile => FileText is not null;
    public bool IsLive => !IsViewingFile;

    public bool HasUsb4 => Usb4Routers.Count > 0;

    /// <summary>True when administrator rights would add something this PC actually has.</summary>
    public bool NeedsAdminForUsb4 => IsLive && HasUsb4 && _snapshot?.IsElevated == false;

    public int IssueCount => Health?.IssueCount ?? 0;
    public bool HasIssues => IssueCount > 0;
    public string HealthTitle => IssueCount switch
    {
        _ when Health is null => "Not checked yet",
        0 => "Everything looks fine",
        1 => "1 thing needs attention",
        int n => $"{n} things need attention",
    };

    public string HealthDetail => Topology is null ? string.Empty
        : $"Checked {Text.Count(Topology.AllDevices().Count(), "device")}, including the ones built in to the PC.";

    public string ScanNotes => string.Join(Environment.NewLine, _snapshot?.Warnings ?? []);
    public bool HasScanNotes => ScanNotes.Length > 0;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        _isLeavingFile = IsViewingFile;
        if (IsScanning)
        {
            _rescanWhenDone = true;
            return;
        }

        IsScanning = true;
        try
        {
            do
            {
                _rescanWhenDone = false;
                UsbSnapshot snapshot = await Task.Run(() => new UsbInspectorService().Capture());
                if (IsViewingFile && !_isLeavingFile)
                {
                    continue; // A file was opened during the scan; don't pull the user away from it.
                }

                if (_isLeavingFile)
                {
                    FileText = null;
                    Selection = Selection.ThisPc; // what was selected is in another PC
                }

                Show(snapshot, compareWithPrevious: !_isLeavingFile);
                _isLeavingFile = false;
            }
            while (_rescanWhenDone);
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    public void Select(Selection selection)
    {
        Selection = Topology is null ? selection : selection.UpdatedFor(Topology);
        MarkSelection();
        UpdateInspector();
        Selected?.Invoke();
    }

    public IReadOnlyList<SearchHit> Search(string text) => Topology is null ? [] : SearchHit.Find(Topology, text).Take(12).ToList();

    /// <summary>True when a name given to this socket would still find it after a restart.</summary>
    public bool CanName(PhysicalPort? port) => IsLive && _namesAreReadable && port is { Role: PortRole.External or PortRole.Unconfirmed }
        && port.LogicalPorts.Any(p => p.LabelKey is not null);

    public void NameSocket(PhysicalPort port, ChassisSide side, string label)
    {
        Dictionary<string, PortAssignment> updated = SocketNames.Rename(_names, port, side, label.Trim());
        try
        {
            _nameStore.Save(updated);
            _names = updated;
            ErrorText = null;
            Show(_snapshot!, compareWithPrevious: false);
        }
        catch (Exception ex)
        {
            ErrorText = $"The name couldn't be saved: {ex.Message}";
        }
    }

    partial void OnShowAllPortsChanged(bool value) => RebuildMap();

    private void Show(UsbSnapshot snapshot, bool compareWithPrevious)
    {
        bool isFirst = _snapshot is null;
        PhysicalTopology? previous = Topology;
        _snapshot = snapshot;
        Topology = PhysicalTopologyBuilder.Build(snapshot, IsLive ? _names : null);
        Health = HealthAnalyzer.Analyze(snapshot, Topology);
        Selection = Selection.UpdatedFor(Topology);
        Devices = Topology.AllPorts().SelectMany(p => p.Devices.Select(d => new DeviceListItem(d, p, Topology, Health))).ToList();
        History = snapshot.History.Select(h => new HistoryItem(h)).ToList();
        Usb4Routers = Usb4Card.Build(Topology, SelectCommand);
        OnPropertyChanged(nameof(HasUsb4));
        OnPropertyChanged(nameof(NeedsAdminForUsb4));
        OnPropertyChanged(nameof(HasScanNotes));

        if (compareWithPrevious && !isFirst && previous is not null)
        {
            foreach (DeviceChange change in SnapshotDiff.Compare(previous, Topology))
            {
                Log(new ActivityItem(change));
                Notice = change;
            }
        }

        RebuildMap();
        UpdateInspector();
    }

    private void RebuildMap()
    {
        if (Topology is not null && Health is not null)
        {
            Map = new PortMap(Topology, Health, ShowAllPorts);
            MarkSelection();
        }
    }

    private void MarkSelection()
    {
        Map?.ApplySelection(Selection);
        foreach (Usb4Card router in Usb4Routers)
        {
            router.ApplySelection(Selection);
        }
    }

    private void UpdateInspector()
    {
        if (_snapshot is null || Topology is null || Health is null)
        {
            return;
        }

        // Never leave a removed drive's details on screen: they could be mistaken for the one plugged in now.
        Inspector = new InspectorBuilder(_snapshot, Topology, Health).Build(Selection) ?? new InspectorContent
        {
            Title = Inspector?.Title ?? "Device",
            Subtitle = "No longer connected",
            Glyph = Inspector?.Glyph ?? DeviceGlyphs.Unrecognized,
        };
    }

    private void OnDeviceEvent(UsbDeviceEvent e)
    {
        RawEvents.Insert(0, e.Description);
        Trim(RawEvents);

        if (_stability.Record(e) is int arrivals)
        {
            string name = Topology?.AllDevices().FirstOrDefault(d => d.Device.InstanceIds.Contains(e.InstanceId, StringComparer.OrdinalIgnoreCase)).Device?.Name
                ?? "A USB device";
            Log(new ActivityItem($"{name} keeps reconnecting",
                $"{arrivals} times in the last minute. A loose plug, a worn cable or too little power usually causes this."));
        }

        if (IsLive || _isLeavingFile)
        {
            _rescan.Start();
        }
    }

    private void RescanAfterChange()
    {
        // A file may have been opened since the change; only the user decides to leave it.
        if (IsLive || _isLeavingFile)
        {
            RefreshCommand.Execute(null);
        }
    }

    private void Log(ActivityItem item)
    {
        Activity.Insert(0, item);
        Trim(Activity);
    }

    private static void Trim<T>(ObservableCollection<T> log)
    {
        while (log.Count > MaxLogEntries)
        {
            log.RemoveAt(log.Count - 1);
        }
    }

    [RelayCommand]
    private void CopyReport()
    {
        if (_snapshot is null)
        {
            return;
        }

        CopyText(SnapshotReport.Build(_snapshot, Topology));
    }

    public static void CopyText(string text)
    {
        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(text);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
    }

    [RelayCommand]
    private async Task SaveSnapshotAsync()
    {
        if (_snapshot is null)
        {
            return;
        }

        try
        {
            var picker = new FileSavePicker(App.Window.AppWindow.Id)
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"USB snapshot {DateTime.Now:yyyy-MM-dd HHmm}",
                DefaultFileExtension = ".json",
            };
            picker.FileTypeChoices.Add("USB Inspector snapshot", [".json"]);
            if (await picker.PickSaveFileAsync() is { } file)
            {
                await File.WriteAllTextAsync(file.Path, SnapshotExporter.ToJson(_snapshot));
                ErrorText = null;
            }
        }
        catch (Exception ex)
        {
            ErrorText = $"The snapshot couldn't be saved: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task OpenSnapshotAsync()
    {
        try
        {
            var picker = new FileOpenPicker(App.Window.AppWindow.Id) { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add(".json");
            if (await picker.PickSingleFileAsync() is { } file)
            {
                await OpenFileAsync(file.Path);
            }
        }
        catch (Exception ex)
        {
            ErrorText = $"Windows couldn't show the file picker: {ex.Message}";
        }
    }

    /// <summary>Shows a saved snapshot, from this PC or another, in place of the live view. Returns false if it can't be read.</summary>
    public async Task<bool> OpenFileAsync(string path)
    {
        try
        {
            UsbSnapshot snapshot = await Task.Run(() => SnapshotExporter.FromJson(File.ReadAllText(path)));
            _rescan.Stop();
            _rescanWhenDone = false;
            _isLeavingFile = false;
            FileText = $"You're viewing a snapshot of {UsbDeviceNames.ForPc(snapshot)}, saved {TimeText.Format(snapshot.CapturedAtUtc)}.";
            Notice = null;
            ErrorText = null;
            Selection = Selection.ThisPc;
            Show(snapshot, compareWithPrevious: false);
            return true;
        }
        catch (Exception ex)
        {
            ErrorText = $"{Path.GetFileName(path)} couldn't be opened: {ex.Message}";
            return false;
        }
    }

    [RelayCommand]
    private void RelaunchAsAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = Environment.ProcessPath!, UseShellExecute = true, Verb = "runas" });
            Application.Current.Exit();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // The user said no to the elevation prompt; carry on as before.
        }
    }

    [RelayCommand]
    private void OpenDeviceManager() => OpenShell("devmgmt.msc");

    [RelayCommand]
    private void OpenUsbSettings() => OpenShell("ms-settings:usb");

    private void OpenShell(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ErrorText = $"Windows couldn't open that: {ex.Message}";
        }
    }
}
