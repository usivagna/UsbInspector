using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using UsbInspector_App.ViewModels;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace UsbInspector_App.Background;

/// <summary>
/// The icon next to the clock, with its menu. It belongs to a hidden window, which is also how another copy of the
/// app, the setup program and Windows itself reach this one.
/// </summary>
internal sealed unsafe class TrayIcon : IDisposable
{
    /// <summary>What the hidden window can be found by.</summary>
    public const string WindowClass = "UsbInspector.Tray";

    /// <summary>Asks the app to show its window.</summary>
    public const uint OpenMessage = PInvoke.WM_APP + 1;

    private const uint IconMessage = PInvoke.WM_APP + 2;
    private const uint NIN_KEYSELECT = PInvoke.NIN_SELECT | 1; // missing from the metadata

    private static TrayIcon? s_current;

    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _retry;
    private readonly uint _taskbarCreated = PInvoke.RegisterWindowMessage("TaskbarCreated");
    private readonly HWND _window;
    private readonly HICON _icon;
    private string _tip;

    public TrayIcon(string iconFile, string tip)
    {
        _tip = tip;
        _icon = LoadIcon(iconFile);
        _retry = _dispatcher.CreateTimer();
        _retry.Interval = TimeSpan.FromSeconds(3);
        _retry.IsRepeating = false;
        _retry.Tick += (_, _) => Add();

        s_current = this;
        fixed (char* name = WindowClass)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &OnMessage,
                hInstance = (HINSTANCE)NativeLibrary.GetMainProgramHandle(),
                lpszClassName = name,
            };
            PInvoke.RegisterClassEx(windowClass);

