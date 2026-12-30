using System.Security.Cryptography;
using System.Text;
using UsbInspector.Core.Models;
using UsbInspector.Core.Services;

namespace UsbInspector_App.ViewModels;

public enum NoticePage
{
    Map,
    Health,
    Activity,
}

/// <summary>What to show when the user selects a notification.</summary>
public sealed record NoticeTarget(NoticePage Page, Selection Selection)
{
    public static NoticeTarget Health { get; } = new(NoticePage.Health, Selection.ThisPc);
    public static NoticeTarget Activity { get; } = new(NoticePage.Activity, Selection.ThisPc);

    public static NoticeTarget OnMap(Selection selection) => new(NoticePage.Map, selection);

    /// <summary>The device a change is about or, once it is unplugged, the socket it was on.</summary>
    public static NoticeTarget For(DeviceChange change) => OnMap(change switch
    {
        { Kind: DeviceChangeKind.Disconnected, Socket.IsStandIn: true } => Selection.ThisPc,
        { Kind: DeviceChangeKind.Disconnected } => Selection.For(change.Socket),
        _ => Selection.For(change.Device),
    });

    /// <summary>As text, for Windows to keep with the notification and hand back later.</summary>
    public string Encode() => $"{Page}|{Selection.Kind}|{Selection.Key}";

    public static NoticeTarget? Decode(string? text)
        => text?.Split('|', 3) is [var page, var kind, var key]
            && Enum.TryParse(page, out NoticePage noticePage) && Enum.TryParse(kind, out SelectionKind selectionKind)
            ? new(noticePage, new Selection(selectionKind, key))
            : null;
}

/// <summary>How serious a notification is. Each kind has its own symbol.</summary>
public enum NoticeKind
{
    /// <summary>News. Nothing is wrong.</summary>
    Information,

    /// <summary>Something works, but not as well as it should.</summary>
    Warning,

    /// <summary>Something doesn't work.</summary>
    Problem,
}

/// <summary>Something to tell the user while the window is out of sight.</summary>
/// <param name="Details">What to do about it, or what else there is to know.</param>
public sealed record BackgroundNotice(NoticeKind Kind, string Title, string Text, NoticeTarget Target, string? Details = null);

/// <summary>
/// Decides what each scan is worth telling. Things of one kind are summed up, so that plugging in a dock isn't
/// one notification for everything on it.
/// </summary>
/// <param name="knownProblems">The problems there were when the app last ran.</param>
public sealed class BackgroundNotices(IEnumerable<string> knownProblems)
{
    private const int MaxLines = 4;

    /// <summary>Windows Update can take this long to come up with a driver for a new device.</summary>
    private static readonly TimeSpan TimeToPass = TimeSpan.FromMinutes(2);

    private readonly ConnectionStabilityTracker _recurring = new();

    /// <summary>New problems that Windows may be about to solve, and when it has had its time.</summary>
    private Dictionary<string, DateTimeOffset> _passing = new();

    /// <summary>The problems there were at the last scan, which have been told or were there to see.</summary>
    public IReadOnlySet<string> KnownProblems { get; private set; } = knownProblems.ToHashSet();

    /// <summary>When it takes another scan to tell whether something is really a problem.</summary>
    public DateTimeOffset? LookAgainAt { get; private set; }

