using UsbInspector.Core.Models;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Registry;

namespace UsbInspector.Core.Services;

/// <summary>Reads the active power plan's "USB selective suspend" setting.</summary>
public static class UsbPowerSettingsReader
{
    private static readonly Guid UsbSettings = new("2a737441-1930-4402-8d77-b2bebba308a3");
    private static readonly Guid SelectiveSuspend = new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");

    public static unsafe UsbPowerSettings Read()
    {
        var settings = new UsbPowerSettings();
        Guid* scheme = null;
        if (PInvoke.PowerGetActiveScheme(HKEY.Null, &scheme) != WIN32_ERROR.ERROR_SUCCESS || scheme is null)
        {
            return settings;
        }

        try
        {
            Guid group = UsbSettings;
            Guid setting = SelectiveSuspend;
            uint value;
            if (PInvoke.PowerReadACValueIndex(HKEY.Null, scheme, &group, &setting, &value) == WIN32_ERROR.ERROR_SUCCESS)
            {
                settings.SelectiveSuspendPluggedIn = value != 0;
            }

            if (PInvoke.PowerReadDCValueIndex(HKEY.Null, scheme, &group, &setting, &value) == (uint)WIN32_ERROR.ERROR_SUCCESS)
            {
                settings.SelectiveSuspendOnBattery = value != 0;
            }
        }
        finally
        {
            PInvoke.LocalFree((HLOCAL)scheme);
        }

        return settings;
    }
}
