using Microsoft.Win32;

namespace UsbInspector.Core.Services;

/// <summary>The entry that has Windows start the app when the user signs in.</summary>
/// <param name="executable">The program to start. A copy of the app somewhere else has nothing to do with this entry.</param>
/// <param name="root">Where Windows keeps such entries, below the current user's part of the registry.</param>
public sealed class StartupEntry(string executable, string root = @"Software\Microsoft\Windows\CurrentVersion")
{
    /// <summary>Tells the app to start next to the clock, without opening its window.</summary>
    public const string BackgroundArgument = "--background";

    // The uninstaller removes this name too.
    private const string Name = "USB Inspector";

    private readonly string _command = $"\"{executable}\" {BackgroundArgument}";

    public bool IsOn
    {
        get
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey($@"{root}\Run");
            return string.Equals(run?.GetValue(Name) as string, _command, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// True when the user switched the entry off in Task Manager or in Windows Settings. Windows then ignores it, and
    /// only the user can switch it on again there. An odd first byte means off.
    /// </summary>
    public bool IsBlocked
    {
        get
        {
            using RegistryKey? approved = Registry.CurrentUser.OpenSubKey($@"{root}\Explorer\StartupApproved\Run");
            return approved?.GetValue(Name) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
        }
    }

    public void Set(bool on)
    {
        using RegistryKey run = Registry.CurrentUser.CreateSubKey($@"{root}\Run");
        if (on)
        {
            run.SetValue(Name, _command);
        }
        else
        {
            run.DeleteValue(Name, throwOnMissingValue: false);
        }
    }
}
