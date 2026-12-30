using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using UsbInspector.Core.Services;
using UsbInspector_App.ViewModels;

namespace UsbInspector_App.Background;

/// <summary>
/// What the app does while its window is closed or minimized: it stays next to the clock and tells the user what is
/// happening.
/// </summary>
internal sealed class BackgroundMode : IDisposable
{
    private readonly MainWindow _window;
    private readonly TrayIcon _tray;
    private readonly Notifier _notifier;
    private readonly BackgroundNotices _notices;
    private readonly SettingsViewModel _settings;
    private readonly DispatcherQueueTimer _lookAgain;
    private bool _isQuitting;

    public BackgroundMode(MainWindow window)
    {
        _window = window;
        _settings = new SettingsViewModel(new AppSettingsStore(Path.Combine(MainPageViewModel.DataFolder, "settings.json")),
            new StartupEntry(Environment.ProcessPath!));
        _notices = new BackgroundNotices(_settings.Current.KnownProblems);

        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        _tray = new TrayIcon(icon, "USB Inspector");
        _tray.OpenRequested += () => Open();
        _tray.SettingsRequested += () =>
        {
            Open();
            _window.Page.ShowSettings();
        };
        _tray.QuitRequested += App.Quit;

        _notifier = new Notifier(_tray, icon);
        _notifier.Selected += target => _window.DispatcherQueue.TryEnqueue(() => Open(target));
        _settings.IsNotificationBlocked = () => _notifier.IsBlocked;
        _settings.TestRequested += () => _notifier.Show(new BackgroundNotice(NoticeKind.Information, "Notifications are working",
            "This is how USB Inspector tells you about USB while its window is closed or minimized.", NoticeTarget.OnMap(Selection.ThisPc)));

        MainPageViewModel viewModel = window.Page.ViewModel;
        _lookAgain = window.DispatcherQueue.CreateTimer();
        _lookAgain.IsRepeating = false;
        _lookAgain.Tick += async (_, _) => await viewModel.ScanAsync();
        viewModel.IsInBackground = () => IsInBackground;
        viewModel.Scanned += OnScanned;
        viewModel.KeepsReconnecting += Notify;
        window.Page.UseSettings(_settings);
        window.AppWindow.Closing += OnClosing;
        window.Closed += (_, _) => Dispose();
        if (_notifier.StartTarget is { } target)
        {
            Open(target);
        }
    }

    private bool IsInBackground => !_window.AppWindow.IsVisible
        || _window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };

    public void Dispose()
    {
        if (!_isQuitting)
        {
            _isQuitting = true;
            _lookAgain.Stop();
            _notifier.Dispose();
            _tray.Dispose();
            SingleInstance.Release();
        }
    }

    private async void Open(NoticeTarget? target = null)
    {
        _window.BringToFront();
        if (target is not null)
        {
            await _window.Page.ShowAsync(target);
        }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_settings.KeepRunning && !_isQuitting)
        {
            args.Cancel = true;
            sender.Hide();
        }
    }

    private void OnScanned(LiveUpdate update)
    {
        _tray.Tip = $"USB Inspector\n{update.After.Health.Summary}";
        IReadOnlyList<BackgroundNotice> notices = _notices.Compose(update, _settings.Current.NotificationLevel);
        _settings.RememberProblems(_notices.KnownProblems);
        if (_notices.LookAgainAt is { } time)
        {
            _lookAgain.Interval = time - update.After.Snapshot.CapturedAtUtc;
            _lookAgain.Start();
        }

        foreach (BackgroundNotice notice in notices)
        {
            Notify(notice);
        }
    }

    private void Notify(BackgroundNotice notice)
    {
        if (IsInBackground && _settings.ShowNotifications)
        {
            _notifier.Show(notice);
        }
    }
}
