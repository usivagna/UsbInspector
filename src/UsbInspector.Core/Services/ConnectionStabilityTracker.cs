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
    private readonly HashSet<string> _unstable = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Records an event and returns how often the device has arrived in the last minute once that reaches
    /// the point of looking like a fault; otherwise null.
    /// </summary>
    public int? Record(UsbDeviceEvent e)
    {
        // A device raises one arrival per interface it offers; only this one means "the device itself".
        return e.Arrived && e.IsWholeDevice && e.InstanceId is string id ? Record(id, e.TimestampUtc) : null;
    }

    /// <summary>The same for anything else that can keep coming back, such as a problem.</summary>
    public int? Record(string id, DateTimeOffset time)
    {
        if (!_arrivals.TryGetValue(id, out List<DateTimeOffset>? times))
        {
            _arrivals[id] = times = new List<DateTimeOffset>();
        }

        times.RemoveAll(t => time - t > Window);
        if (times.Count == 0)
        {
            _unstable.Remove(id);
        }

        times.Add(time);
        if (times.Count < ArrivalsThatMeanTrouble)
        {
            return null;
        }

        _unstable.Add(id);
        return times.Count;
    }

    /// <summary>True from the arrival that looked like a fault until a minute has gone by without another.</summary>
    public bool IsUnstable(string id, DateTimeOffset now) => _unstable.Contains(id) && now - _arrivals[id][^1] <= Window;
}
