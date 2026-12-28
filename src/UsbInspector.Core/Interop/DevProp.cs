using System.Runtime.InteropServices;
using System.Text;
using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Devices.Properties;

namespace UsbInspector.Core.Interop;

/// <summary>Reads Unified Device Property Model (DEVPKEY) values from a devnode via CfgMgr32.</summary>
public static class DevProp
{
    // DEVPROPTYPE base type + modifier constants (devpropdef.h).
    private const uint DEVPROP_TYPEMOD_LIST = 0x00002000;
    private const uint DEVPROP_TYPE_SBYTE = 0x02;
    private const uint DEVPROP_TYPE_BYTE = 0x03;
    private const uint DEVPROP_TYPE_INT16 = 0x04;
    private const uint DEVPROP_TYPE_UINT16 = 0x05;
    private const uint DEVPROP_TYPE_INT32 = 0x06;
    private const uint DEVPROP_TYPE_UINT32 = 0x07;
    private const uint DEVPROP_TYPE_INT64 = 0x08;
    private const uint DEVPROP_TYPE_UINT64 = 0x09;
    private const uint DEVPROP_TYPE_GUID = 0x0D;
    private const uint DEVPROP_TYPE_FILETIME = 0x10;
    private const uint DEVPROP_TYPE_BOOLEAN = 0x11;
    private const uint DEVPROP_TYPE_STRING = 0x12;
    private const uint DEVPROP_TYPE_MASK = 0x00000FFF;

    public static unsafe bool TryGet(uint devInst, in DEVPROPKEY key, out DEVPROPTYPE type, out byte[] data)
    {
        type = default;
        data = Array.Empty<byte>();

        // Each call is a round trip to the PnP service, so try a buffer that fits almost every
        // property before asking again with the exact size.
        const int typicalSize = 1024;
        byte* typical = stackalloc byte[typicalSize];
        uint size = typicalSize;
        CONFIGRET cr = PInvoke.CM_Get_DevNode_Property(devInst, in key, out type, typical, ref size, 0);
        if (cr == CONFIGRET.CR_SUCCESS && size > 0)
        {
            data = new ReadOnlySpan<byte>(typical, (int)size).ToArray();
            return true;
        }

        if (cr != CONFIGRET.CR_BUFFER_SMALL || size == 0)
        {
            return false;
        }

        var buffer = new byte[size];
        fixed (byte* p = buffer)
        {
            cr = PInvoke.CM_Get_DevNode_Property(devInst, in key, out type, p, ref size, 0);
        }

        if (cr != CONFIGRET.CR_SUCCESS)
        {
            return false;
        }

        data = buffer;
        return true;
    }

    /// <summary>Reads a property as text, decoding GUIDs, dates and numbers according to the property's own type.</summary>
    public static string? GetString(uint devInst, in DEVPROPKEY key)
        => TryGet(devInst, in key, out DEVPROPTYPE type, out byte[] data) ? Format(type, data) : null;

    public static DateTimeOffset? GetDate(uint devInst, in DEVPROPKEY key)
        => TryGet(devInst, in key, out _, out byte[] data) ? DecodeDate(data) : null;

    public static string[] GetStringList(uint devInst, in DEVPROPKEY key)
        => TryGet(devInst, in key, out _, out byte[] data) ? DecodeStringList(data) : Array.Empty<string>();

    public static uint? GetUInt32(uint devInst, in DEVPROPKEY key)
        => TryGet(devInst, in key, out _, out byte[] data) && data.Length >= 4
            ? BitConverter.ToUInt32(data, 0)
            : null;

    public static bool? GetBoolean(uint devInst, in DEVPROPKEY key)
        => TryGet(devInst, in key, out _, out byte[] data) && data.Length >= 1
            ? data[0] != 0
            : null;

    /// <summary>Formats any property value into a human-readable string for the raw view.</summary>
    public static string Format(DEVPROPTYPE type, byte[] data)
    {
        uint baseType = (uint)type & DEVPROP_TYPE_MASK;
        bool isList = ((uint)type & DEVPROP_TYPEMOD_LIST) != 0;

        try
        {
            if (baseType == DEVPROP_TYPE_STRING)
            {
                return isList ? string.Join("; ", DecodeStringList(data)) : DecodeString(data);
            }

            return baseType switch
            {
                DEVPROP_TYPE_BOOLEAN => data.Length >= 1 && data[0] != 0 ? "True" : "False",
                DEVPROP_TYPE_BYTE or DEVPROP_TYPE_SBYTE => data.Length >= 1 ? data[0].ToString() : string.Empty,
                DEVPROP_TYPE_UINT16 or DEVPROP_TYPE_INT16 => data.Length >= 2 ? BitConverter.ToUInt16(data, 0).ToString() : string.Empty,
                DEVPROP_TYPE_UINT32 or DEVPROP_TYPE_INT32 => data.Length >= 4 ? BitConverter.ToUInt32(data, 0).ToString() : string.Empty,
                DEVPROP_TYPE_UINT64 or DEVPROP_TYPE_INT64 => data.Length >= 8 ? BitConverter.ToUInt64(data, 0).ToString() : string.Empty,
                DEVPROP_TYPE_GUID => data.Length >= 16 ? new Guid(data.AsSpan(0, 16)).ToString("B") : string.Empty,
                DEVPROP_TYPE_FILETIME => DecodeFileTime(data),
                _ => "0x" + Convert.ToHexString(data),
            };
        }
        catch
        {
            return "0x" + Convert.ToHexString(data);
        }
    }

    private static string DecodeString(byte[] data)
        => Encoding.Unicode.GetString(data).TrimEnd('\0');

    private static string[] DecodeStringList(byte[] data)
        => Encoding.Unicode.GetString(data)
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>In UTC, as stored. A driver's date is midnight UTC, so in local time it could fall on the day before.</summary>
    private static string DecodeFileTime(byte[] data)
    {
        if (DecodeDate(data)?.UtcDateTime is not DateTime utc)
        {
            return string.Empty;
        }

        string format = utc.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss 'UTC'";
        return utc.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static DateTimeOffset? DecodeDate(byte[] data)
    {
        long ticks = data.Length >= 8 ? BitConverter.ToInt64(data, 0) : 0;
        try
        {
            return ticks > 0 ? DateTimeOffset.FromFileTime(ticks) : null;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}