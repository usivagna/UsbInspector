using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;

namespace UsbInspector.Core.Interop;

/// <summary>Determines whether a process is running elevated (as Administrator).</summary>
public static class Elevation
{
    public static bool IsProcessElevated() => IsElevated(PInvoke.GetCurrentProcess());

    /// <summary>The same for another process. Returns false for one that has ended.</summary>
    public static bool IsProcessElevated(uint processId)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)processId);
            return IsElevated((HANDLE)process.Handle);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return true; // out of reach for this process, so it has more rights
        }
    }

    private static unsafe bool IsElevated(HANDLE process)
    {
        HANDLE token;
        if (!PInvoke.OpenProcessToken(process, TOKEN_ACCESS_MASK.TOKEN_QUERY, &token))
        {
            return false;
        }

        try
        {
            TOKEN_ELEVATION elevation = default;
            uint returnLength = 0;
            BOOL ok = PInvoke.GetTokenInformation(
                token,
                TOKEN_INFORMATION_CLASS.TokenElevation,
                &elevation,
                (uint)sizeof(TOKEN_ELEVATION),
                &returnLength);

            return ok && elevation.TokenIsElevated != 0;
        }
        finally
        {
            PInvoke.CloseHandle(token);
        }
    }
}
