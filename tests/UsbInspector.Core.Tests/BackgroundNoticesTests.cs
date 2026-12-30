using UsbInspector.Core.Models;
using UsbInspector.Core.Services;
using UsbInspector_App.ViewModels;
using static UsbInspector.Core.Models.NotificationLevel;
using static UsbInspector.Core.Models.UsbProtocol;

namespace UsbInspector.Core.Tests;

/// <summary>What the app tells the user while its window is out of sight.</summary>
public class BackgroundNoticesTests
{
    [Theory]
    [InlineData(Problems, "Drive is running at USB 2 speed")]
    [InlineData(PlugAndUnplug, "Drive is running at USB 2 speed", "Mouse connected")] // the first already says that the drive is there
    [InlineData(Everything, "Drive is running at USB 2 speed", "Mouse connected", "Charger connected")]
    public void EachLevelAddsToTheOneBefore(NotificationLevel level, params string[] expected)
    {
        ScanResult before = Scan(0, Usb.Port(1, Usb2), Usb.Port(2, Usb2));
        before.Snapshot.PowerDelivery = new PowerDeliveryInfo { BatteryPresent = true };
        ScanResult after = Scan(5, SlowDrive(Usb.Port(1, Usb2)), Usb.Port(2, Usb2).Plug("Mouse", UsbSpeed.Full));
        after.Snapshot.PowerDelivery = new PowerDeliveryInfo { BatteryPresent = true, IsPluggedIn = true };

        IReadOnlyList<BackgroundNotice> notices = new BackgroundNotices([]).Compose(Update(before, after), level);

        Assert.Equal(expected, notices.Select(n => n.Title));
        Assert.Equal([NoticeKind.Warning, .. Enumerable.Repeat(NoticeKind.Information, expected.Length - 1)], notices.Select(n => n.Kind));
    }

    [Theory]
    [InlineData(false, false, NoticeKind.Information, "Mouse connected")]
    [InlineData(true, false, NoticeKind.Warning, "Drive is running at USB 2 speed")]
    [InlineData(false, true, NoticeKind.Problem, "Windows can't tell what is plugged into USB port")]
    [InlineData(true, true, NoticeKind.Problem, "2 things need attention")] // the most serious one counts
    public void TheSymbolShowsHowSeriousItIs(bool isSlow, bool isBroken, NoticeKind kind, string title)
    {
        ScanResult after = Scan(5, isSlow ? SlowDrive(Usb.Port(1, Usb2)) : Usb.Port(1, Usb2), isBroken ? Unrecognized(Usb.Port(2, Usb2)) : Usb.Port(2, Usb2),
            isSlow || isBroken ? Usb.Port(3, Usb2) : Usb.Port(3, Usb2).Plug("Mouse", UsbSpeed.Full));

        BackgroundNotice notice = Assert.Single(new BackgroundNotices([]).Compose(
            Update(Scan(0, Usb.Port(1, Usb2), Usb.Port(2, Usb2), Usb.Port(3, Usb2)), after), PlugAndUnplug));

        Assert.Equal((kind, title), (notice.Kind, notice.Title));
        if (after.Health.Findings is [var only])
        {
            Assert.Equal((only.Explanation, only.NextStep), (notice.Text, notice.Details));
        }
    }

    [Fact]
    public void ADockIsOneNotificationThatSaysWhatIsOnIt()
    {
        UsbNode dock = Usb.Port(1, Usb2).PlugHub("Dock", UsbSpeed.High, "{7d0f2b1c-3b1e-4f7a-9a57-2f5b7c1d9e10}",
            [.. new[] { "Mouse", "Keyboard", "Webcam", "Printer" }.Select((name, i) => Usb.Port((uint)i + 1, Usb2).Plug(name, UsbSpeed.Full))]);

        BackgroundNotice notice = Assert.Single(new BackgroundNotices([]).Compose(Update(Scan(0, Usb.Port(1, Usb2)), Scan(5, dock)), PlugAndUnplug));

        Assert.Equal("Dock connected", notice.Title);
        Assert.Equal(("USB hub, USB port, 480 Mbps, with 4 devices", "Mouse, Keyboard, Webcam and 1 more"), (notice.Text, notice.Details));
        Assert.Equal(NoticePage.Map, notice.Target.Page);
    }

