using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.Storage.Pickers;
using Microsoft.Windows.System.Power;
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

    /// <summary>How long USB has to be quiet before a scan, and when to stop waiting for a device that never settles.</summary>
    private static readonly TimeSpan SettlingTime = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan SettlingTimeInBackground = TimeSpan.FromMilliseconds(2500);
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LongestInstall = TimeSpan.FromMinutes(1);

    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DeviceWatcher _watcher = new();
    private readonly ConnectionStabilityTracker _stability = new();
    private readonly PortLayoutStore _nameStore = new(Path.Combine(DataFolder, "port-layout.json"));
    private readonly DispatcherQueueTimer _rescan;

    private readonly List<UsbDeviceEvent> _eventsSinceScan = new();

    /// <summary>Each device, with the hubs it is behind, from the last scan it was in. By its instance ID and those of its parts.</summary>
    private readonly Dictionary<string, IReadOnlyList<PhysicalDevice>> _lastSeen = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, PortAssignment> _names = new(StringComparer.OrdinalIgnoreCase);
    private UsbSnapshot? _snapshot;

    /// <summary>The last scan of this PC, which a saved snapshot may be covering.</summary>
    private ScanResult? _live;
    private DateTimeOffset _waitingSince;
    private DateTime _today = DateTime.Today;
    private Task _scan = Task.CompletedTask;
    private bool _rescanWhenDone;
    private bool _isInstalling;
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

        _rescan = _dispatcher.CreateTimer();
        _rescan.IsRepeating = false;
        _rescan.Tick += async (_, _) => await ScanOnceInstalledAsync();

        _watcher.DeviceChanged += e => _dispatcher.TryEnqueue(() => OnDeviceEvent(e));
        _watcher.Start();

        try
        {
            // A charger too weak for the PC is a problem, but plugging one in isn't always a USB event.
            PowerManager.PowerSupplyStatusChanged += (_, _) => _dispatcher.TryEnqueue(ScanOnceSettled);
        }
        catch (Exception)
        {
            // Then the charger is only looked at when something happens on USB.
        }
    }

    /// <summary>Where everything the user has set up is kept.</summary>
    public static string DataFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UsbInspector");

    /// <summary>Raised on every choice, even of what is already selected, so a closed inspector can open again.</summary>
    public event Action? Selected;

    /// <summary>Raised after every scan of this PC, even while a saved snapshot is on screen.</summary>
    public event Action<LiveUpdate>? Scanned;

    /// <summary>Raised when a device starts to look faulty in a way that no scan can show.</summary>
    public event Action<BackgroundNotice>? KeepsReconnecting;

    /// <summary>
    /// Whether the window is out of sight. Nobody is waiting for the map then, so scans hold off until a dock and
    /// everything on it is ready.
    /// </summary>
    public Func<bool> IsInBackground { get; set; } = () => false;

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

    public Selection NoticeSelection => Notice is { } n ? NoticeTarget.For(n).Selection : Selection.ThisPc;

    public bool IsViewingFile => FileText is not null;
    public bool IsLive => !IsViewingFile;

    public bool HasUsb4 => Usb4Routers.Count > 0;

    /// <summary>True when administrator rights would add something this PC actually has.</summary>
    public bool NeedsAdminForUsb4 => IsLive && HasUsb4 && _snapshot?.IsElevated == false;

    public int IssueCount => Health?.IssueCount ?? 0;
    public bool HasIssues => IssueCount > 0;
    public string HealthTitle => Health?.Summary ?? "Not checked yet";

    public string HealthDetail => Topology is null ? string.Empty
        : $"Checked {Text.Count(Topology.AllDevices().Count(), "device")}, including the ones built in to the PC.";

    public string ScanNotes => string.Join(Environment.NewLine, _snapshot?.Warnings ?? []);
    public bool HasScanNotes => ScanNotes.Length > 0;

    [RelayCommand]
    private Task RefreshAsync()
    {
        _isLeavingFile = IsViewingFile;
        return ScanAsync();
    }

    /// <summary>
    /// Scans this PC. A saved snapshot stays on screen, because only the user decides to leave it, but what is
    /// going on in this PC is kept track of all the same. When a scan is running already, another one follows it.
    /// </summary>
    public Task ScanAsync()
    {
        IsScanning = IsLive || _isLeavingFile;
        _rescanWhenDone = !_scan.IsCompleted;
        return _rescanWhenDone ? _scan : _scan = ScanUntilCurrentAsync();
    }

    private async Task ScanUntilCurrentAsync()
    {
        try
        {
            do
            {
                _rescanWhenDone = false;
                UsbDeviceEvent[] events = [.. _eventsSinceScan];
                _eventsSinceScan.Clear();
                ScanResult scan = Track(await Task.Run(() => new UsbInspectorService().Capture()), events);
                if (IsViewingFile && !_isLeavingFile)
                {
                    continue;
                }

                if (_isLeavingFile)
                {
                    FileText = null;
                    Selection = Selection.ThisPc; // what was selected is in another PC
                }

                Show(scan);
                _isLeavingFile = false;
            }
            while (_rescanWhenDone);
        }
        finally
        {
            IsScanning = false;
        }
    }

    /// <summary>Works out what a scan of this PC found and what has changed since the last one.</summary>
    private ScanResult Track(UsbSnapshot snapshot, IReadOnlyList<UsbDeviceEvent> events)
    {
        ScanResult? before = _live;
        var after = ScanResult.From(snapshot, _names);
        if (snapshot.HostControllers.Count == 0 && before?.Snapshot.HostControllers.Count > 0)
        {
            return after; // The scan failed. That doesn't mean everything was unplugged.
        }

        _live = after;
        foreach ((PhysicalDevice device, _) in after.Topology.AllDevices())
        {
            IReadOnlyList<PhysicalDevice> path = after.Topology.PathTo(device.Primary).Select(p => p.Device).ToList();
            foreach (string id in device.InstanceIdsWithParts)
            {
                _lastSeen[id] = path;
            }
        }

        IReadOnlyList<DeviceChange> changes = before is null ? [] : SnapshotDiff.Compare(before.Topology, after.Topology, events);
        foreach (DeviceChange change in changes)
        {
            Log(new ActivityItem(change));
            if (IsLive)
            {
                Notice = change;
            }
        }

        Scanned?.Invoke(new LiveUpdate(before, after,
            changes.Where(c => !c.Device.InstanceIds.Any(IsUnstable)).ToList(),
            events.Where(e => !IsUnstable(e.InstanceId)).ToList()));
        return after;
    }

    /// <summary>True for a device that keeps reconnecting, and for everything on a hub that does.</summary>
    private bool IsUnstable(string? instanceId) => instanceId is not null
        && (_stability.IsUnstable(instanceId, DateTimeOffset.UtcNow)
            || PathTo(instanceId).SelectMany(d => d.InstanceIds).Any(id => _stability.IsUnstable(id, DateTimeOffset.UtcNow)));

    private IReadOnlyList<PhysicalDevice> PathTo(string instanceId) => _lastSeen.GetValueOrDefault(instanceId) ?? [];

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
            Show(Track(_snapshot!, []));
        }
        catch (Exception ex)
        {
            ErrorText = $"The name couldn't be saved: {ex.Message}";
        }
    }

    partial void OnShowAllPortsChanged(bool value) => RebuildMap();

    private void Show(ScanResult scan)
    {
        (_snapshot, Topology, Health) = scan;
        Selection = Selection.UpdatedFor(Topology);
        Devices = Topology.AllPorts().SelectMany(p => p.Devices.Select(d => new DeviceListItem(d, p, Topology, Health))).ToList();
        History = _snapshot.History.Select(h => new HistoryItem(h)).ToList();
        Usb4Routers = Usb4Card.Build(Topology, SelectCommand);
        OnPropertyChanged(nameof(HasUsb4));
        OnPropertyChanged(nameof(NeedsAdminForUsb4));
        OnPropertyChanged(nameof(HasScanNotes));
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
        _eventsSinceScan.Add(e);
        CheckStability(e);
        ScanOnceSettled();
    }

    private void CheckStability(UsbDeviceEvent e)
    {
        bool isTold = IsUnstable(e.InstanceId);
        if (_stability.Record(e) is not int arrivals)
        {
            return;
        }

        IReadOnlyList<PhysicalDevice> path = PathTo(e.InstanceId!);
        if (path.SkipLast(1).SelectMany(hub => hub.InstanceIds).Any(IsUnstable))
        {
            return; // A hub that drops out takes everything on it along, so the hub is to blame.
        }

        var item = new ActivityItem($"{path.LastOrDefault()?.Name ?? "A USB device"} keeps reconnecting",
            $"{arrivals} times in the last minute. A loose plug, a worn cable or too little power usually causes this.");
        Log(item);
        if (!isTold)
        {
            Selection target = path.Count > 0 ? Selection.For(path[^1]) : Selection.ThisPc;
            KeepsReconnecting?.Invoke(new BackgroundNotice(NoticeKind.Warning, item.Text, item.Detail, NoticeTarget.OnMap(target)));
        }
    }

    /// <summary>Plugging one device in raises a burst of notifications, so this waits for the last of them.</summary>
    private void ScanOnceSettled()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (!_rescan.IsRunning)
        {
            _waitingSince = now;
        }
        else if (now - _waitingSince > (_isInstalling ? LongestInstall : LongestWait))
        {
            return;
        }

        _rescan.Interval = IsInBackground() ? SettlingTimeInBackground : SettlingTime;
        _rescan.Start();
    }

    /// <summary>
    /// Scans, unless Windows is still installing something and nobody is watching: a new device would be announced
    /// as one that doesn't work.
    /// </summary>
    private Task ScanOnceInstalledAsync()
    {
        _isInstalling = IsInBackground() && DateTimeOffset.UtcNow - _waitingSince < LongestInstall && DeviceWatcher.IsInstalling;
        if (_isInstalling)
        {
            _rescan.Start();
            return Task.CompletedTask;
        }

        return ScanAsync();
    }

    /// <summary>Has the activity list show the day of anything that is no longer from today.</summary>
    public void UpdateDates()
    {
        if (_today != DateTime.Today)
        {
            _today = DateTime.Today;
            for (int i = 0; i < Activity.Count; i++)
            {
                Activity[i] = Activity[i];
            }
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
            _isLeavingFile = false;
            FileText = $"You're viewing a snapshot of {UsbDeviceNames.ForPc(snapshot)}, saved {TimeText.Format(snapshot.CapturedAtUtc)}.";
            Notice = null;
            ErrorText = null;
            Selection = Selection.ThisPc;
            Show(ScanResult.From(snapshot));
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
            App.Quit();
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