    public IReadOnlyList<BackgroundNotice> Compose(LiveUpdate update, NotificationLevel level)
    {
        (ScanResult? before, ScanResult after, _, _) = update;
        DateTimeOffset now = after.Snapshot.CapturedAtUtc;
        var notices = new List<BackgroundNotice>();
        var mentioned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        IReadOnlySet<string> known = KnownProblems;
        List<Finding> problems = Problems(after);
        List<Finding> added = problems.Where(p => !known.Contains(KeyOf(p))).ToList();

        _passing = added.Where(p => p.MayPass).Select(KeyOf).Distinct().ToDictionary(key => key, key => _passing.GetValueOrDefault(key, now + TimeToPass));
        List<Finding> undecided = added.Where(p => _passing.GetValueOrDefault(KeyOf(p)) > now).ToList();
        LookAgainAt = undecided.Count > 0 ? undecided.Min(p => _passing[KeyOf(p)]) : null;
        problems = problems.Except(undecided).ToList();
        added = added.Except(undecided).ToList();
        KnownProblems = problems.Select(KeyOf).ToHashSet();

        // A device with a bad contact fails over and over. Saying so twice is enough.
        added.RemoveAll(p => _recurring.Record(KeyOf(p), now) is not null);
        AddFindings(added, count => $"{count} things need attention");
        if (before is null)
        {
            return notices;
        }

        if (level >= NotificationLevel.PlugAndUnplug)
        {
            List<DeviceChange> changes = update.Changes.Where(c => !IsToldAsProblem(c)).ToList();
            mentioned.UnionWith(changes.SelectMany(c => c.Device.InstanceIds));
            if (changes.Count > 0)
            {
                notices.Add(changes.Count == 1 ? Describe(changes[0]) : SumUp(changes));
            }
        }

        if (level >= NotificationLevel.Everything)
        {
            HashSet<string> oldTips = Tips(before).Select(KeyOf).ToHashSet();
            AddFindings(Tips(after).Where(t => !oldTips.Contains(KeyOf(t))).ToList(), count => $"{count} tips");

            // Unplugging a device or a charger doesn't solve its problem, so it has to be there still.
            List<Finding> solved = Problems(before).Where(p => known.Contains(KeyOf(p)) && !KnownProblems.Contains(KeyOf(p))
                && (p.Node is null ? after.Snapshot.PowerDelivery?.IsPluggedIn == true : IsConnected(after, p.Node.InstanceId))).ToList();
            mentioned.UnionWith(solved.Select(p => p.Node?.InstanceId).OfType<string>());
            if (solved.Count > 0)
            {
                notices.Add(new(NoticeKind.Information, solved.Count == 1 ? "A problem went away" : $"{solved.Count} problems went away",
                    Lines(solved.Select(p => p.Title)), NoticeTarget.Health));
            }

            if (before.Snapshot.PowerDelivery is { } powerBefore && after.Snapshot.PowerDelivery is { } power && powerBefore.IsPluggedIn != power.IsPluggedIn)
            {
                notices.Add(new(NoticeKind.Information, power.IsPluggedIn ? "Charger connected" : "Charger disconnected", power.Describe(),
                    NoticeTarget.OnMap(Selection.ThisPc)));
            }

            AddOther(update, mentioned, notices);
        }

        return notices;

        // A problem names the device and says where it is, so there is no need to announce the device as well.
        bool IsToldAsProblem(DeviceChange change) => change.Kind switch
        {
            DeviceChangeKind.Connected => after.Health.For(change.Device.Nodes).Any(problems.Contains),
            DeviceChangeKind.Disconnected => before.Health.For(change.Device.Nodes).Any(f => _recurring.IsUnstable(KeyOf(f), now)),
            _ => false,
        };

        // The most serious one comes first, and decides on the symbol.
        void AddFindings(List<Finding> findings, Func<int, string> summary)
        {
            mentioned.UnionWith(findings.Select(f => f.Node?.InstanceId).OfType<string>());
            if (findings.Count > 0)
            {
                NoticeKind kind = KindOf(findings[0].Severity);
                notices.Add(findings.Count == 1
                    ? new(kind, findings[0].Title, findings[0].Explanation, NoticeTarget.Health, findings[0].NextStep)
                    : new(kind, summary(findings.Count), Lines(findings.Select(f => f.Title)), NoticeTarget.Health));
            }
        }
    }

    private static BackgroundNotice Describe(DeviceChange change)
    {
        string? details = null;
        if (change.Kind == DeviceChangeKind.Reconnected)
        {
            details = "It dropped off for a moment and came back.";
        }
        else if (change.Kind is DeviceChangeKind.Connected or DeviceChangeKind.Disconnected && NamesBehind(change.Device).ToList() is { Count: > 0 } names)
        {
            details = string.Join(", ", names.Take(3)) + (names.Count > 3 ? $" and {names.Count - 3} more" : string.Empty);
        }

        return new(NoticeKind.Information, new ActivityItem(change).Text, $"{DeviceRow.Describe(change.Device)}, {change.Detail}",
            NoticeTarget.For(change), details);
    }