    [Fact]
    public void SeveralChangesAtOnceAreSummedUp()
    {
        ScanResult before = Scan(0, Usb.Port(1, Usb2).Plug("Printer", UsbSpeed.High), Usb.Port(2, Usb2), Usb.Port(3, Usb2));
        ScanResult after = Scan(5, Usb.Port(1, Usb2), Usb.Port(2, Usb2).Plug("Mouse", UsbSpeed.Full), Usb.Port(3, Usb2).Plug("Keyboard", UsbSpeed.Full));

        BackgroundNotice notice = Assert.Single(new BackgroundNotices([]).Compose(Update(before, after), PlugAndUnplug));

        Assert.Equal("2 devices connected, 1 disconnected", notice.Title);
        Assert.Equal(["Printer disconnected: USB port", "Mouse connected: USB port 1, 12 Mbps", "Keyboard connected: USB port 2, 12 Mbps"], notice.Text.Split('\n'));
        Assert.Equal(NoticeTarget.Activity, notice.Target);
    }

    [Fact]
    public void OnlyNewProblemsAreAnnouncedWhenTheAppStarts()
    {
        LiveUpdate start = new(null, Scan(0, SlowDrive(Usb.Port(1, Usb2)), Usb.Port(2, Usb2).Plug("Mouse", UsbSpeed.Full)), [], []);
        var firstTime = new BackgroundNotices([]);

        Assert.Equal(["Drive is running at USB 2 speed"], firstTime.Compose(start, Everything).Select(n => n.Title));
        Assert.Empty(new BackgroundNotices(firstTime.KnownProblems).Compose(start, Everything));
    }

    [Fact]
    public void ADeviceThatFailsOverAndOverIsNotAnnouncedForever()
    {
        var notices = new BackgroundNotices([]);
        ScanResult empty = Scan(0, Usb.Port(1, Usb2));
        var titles = new List<string>();
        for (int second = 5; second < 50; second += 10)
        {
            ScanResult failed = Scan(second, Unrecognized(Usb.Port(1, Usb2)));
            titles.AddRange(notices.Compose(Update(empty, failed), PlugAndUnplug).Select(n => n.Title));
            empty = Scan(second + 5, Usb.Port(1, Usb2));
            titles.AddRange(notices.Compose(Update(failed, empty), PlugAndUnplug).Select(n => n.Title));
        }

        const string problem = "Windows can't tell what is plugged into USB port", gone = "Unrecognized device disconnected";
        Assert.Equal([problem, gone, problem, gone], titles);
    }

    [Fact]
    public void AProblemIsNotNewJustBecauseItsSocketGotAnotherName()
    {
        ScanResult before = Scan(0, Usb.Port(1, Usb2), Unrecognized(Usb.Port(2, Usb2)));
        ScanResult after = Scan(5, Usb.Port(1, Usb2).Plug("Mouse", UsbSpeed.Full), Unrecognized(Usb.Port(2, Usb2)));
        var notices = new BackgroundNotices([]);
        notices.Compose(new(null, before, [], []), Problems);

        Assert.NotEqual(before.Health.Findings.Single().Title, after.Health.Findings.Single().Title);
        Assert.Empty(notices.Compose(Update(before, after), Problems));
    }

    [Fact]
    public void AProblemIsNewEvenIfAnotherOneHasTheSameTitle()
    {
        static ScanResult Hubs(int second, bool isSecondBroken) => Scan(second,
            Usb.Port(1, Usb2).PlugHub("Hub", UsbSpeed.High, "{1}", Unrecognized(Usb.Port(1, Usb2))),
            Usb.Port(2, Usb2).PlugHub("Hub", UsbSpeed.Full, "{2}", isSecondBroken ? Unrecognized(Usb.Port(1, Usb2)) : Usb.Port(1, Usb2)));
        ScanResult before = Hubs(0, isSecondBroken: false), after = Hubs(5, isSecondBroken: true);
        var notices = new BackgroundNotices([]);
        notices.Compose(new(null, before, [], []), Problems);

        Assert.Equal(before.Health.Findings.Single().Title, Assert.Single(notices.Compose(Update(before, after), Problems)).Title);
    }

    [Theory]
    [InlineData(28u, "Adapter isn't working")]
    [InlineData(null)] // Windows found one after all
    public void AMissingDriverIsNotAProblemUntilWindowsHasHadTimeToFindOne(uint? codeAfterTwoMinutes, params string[] expected)
    {
        static ScanResult Adapter(int second, uint? code)
        {
            UsbNode port = Usb.Port(1, Usb2).Plug("Adapter", UsbSpeed.Full);
            port.Pnp!.ProblemCode = code;
            return Scan(second, port);
        }

        var notices = new BackgroundNotices([]);
        ScanResult last = Scan(0, Usb.Port(1, Usb2));

        Assert.Equal(["Adapter connected"], After(Adapter(5, 28)));
        Assert.Empty(After(Adapter(65, 28)));
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(5 + 120), notices.LookAgainAt);
        Assert.Equal(expected, After(Adapter(125, codeAfterTwoMinutes)));
        Assert.Null(notices.LookAgainAt);

