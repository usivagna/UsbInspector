using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Foundation;

namespace UsbInspector.Core.Interop;

/// <summary>A single devnode discovered via SetupAPI.</summary>
public readonly record struct DeviceInfoInstance(uint DevInst, string InstanceId);

/// <summary>
/// Enumerates devnodes using SetupAPI. Used for device kinds (such as USB4 host routers) that Windows does
/// not expose through a device-interface class GUID, and for devices that are no longer connected.
/// </summary>
public static class DeviceInfoEnumerator
{
    /// <summary>All connected devices, of every class.</summary>
    public static IReadOnlyList<DeviceInfoInstance> EnumerateAllPresent()
        => Enumerate(null, SETUP_DI_GET_CLASS_DEVS_FLAGS.DIGCF_PRESENT | SETUP_DI_GET_CLASS_DEVS_FLAGS.DIGCF_ALLCLASSES);

    /// <summary>Every device Windows remembers for one bus (e.g. "USB"), connected or not.</summary>
    public static IReadOnlyList<DeviceInfoInstance> EnumerateKnown(string enumerator)
        => Enumerate(enumerator, SETUP_DI_GET_CLASS_DEVS_FLAGS.DIGCF_ALLCLASSES);

    private static unsafe IReadOnlyList<DeviceInfoInstance> Enumerate(string? enumerator, SETUP_DI_GET_CLASS_DEVS_FLAGS flags)
    {
        var results = new List<DeviceInfoInstance>();

        using SetupDiDestroyDeviceInfoListSafeHandle deviceInfoSet = PInvoke.SetupDiGetClassDevs(null, enumerator, HWND.Null, flags);
        if (deviceInfoSet.IsInvalid)
        {
            return results;
        }

        for (uint index = 0; ; index++)
        {
            var info = new SP_DEVINFO_DATA { cbSize = (uint)sizeof(SP_DEVINFO_DATA) };
            if (!PInvoke.SetupDiEnumDeviceInfo(deviceInfoSet, index, ref info))
            {
                break; // ERROR_NO_MORE_ITEMS
            }

            string instanceId = CmDevice.GetDeviceId(info.DevInst);
            results.Add(new DeviceInfoInstance(info.DevInst, instanceId));
        }

        return results;
    }
}
