using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Foundation;

namespace UsbInspector.Core.Services;

public enum UsbDeviceEventKind
{
    /// <summary>The device offers something apps can use. Plugging in one device raises several of these.</summary>
    InterfaceArrived,
    InterfaceRemoved,

    /// <summary>Windows noticed the device, whether or not it can tell what it is.</summary>
    DeviceFound,
    DeviceStarted,
    DeviceRemoved,
}

/// <summary>Something Windows reported about a USB device while the app was running.</summary>
public sealed class UsbDeviceEvent
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public required UsbDeviceEventKind Kind { get; init; }

    /// <summary>The interface's symbolic link or, when the event is about the device itself, its instance ID.</summary>
    public required string Subject { get; init; }

    public bool Arrived => Kind is UsbDeviceEventKind.InterfaceArrived or UsbDeviceEventKind.DeviceFound;

    private bool IsAboutInterface => Kind is UsbDeviceEventKind.InterfaceArrived or UsbDeviceEventKind.InterfaceRemoved;

    /// <summary>
    /// The device's instance ID. A symbolic link has it inside:
    /// <c>\\?\USB#VID_0781&amp;PID_5581#4C53#{guid}</c> → <c>USB\VID_0781&amp;PID_5581\4C53</c>.
    /// </summary>
    public string? InstanceId
    {
        get
        {
            if (!IsAboutInterface)
            {
                return Subject;
            }

            string[] parts = Subject.Replace(@"\\?\", string.Empty).Split('#');
            return parts.Length >= 4 ? string.Join('\\', parts[..3]) : null;
        }
    }

    /// <summary>
    /// True for the one event that stands for the device coming or going, so that it isn't counted once per
    /// interface. A device or hub has an interface for that. One that Windows can't identify has none, but is
    /// listed under the vendor ID 0000.
    /// </summary>
    public bool IsWholeDevice => IsAboutInterface
        ? Subject.Contains("{a5dcbf10-6530-11d2-901f-00c04fb951ed}", StringComparison.OrdinalIgnoreCase)
            || Subject.Contains("{f18a0e88-c30c-11d0-8815-00a0c906bed8}", StringComparison.OrdinalIgnoreCase)
        : Kind != UsbDeviceEventKind.DeviceStarted && Subject.StartsWith(@"USB\VID_0000&", StringComparison.OrdinalIgnoreCase);

    public string Description => $"{TimestampUtc.ToLocalTime():HH:mm:ss}  {Verb}  {Subject}";

    private string Verb => Kind switch
    {
        UsbDeviceEventKind.InterfaceArrived => "Arrived",
        UsbDeviceEventKind.DeviceFound => "Found",
        UsbDeviceEventKind.DeviceStarted => "Started",
        _ => "Removed",
    };
}

/// <summary>
/// Watches USB devices and their interfaces come and go using CM_Register_Notification.
/// No window or message pump is required; the OS invokes the callback on a worker thread.
/// </summary>
public sealed unsafe class DeviceWatcher : IDisposable
{
    private const uint CM_NOTIFY_FILTER_FLAG_ALL_INTERFACE_CLASSES = 0x00000001;
    private const uint CM_NOTIFY_FILTER_FLAG_ALL_DEVICE_INSTANCES = 0x00000002;

    private readonly List<CM_Unregister_NotificationSafeHandle> _registrations = new();
    private GCHandle _self;

    /// <summary>Raised on a worker thread when a USB device is plugged in or removed.</summary>
    public event Action<UsbDeviceEvent>? DeviceChanged;

    /// <summary>True while Windows is installing a device. Until that is done, the device looks as if it doesn't work.</summary>
    public static bool IsInstalling => PInvoke.CMP_WaitNoPendingInstallEvents(0) == (uint)WAIT_EVENT.WAIT_TIMEOUT;

    public bool Start()
    {
        if (_registrations.Count > 0)
        {
            return true;
        }

        _self = GCHandle.Alloc(this, GCHandleType.Normal);

        // Interfaces say when a device is ready for use. A device that Windows can't identify never gets that far,
        // so only the news about devices themselves gives it away.
        bool started = Register(CM_NOTIFY_FILTER_TYPE.CM_NOTIFY_FILTER_TYPE_DEVICEINTERFACE, CM_NOTIFY_FILTER_FLAG_ALL_INTERFACE_CLASSES);
        started |= Register(CM_NOTIFY_FILTER_TYPE.CM_NOTIFY_FILTER_TYPE_DEVICEINSTANCE, CM_NOTIFY_FILTER_FLAG_ALL_DEVICE_INSTANCES);
        if (!started)
        {
            _self.Free();
        }

        return started;
    }

    private bool Register(CM_NOTIFY_FILTER_TYPE type, uint flags)
    {
        var filter = new CM_NOTIFY_FILTER
        {
            cbSize = (uint)sizeof(CM_NOTIFY_FILTER),
            Flags = flags,
            FilterType = type,
        };

        CONFIGRET cr = PInvoke.CM_Register_Notification(
            in filter,
            (void*)GCHandle.ToIntPtr(_self),
            &Callback,
            out CM_Unregister_NotificationSafeHandle handle);

        if (cr != CONFIGRET.CR_SUCCESS)
        {
            return false;
        }

        _registrations.Add(handle);
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static uint Callback(
        HCMNOTIFICATION notify,
        void* context,
        CM_NOTIFY_ACTION action,
        CM_NOTIFY_EVENT_DATA* eventData,
        uint eventDataSize)
    {
        try
        {
            if (context is null || eventData is null)
            {
                return 0;
            }

            UsbDeviceEventKind? kind = action switch
            {
                CM_NOTIFY_ACTION.CM_NOTIFY_ACTION_DEVICEINTERFACEARRIVAL => UsbDeviceEventKind.InterfaceArrived,
                CM_NOTIFY_ACTION.CM_NOTIFY_ACTION_DEVICEINTERFACEREMOVAL => UsbDeviceEventKind.InterfaceRemoved,
                CM_NOTIFY_ACTION.CM_NOTIFY_ACTION_DEVICEINSTANCEENUMERATED => UsbDeviceEventKind.DeviceFound,
                CM_NOTIFY_ACTION.CM_NOTIFY_ACTION_DEVICEINSTANCESTARTED => UsbDeviceEventKind.DeviceStarted,
                CM_NOTIFY_ACTION.CM_NOTIFY_ACTION_DEVICEINSTANCEREMOVED => UsbDeviceEventKind.DeviceRemoved,
                _ => null,
            };
            if (kind is null)
            {
                return 0;
            }

            char* subjectPtr = eventData->FilterType == CM_NOTIFY_FILTER_TYPE.CM_NOTIFY_FILTER_TYPE_DEVICEINSTANCE
                ? (char*)Unsafe.AsPointer(ref eventData->u.DeviceInstance.InstanceId)
                : (char*)Unsafe.AsPointer(ref eventData->u.DeviceInterface.SymbolicLink);
            string subject = new string(subjectPtr);

            // Windows reports every kind of device here, so keep only the USB ones.
            if (!subject.StartsWith(@"\\?\USB", StringComparison.OrdinalIgnoreCase)
                && !subject.StartsWith("USB", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            var watcher = (DeviceWatcher?)GCHandle.FromIntPtr((IntPtr)context).Target;
            watcher?.DeviceChanged?.Invoke(new UsbDeviceEvent { Kind = kind.Value, Subject = subject });
        }
        catch
        {
            // Never let exceptions cross the native boundary.
        }

        return 0;
    }

    public void Dispose()
    {
        _registrations.ForEach(r => r.Dispose());
        _registrations.Clear();
        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }
}
