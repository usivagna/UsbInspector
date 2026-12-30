using UsbInspector.Core.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace UsbInspector_App.Background;

/// <summary>
/// Lets one copy of the app at a time run in the background. Starting the app again shows the window of that copy.
/// </summary>
internal static class SingleInstance
{
    private const string Name = "UsbInspector";

    // For as long as this exists, so does the claim.
    private static Mutex? s_claim;

    /// <summary>Makes this copy the one, or returns false if another copy is and stays it.</summary>
    public static bool Claim()
    {
        for (int tries = 0; tries < 100; tries++)
        {
            if (TryClaim())
            {
                return true;
            }

            // An administrator gets to see more, so a copy that runs as one takes the place of a copy that doesn't.
            HWND other = FindOther(out uint process);
            if (!Elevation.IsProcessElevated() || (!other.IsNull && Elevation.IsProcessElevated(process)))
            {
                return false;
            }

            if (!other.IsNull)
            {
                PInvoke.PostMessage(other, PInvoke.WM_CLOSE, 0, 0);
            }

            Thread.Sleep(100);
        }

        return false;
    }

    /// <summary>Lets the next copy take over at once, however long this one takes to end.</summary>
    public static void Release()
    {
        s_claim?.Dispose();
        s_claim = null;
    }

    /// <summary>Has the other copy show its window.</summary>
    public static void ShowOther()
    {
        // It may have only just started, and not be listening yet.
        for (int tries = 0; tries < 50; tries++)
        {
            HWND other = FindOther(out uint process);
            if (!other.IsNull)
            {
                // The user started this copy, so only this copy can let the other one come to the front.
                PInvoke.AllowSetForegroundWindow(process);
                PInvoke.PostMessage(other, TrayIcon.OpenMessage, 0, 0);
                return;
            }

            Thread.Sleep(100);
        }
    }

    private static bool TryClaim()
    {
        try
        {
            var claim = new Mutex(false, Name, out bool isFirst);
            if (isFirst)
            {
                s_claim = claim;
                return true;
            }

            claim.Dispose(); // Holding on to it would keep the name taken after the other copy is gone.
        }
        catch (UnauthorizedAccessException)
        {
            // The other copy runs as administrator.
        }

        return false;
    }

    private static unsafe HWND FindOther(out uint process)
    {
        HWND window = PInvoke.FindWindow(TrayIcon.WindowClass, null);
        uint id = 0;
        if (!window.IsNull)
        {
            PInvoke.GetWindowThreadProcessId(window, &id);
        }

        process = id;
        return window;
    }
}
