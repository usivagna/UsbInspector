using Microsoft.Win32;

namespace UsbInspector.Core.Services;

/// <summary>Names the running Windows version the way Settings does, e.g. "Windows 11 25H2, build 26200.1234".</summary>
public static class WindowsVersion
{
    private const int FirstWindows11Build = 22000;

    public static string Describe()
    {
        // The registry's ProductName still says "Windows 10" on Windows 11, so go by build number.
        int build = Environment.OSVersion.Version.Build;
        string name = build >= FirstWindows11Build ? "Windows 11" : "Windows 10";
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            return $"{name} {key?.GetValue("DisplayVersion")}, build {build}.{key?.GetValue("UBR")}";
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return $"{name}, build {build}";
        }
    }
}