            // Never shown, but not a message-only window either: those don't hear about a new taskbar or a shutdown.
            _window = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW, name, name, default, 0, 0, 0, 0, default, default, windowClass.hInstance);
        }

        // Windows keeps these from an app that runs as administrator unless it asks for them.
        PInvoke.ChangeWindowMessageFilterEx(_window, _taskbarCreated, WINDOW_MESSAGE_FILTER_ACTION.MSGFLT_ALLOW);
        PInvoke.ChangeWindowMessageFilterEx(_window, OpenMessage, WINDOW_MESSAGE_FILTER_ACTION.MSGFLT_ALLOW);
        Add();
    }

    public event Action? OpenRequested;
    public event Action? SettingsRequested;
    public event Action? QuitRequested;
    public event Action? NotificationSelected;

    /// <summary>What the icon says when the user points at it.</summary>
    public string Tip
    {
        get => _tip;
        set
        {
            _tip = value;
            Update(Data(NOTIFY_ICON_DATA_FLAGS.NIF_TIP | NOTIFY_ICON_DATA_FLAGS.NIF_SHOWTIP));
        }
    }

    /// <summary>Shows a notification that comes from the icon. Windows forgets it once it has been on screen.</summary>
    public void ShowNotification(string title, string text, NoticeKind kind)
    {
        NOTIFYICONDATAW data = Data(NOTIFY_ICON_DATA_FLAGS.NIF_INFO);
        data.szInfoTitle = Shorten(title, 63);
        data.szInfo = Shorten(text, 255);
        data.dwInfoFlags = NOTIFY_ICON_INFOTIP_FLAGS.NIIF_LARGE_ICON | kind switch
        {
            NoticeKind.Problem => NOTIFY_ICON_INFOTIP_FLAGS.NIIF_ERROR,
            NoticeKind.Warning => NOTIFY_ICON_INFOTIP_FLAGS.NIIF_WARNING,
            _ => NOTIFY_ICON_INFOTIP_FLAGS.NIIF_INFO | NOTIFY_ICON_INFOTIP_FLAGS.NIIF_NOSOUND,
        };
        Update(data);
    }

    public void Dispose()
    {
        _retry.Stop();
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, Data(default));
        PInvoke.DestroyWindow(_window);
        s_current = null;
    }

    private void Add()
    {
        NOTIFYICONDATAW data = Data(NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE | NOTIFY_ICON_DATA_FLAGS.NIF_ICON
            | NOTIFY_ICON_DATA_FLAGS.NIF_TIP | NOTIFY_ICON_DATA_FLAGS.NIF_SHOWTIP);
        if (!Update(data, NOTIFY_ICON_MESSAGE.NIM_ADD) && !Update(data))
        {
            _retry.Start(); // The taskbar can be too busy to answer right after sign-in.
            return;
        }

        data.Anonymous.uVersion = PInvoke.NOTIFYICON_VERSION_4;
        Update(data, NOTIFY_ICON_MESSAGE.NIM_SETVERSION);
    }

    private static bool Update(NOTIFYICONDATAW data, NOTIFY_ICON_MESSAGE message = NOTIFY_ICON_MESSAGE.NIM_MODIFY)
        => PInvoke.Shell_NotifyIcon(message, data);

    private NOTIFYICONDATAW Data(NOTIFY_ICON_DATA_FLAGS flags) => new()
    {
        cbSize = (uint)sizeof(NOTIFYICONDATAW),
        hWnd = _window,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = IconMessage,
        hIcon = _icon,
        szTip = Shorten(_tip, 127),
    };

    private void ShowMenu(int x, int y)
    {
        const int open = 1, settings = 2, quit = 3;
        using DestroyMenuSafeHandle menu = PInvoke.CreatePopupMenu_SafeHandle();
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, open, "&Open USB Inspector");
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, settings, "&Settings");
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, null);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, quit, "&Quit");
        PInvoke.SetMenuDefaultItem(menu, open, 0);

        // Without the calls around it, the menu wouldn't go away when the user clicks somewhere else.
        PInvoke.SetForegroundWindow(_window);
        BOOL choice = PInvoke.TrackPopupMenu(menu, TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD | TRACK_POPUP_MENU_FLAGS.TPM_NONOTIFY
            | TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON, x, y, _window, null);
        PInvoke.PostMessage(_window, PInvoke.WM_NULL, 0, 0);

        Raise(choice.Value switch
        {
            open => OpenRequested,
            settings => SettingsRequested,
            quit => QuitRequested,
            _ => null,
        });
    }

    private void Raise(Action? handlers)
    {
        if (handlers is not null)
        {
            _dispatcher.TryEnqueue(() => handlers());
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT OnMessage(HWND window, uint message, WPARAM wParam, LPARAM lParam)
        => s_current?.Handle(message, wParam, lParam) == true ? default : PInvoke.DefWindowProc(window, message, wParam, lParam);

    private bool Handle(uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case IconMessage:
                switch ((uint)lParam.Value & 0xFFFF)
                {
                    case PInvoke.NIN_SELECT or NIN_KEYSELECT:
                        Raise(OpenRequested);
                        break;
                    case PInvoke.WM_CONTEXTMENU:
                        ShowMenu((short)wParam.Value, (short)(wParam.Value >> 16));
                        break;
                    case PInvoke.NIN_BALLOONUSERCLICK:
                        Raise(NotificationSelected);
                        break;
                }

                return true;
            case OpenMessage:
                Raise(OpenRequested);
                return true;
            case PInvoke.WM_CLOSE:
                Raise(QuitRequested);
                return true;
            case PInvoke.WM_ENDSESSION when wParam.Value != 0:
                // Windows is shutting down, or a setup program needs the app's files. There may be no time after this.
                QuitRequested?.Invoke();
                return true;
            case var _ when message == _taskbarCreated:
                Add();
                return true;
            default:
                return false;
        }
    }

    private static HICON LoadIcon(string file)
    {
        int pixels = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSMICON);
        fixed (char* path = file)
        {
            return (HICON)PInvoke.LoadImage(default, path, GDI_IMAGE_TYPE.IMAGE_ICON, pixels, pixels, IMAGE_FLAGS.LR_LOADFROMFILE).Value;
        }
    }

    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..(length - 1)].TrimEnd() + "…";
}
