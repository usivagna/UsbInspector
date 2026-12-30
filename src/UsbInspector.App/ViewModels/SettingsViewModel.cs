using System.ComponentModel;
using System.Diagnostics;
using UsbInspector.Core.Models;
using UsbInspector.Core.Services;

namespace UsbInspector_App.ViewModels;

/// <summary>What the user wants the app to do while its window is closed or minimized. Every choice is saved at once.</summary>
public sealed class SettingsViewModel(AppSettingsStore store, StartupEntry startup) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised when the user wants to see a notification.</summary>
    public event Action? TestRequested;

    public AppSettings Current { get; private set; } = store.Load();

    public bool KeepRunning
    {
        get => Current.KeepRunning;
        set => Save(Current with { KeepRunning = value });
    }

    public bool StartAtSignIn
    {
        get => startup.IsOn;
        set
        {
            if (value == startup.IsOn)
            {
                return;
            }

            try
            {
                startup.Set(value);
                ErrorText = null;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                Fail($"That couldn't be saved: {ex.Message}");
                return;
            }

            // Without this, the app would be gone for the day the first time its window is closed.
            Save(value ? Current with { KeepRunning = true } : Current);
        }
    }

    /// <summary>True when Windows ignores the choice to start at sign-in, because the user turned that off there.</summary>
    public bool IsStartupBlocked => startup.IsOn && startup.IsBlocked;

    public bool ShowNotifications
    {
        get => Current.ShowNotifications;
        set => Save(Current with { ShowNotifications = value });
    }

    /// <summary>The level as its place in the list, which says -1 while the page is being built.</summary>
    public int LevelIndex
    {
        get => (int)Current.NotificationLevel;
        set => Save(value < 0 ? Current : Current with { NotificationLevel = (NotificationLevel)value });
    }

    /// <summary>Whether Windows lets the app show notifications.</summary>
    public Func<bool> IsNotificationBlocked { get; set; } = () => false;

    public bool AreNotificationsBlocked => ShowNotifications && IsNotificationBlocked();

    public string? ErrorText { get; private set; }
    public bool HasError => ErrorText is not null;

    public void SendTest() => TestRequested?.Invoke();

    public void OpenWindowsSettings(string page)
    {
        try
        {
            Process.Start(new ProcessStartInfo($"ms-settings:{page}") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Fail($"Windows couldn't open that: {ex.Message}");
        }
    }

    /// <summary>Looks again at what can be changed outside the app.</summary>
    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    /// <summary>Notes which problems the user knows about. Failing to is no reason to bother anyone.</summary>
    public void RememberProblems(IReadOnlySet<string> problems)
    {
        if (problems.SetEquals(Current.KnownProblems))
        {
            return;
        }

        Current = Current with { KnownProblems = [.. problems.Order(StringComparer.Ordinal)] };
        try
        {
            store.Save(Current);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void Save(AppSettings settings)
    {
        // A switch that goes back because it couldn't be saved ends up here too, and mustn't take the message away.
        if (settings == Current)
        {
            Refresh();
            return;
        }

        try
        {
            store.Save(settings);
            Current = settings;
            ErrorText = null;
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Fail($"That couldn't be saved: {ex.Message}");
        }
    }

    private void Fail(string text)
    {
        ErrorText = text;
        Refresh(); // also puts a switch back that couldn't be saved
    }
}