        IEnumerable<string> After(ScanResult scan)
        {
            LiveUpdate update = Update(last, scan);
            last = scan;
            return notices.Compose(update, Everything).Select(n => n.Title);
        }
    }

    [Fact]
    public void AWeakChargerIsNotFixedByUnpluggingIt()
    {
        ScanResult Charging(int second, bool isPluggedIn)
        {
            var snapshot = new UsbSnapshot { CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(second) };
            snapshot.PowerDelivery = new PowerDeliveryInfo { BatteryPresent = true, IsPluggedIn = isPluggedIn, IsSupplyInadequate = isPluggedIn };
            return ScanResult.From(snapshot);
        }

        ScanResult before = Charging(0, isPluggedIn: true);
        var notices = new BackgroundNotices([]);
        notices.Compose(new(null, before, [], []), Everything);

        Assert.Equal(["Charger disconnected"], notices.Compose(Update(before, Charging(5, isPluggedIn: false)), Everything).Select(n => n.Title));
    }

    [Theory]
    [InlineData(true, "A problem went away")]
    [InlineData(false, "Drive disconnected")] // unplugging it isn't a solution
    public void AProblemIsOnlyOverIfItsDeviceIsStillThere(bool isStillThere, string expected)
    {
        ScanResult before = Scan(0, SlowDrive(Usb.Port(1, Usb2)));
        UsbNode fixedDrive = SlowDrive(Usb.Port(1, Usb2));
        fixedDrive.CapableSpeed = UsbSpeed.Unknown;
        ScanResult after = Scan(5, isStillThere ? fixedDrive : Usb.Port(1, Usb2));
        var notices = new BackgroundNotices([]);
        notices.Compose(new(null, before, [], []), Everything);

        Assert.Equal([expected], notices.Compose(Update(before, after), Everything).Select(n => n.Title));
    }

    [Theory]
    [InlineData("Mouse", "Windows reported a change to Mouse")]
    [InlineData("Something else", "Windows reported USB activity")]
    public void EverythingCoversNewsThatChangesNothing(string about, string expected)
    {
        static ScanResult Same(int second) => Scan(second, Usb.Port(1, Usb2).Plug("Mouse", UsbSpeed.Full));
        LiveUpdate update = Update(Same(0), Same(5), Usb.Event(about, UsbSpeed.Full, arrived: true, "{4d1e55b2-f16f-11cf-88cb-001111000030}"));

        Assert.Empty(new BackgroundNotices([]).Compose(update, PlugAndUnplug));
        Assert.Equal([expected], new BackgroundNotices([]).Compose(update, Everything).Select(n => n.Title));
    }

    [Fact]
    public void ANotificationRemembersWhatItIsAboutAsText()
    {
        NoticeTarget target = NoticeTarget.OnMap(new Selection(SelectionKind.Device, @"USB\VID_1&PID_2\a|b,USB4\c"));

        Assert.Equal(target, NoticeTarget.Decode(target.Encode()));
        Assert.Null(NoticeTarget.Decode("Attic|Device|x"));
        Assert.Null(NoticeTarget.Decode(null));
    }

    [Fact]
    public void AnEntryFromAnEarlierDaySaysSo()
    {
        var item = new ActivityItem("Drive connected", string.Empty) { Time = DateTimeOffset.Now.AddDays(-1) };

        Assert.StartsWith(item.Time.ToString("d MMM"), item.TimeLabel);
        Assert.Equal(DateTimeOffset.Now.ToString("T").Length, new ActivityItem("Drive connected", string.Empty).TimeLabel.Length);
    }

    private static UsbNode SlowDrive(UsbNode port)
    {
        port.Plug("Drive", UsbSpeed.High).CapableSpeed = UsbSpeed.Super;
        return port;
    }

    private static UsbNode Unrecognized(UsbNode port)
    {
        port.Power!.ConnectionStatus = UsbPortConnectionStatus.DeviceFailedEnumeration;
        return port;
    }

    private static ScanResult Scan(int second, params UsbNode[] ports)
    {
        var snapshot = new UsbSnapshot { CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(second) };
        snapshot.HostControllers.Add(Usb.Controller("A", ports));
        return ScanResult.From(snapshot);
    }

    private static LiveUpdate Update(ScanResult before, ScanResult after, params UsbDeviceEvent[] events)
        => new(before, after, SnapshotDiff.Compare(before.Topology, after.Topology, events), events);
}
