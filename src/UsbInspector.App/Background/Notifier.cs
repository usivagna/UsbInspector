using System.Xml.Linq;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using UsbInspector_App.ViewModels;

namespace UsbInspector_App.Background;

/// <summary>
/// Shows notifications. Windows keeps them in its notification center, but doesn't take any from an app that runs
/// as administrator. The icon next to the clock steps in then.
/// </summary>
internal sealed class Notifier : IDisposable
{
    private const string TargetArgument = "show";

    /// <summary>How much text is sure to fit beside the symbol, where Windows cuts it off after four lines.</summary>
    private const int LongestBesideSymbol = 100;

    private readonly TrayIcon _tray;
    private readonly bool _usesCenter;
    private NoticeTarget? _trayTarget;

    public Notifier(TrayIcon tray, string iconFile)
    {
        _tray = tray;
        _tray.NotificationSelected += () => Selected?.Invoke(_trayTarget);
        try
        {
            if (AppNotificationManager.IsSupported())
            {
                AppNotificationManager.Default.NotificationInvoked += (_, e) => Selected?.Invoke(TargetOf(e));
                AppNotificationManager.Default.Register("USB Inspector", new Uri(iconFile));
                _usesCenter = true;
            }
        }
        catch (Exception)
        {
            // The part of the Windows App Runtime that does this can be missing. The icon still works.
        }
    }

    /// <summary>Raised, on any thread, when the user selects a notification.</summary>
    public event Action<NoticeTarget?>? Selected;

    /// <summary>Where to go if the user started the app by selecting a notification that was left from last time.</summary>
    public NoticeTarget? StartTarget => AskCenter(_ => AppInstance.GetCurrent().GetActivatedEventArgs()
        is { Kind: ExtendedActivationKind.AppNotification, Data: AppNotificationActivatedEventArgs e } ? TargetOf(e) : null);

    /// <summary>True when the user or an administrator turned this app's notifications off in Windows.</summary>
    public bool IsBlocked => AskCenter(center => center.Setting is not (AppNotificationSetting.Enabled or AppNotificationSetting.Unsupported));

    public void Show(BackgroundNotice notice)
    {
        bool isShown = AskCenter(center =>
        {
            center.Show(Build(notice));
            return true;
        });
        if (!isShown)
        {
            // This kind is cut off after four lines, so what to do about a problem can't come last.
            string text = notice switch
            {
                { Details: null } => notice.Text,
                { Kind: NoticeKind.Information } => $"{notice.Text}\n{notice.Details}",
                _ => notice.Details,
            };
            _trayTarget = notice.Target;
            _tray.ShowNotification(notice.Title, text, notice.Kind);
        }
    }

    public void Dispose() => AskCenter(center =>
    {
        center.Unregister();
        return true;
    });

    private static AppNotification Build(BackgroundNotice notice)
    {
        AppNotificationBuilder builder = new AppNotificationBuilder()
            .AddArgument(TargetArgument, notice.Target.Encode())
            .AddText(notice.Title);
        if (notice.Kind == NoticeKind.Information)
        {
            builder.MuteAudio(); // Windows has its own sound for plugging and unplugging.
        }

        // Below the symbol there is room for everything. What to do about a problem stands out there.
        var below = new List<XElement>();
        if (notice.Text.Length <= LongestBesideSymbol && !notice.Text.Contains('\n'))
        {
            builder.AddText(notice.Text);
        }
        else
        {
            below.Add(Paragraph(notice.Text, "captionSubtle"));
        }

        if (notice.Details is not null)
        {
            below.Add(Paragraph(notice.Details, notice.Kind == NoticeKind.Information ? "captionSubtle" : "caption"));
        }

        // The builder doesn't know about the part below, and fails if there is an apostrophe in the path of a picture.
        // Windows, for its part, doesn't find the picture if the accents in its path are escaped.
        XElement toast = XElement.Parse(builder.BuildNotification().Payload);
        var symbol = new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Notifications", $"{notice.Kind}.png"));
        toast.Descendants("binding").Single().Add(
            new XElement("image", new XAttribute("placement", "appLogoOverride"), new XAttribute("src", symbol.ToString()), new XAttribute("alt", notice.Kind)),
            below.Count > 0 ? new XElement("group", new XElement("subgroup", below)) : null);
        return new AppNotification(toast.ToString(SaveOptions.DisableFormatting));

        static XElement Paragraph(string text, string style)
            => new("text", new XAttribute("hint-wrap", "true"), new XAttribute("hint-style", style), text);
    }

    /// <summary>
    /// Asks something of the notification center, or gives back nothing if it isn't there. The Windows service behind
    /// it can be turned off or restart at any time, which is no reason for the app to end.
    /// </summary>
    private T? AskCenter<T>(Func<AppNotificationManager, T> question)
    {
        try
        {
            return _usesCenter ? question(AppNotificationManager.Default) : default;
        }
        catch (Exception)
        {
            return default;
        }
    }

    private static NoticeTarget? TargetOf(AppNotificationActivatedEventArgs e)
        => NoticeTarget.Decode(e.Arguments.TryGetValue(TargetArgument, out string? target) ? target : null);
}