    private static BackgroundNotice SumUp(List<DeviceChange> changes)
    {
        List<IGrouping<DeviceChangeKind, DeviceChange>> kinds = changes.GroupBy(c => c.Kind).OrderBy(g => g.Key).ToList();
        string title = string.Join(", ", kinds.Select((kind, i) =>
            $"{(i == 0 ? Text.Count(kind.Count(), "device") : kind.Count())} {ActivityItem.Verb(kind.Key)}"));
        IEnumerable<string> lines = changes.Select(c => $"{(kinds.Count == 1 ? c.Device.Name : new ActivityItem(c).Text)}: {c.Detail}");
        return new(NoticeKind.Information, title, Lines(lines), NoticeTarget.Activity);
    }

    /// <summary>What Windows reported that made no difference to where devices are or how they are doing.</summary>
    private static void AddOther(LiveUpdate update, HashSet<string> mentioned, List<BackgroundNotice> notices)
    {
        PhysicalTopology topology = update.After.Topology;
        List<PhysicalDevice> others = topology.AllDevices().Select(d => d.Device)
            .Where(d => update.Events.Any(e => IsAbout(e, d)) && d.InstanceIds.Any(id => IsConnected(update.Before!, id))
                && !topology.PathTo(d.Primary).Any(p => mentioned.Overlaps(p.Device.InstanceIds)))
            .ToList();
        if (others.Count == 1)
        {
            int count = update.Events.Count(e => IsAbout(e, others[0]));
            notices.Add(new(NoticeKind.Information, $"Windows reported a change to {others[0].Name}",
                $"It sent {Text.Count(count, "notification")}. The device is still there: {topology.DescribePlace(others[0].Primary)}.", NoticeTarget.Activity));
        }
        else if (others.Count > 1)
        {
            notices.Add(new(NoticeKind.Information, $"Windows reported changes to {others.Count} devices", Lines(others.Select(d => d.Name)),
                NoticeTarget.Activity));
        }
        else if (notices.Count == 0 && update.Events.Count > 0 && DevicesIn(update.Before!).SetEquals(DevicesIn(update.After)))
        {
            notices.Add(new(NoticeKind.Information, "Windows reported USB activity",
                $"It sent {Text.Count(update.Events.Count, "notification")}, but every device is where it was.", NoticeTarget.Activity));
        }

        static bool IsAbout(UsbDeviceEvent e, PhysicalDevice device) => device.InstanceIdsWithParts.Contains(e.InstanceId, StringComparer.OrdinalIgnoreCase);

        static HashSet<string> DevicesIn(ScanResult scan) => scan.Topology.AllDevices().Select(d => d.Device.Id).ToHashSet();
    }

    private static NoticeKind KindOf(FindingSeverity severity) => severity switch
    {
        FindingSeverity.Problem => NoticeKind.Problem,
        FindingSeverity.Warning => NoticeKind.Warning,
        _ => NoticeKind.Information,
    };

    private static List<Finding> Problems(ScanResult scan) => scan.Health.Findings.Where(f => f.Severity != FindingSeverity.Tip).ToList();

    private static List<Finding> Tips(ScanResult scan) => scan.Health.Findings.Where(f => f.Severity == FindingSeverity.Tip).ToList();

    private static bool IsConnected(ScanResult scan, string? instanceId)
        => scan.Topology.AllDevices().Any(d => d.Device.InstanceIds.Contains(instanceId, StringComparer.OrdinalIgnoreCase));

    private static IEnumerable<string> NamesBehind(PhysicalDevice device)
        => device.Ports.SelectMany(p => p.Devices).SelectMany(d => NamesBehind(d).Prepend(d.Name));

    private static string Lines(IEnumerable<string> lines)
    {
        List<string> all = lines.ToList();
        return string.Join('\n', all.Count <= MaxLines ? all : all.Take(MaxLines - 1).Append($"and {all.Count - MaxLines + 1} more"));
    }

    /// <summary>What a finding is remembered by. Hashed because it is saved, and an instance ID can contain a serial number.</summary>
    private static string KeyOf(Finding finding) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(finding.Id)))[..16];
}
