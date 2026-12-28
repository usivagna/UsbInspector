using UsbInspector.Core.Interop;
using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

/// <summary>Top-level entry point: builds a complete USB topology snapshot for the system.</summary>
public sealed class UsbInspectorService
{
    /// <summary>Scans all host controllers and returns a full point-in-time USB snapshot.</summary>
    public UsbSnapshot Capture()
    {
        var snapshot = new UsbSnapshot
        {
            IsElevated = Elevation.IsProcessElevated(),
        };

        // These read unrelated parts of Windows, so they can run side by side. Each collects its own
        // warnings because the snapshot's lists are not thread-safe.
        var usb4Warnings = new List<string>();
        Task<IReadOnlyList<UsbNode>> usb4 = Task.Run(() => new Usb4Enumerator().Enumerate(usb4Warnings));
        Task<PowerDeliveryInfo> power = Task.Run(PowerDeliveryService.Read);
        Task<UsbPowerSettings?> powerSettings = Optional(UsbPowerSettingsReader.Read);
        Task<IReadOnlyList<DeviceHistoryEntry>?> history = Optional(DeviceHistoryReader.Read);

        try
        {
            PnpDeviceIndex pnpIndex = PnpDeviceIndex.Build();
            snapshot.HostControllers.AddRange(new HostControllerEnumerator(pnpIndex).Enumerate());
            foreach (UsbNode device in snapshot.EnumerateAll().Where(n => n.Kind == UsbNodeKind.Device).ToList())
            {
                DeviceFunctionReader.Read(device);
            }

            if (snapshot.HostControllers.Count == 0)
            {
                snapshot.Warnings.Add("No USB host controllers were found on this system.");
            }
        }
        catch (Exception ex)
        {
            snapshot.Warnings.Add($"USB scan failed: {ex.Message}");
        }

        snapshot.Usb4HostRouters.AddRange(usb4.Result);
        snapshot.Warnings.AddRange(usb4Warnings);
        snapshot.PowerDelivery = power.Result;
        snapshot.PowerSettings = powerSettings.Result;
        snapshot.History.AddRange(history.Result ?? []);

        new StorageInfoEnricher().Enrich(snapshot);
        return snapshot;

        // Extra context must never cost the user the scan itself.
        Task<T?> Optional<T>(Func<T> read) where T : class => Task.Run(() =>
        {
            try
            {
                return (T?)read();
            }
            catch (Exception)
            {
                return null;
            }
        });
    }
}
