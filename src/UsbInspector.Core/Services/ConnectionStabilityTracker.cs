namespace UsbInspector.Core.Services;

/// <summary>
/// Spots devices that keep reconnecting. A scan can't show this, because by the time it runs the device
/// is back; only the stream of arrivals gives it away.
/// </summary>
public sealed class ConnectionStabilityTracker
{
    private const int ArrivalsThatMeanTrouble = 3;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly Dictionary<string, List<DateTimeOffset>> _arrivals = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Records an event and returns how often the device has arrived in the last minute once that reaches
    /// the point of looking like a fault; otherwise null.
    /// </summary>
    public int? Record(UsbDeviceEvent e)
    {
        // A device raises one arrival per interface it offers; only this one means "the device itself".
        if (!e.Arrived || !e.IsWholeDevice || e.InstanceId is not string id)
        {
            return null;
        }

        if (!_arrivals.TryGetValue(id, out List<DateTimeOffset>? times))
        {
            _arrivals[id] = times = new List<DateTimeOffset>();
        }

        times.RemoveAll(t => e.TimestampUtc - t > Window);
        times.Add(e.TimestampUtc);
        return times.Count >= ArrivalsThatMeanTrouble ? times.Count : null;
    }
}
