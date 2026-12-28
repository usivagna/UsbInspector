using System.Text;
using UsbInspector.Core.Interop;
using UsbInspector.Core.Models;
using UsbInspector.Core.Services;

namespace UsbInspector.Core.Tests;

/// <summary>Decoding of what the hub driver, firmware and devices report as raw bytes and flags.</summary>
public class HubDataTests
{
    [Theory]
    [InlineData(2, 0x0, null, UsbSpeed.High)]
    [InlineData(2, 0x3, null, UsbSpeed.Super)] // the older query still says High Speed here
    [InlineData(2, 0xF, 10.0, UsbSpeed.SuperPlus)]
    [InlineData(2, 0xF, 20.0, UsbSpeed.SuperPlus20)]
    [InlineData(2, 0xF, null, UsbSpeed.SuperPlus)] // Windows too old to report the exact rate
    public void NewerFlagsOverruleTheOldSpeedByte(byte speedByte, uint flags, double? gbps, UsbSpeed expected)
        => Assert.Equal(expected, HubTopologyWalker.MapSpeed(speedByte, new NodeConnectionV2(0x7, flags), gbps));

    [Theory]
    [InlineData(UsbSpeed.High, 0x2, UsbSpeed.Super)]
    [InlineData(UsbSpeed.Super, 0xB, UsbSpeed.SuperPlus)]
    [InlineData(UsbSpeed.Super, 0x3, UsbSpeed.Unknown)] // already as fast as it gets
    [InlineData(UsbSpeed.High, 0x0, UsbSpeed.Unknown)]
    public void CapableSpeedIsOnlyReportedWhenItBeatsTheLink(UsbSpeed actual, uint flags, UsbSpeed expected)
        => Assert.Equal(expected, HubTopologyWalker.FindCapableSpeed(actual, new NodeConnectionV2(0x7, flags), []));

    [Fact]
    public void ASlowLinkIsRecognizedFromTheDevicesOwnDescriptor()
    {
        // SuperSpeed capability: supported speeds are at offset 4; offset 6 is the lowest full-function speed.
        List<UsbBosCapabilityInfo> bos = DescriptorParser.ParseBos(
            [5, 0x0F, 15, 0, 1, /* capability */ 10, 0x10, 0x03, 0x00, 0x0E, 0x00, 0x01, 0x0A, 0xFF, 0x07]);

        Assert.Equal("Supported speeds: Full, High, SuperSpeed", Assert.Single(bos).Summary);
        Assert.Equal(UsbSpeed.Super, HubTopologyWalker.FindCapableSpeed(UsbSpeed.High, null, bos));
    }

    [Theory]
    [InlineData(0x000A4031u, 0u, 10)] // mantissa 10, exponent 3 (Gbps), one lane
    [InlineData(0x000A4031u, 1u, 20)]
    [InlineData(0x00050030u, 0u, 5)]
    public void SublinkSpeedIsPerLane(uint attribute, uint zeroBasedLanes, double expected)
        => Assert.Equal(expected, HubQueries.SublinkGbps(attribute, zeroBasedLanes));

    [Fact]
    public void ConnectorPropertiesNameTheCompanionPort()
    {
        var buffer = new byte[256];
        BitConverter.TryWriteBytes(buffer.AsSpan(14, 2), (ushort)2);
        Encoding.Unicode.GetBytes(@"\??\USB#ROOT_HUB30#5&1#{guid}").CopyTo(buffer, 16);

        UsbCompanionPort companion = HubQueries.ParseCompanion(buffer)!;

        Assert.Equal(2u, companion.PortNumber);
        Assert.Equal(UsbPaths.Normalize(@"\\?\usb#root_hub30#5&1#{GUID}"), UsbPaths.Normalize(companion.HubPath));
        Assert.Null(HubQueries.ParseCompanion(new byte[256])); // port 0 means there are no more
        Assert.True(HubQueries.ParsePortProperties(0x9) is { IsTypeC: true, IsUserConnectable: true });
    }

    [Fact]
    public void FirmwareLocationIsDecodedFromTheRightBits()
    {
        // The camera of a Surface Laptop 4: a real buffer whose answer can be checked by looking.
        PhysicalLocation location = PhysicalLocation.Decode(Convert.FromHexString("82000000000000002501000300000000FFFFFFFF"))!;

        Assert.Equal(("Front", "Upper", true, true), (location.Panel, location.Vertical, location.IsInLid, location.IsUserVisible));
    }

    [Fact]
    public void BillboardTellsWhichAlternateModesFailed()
    {
        var capability = new byte[52];
        capability[4] = 2;                                      // two alternate modes
        capability[8] = 0b1110;                                 // first: tried and failed (10), second: working (11)
        (capability[44], capability[45]) = (0x01, 0xFF);        // DisplayPort
        (capability[48], capability[49]) = (0x87, 0x80);        // Thunderbolt 3

        Assert.Equal(
            [("DisplayPort", "Tried, but failed"), ("Thunderbolt 3", UsbAltModeInfo.Working)],
            DescriptorParser.ParseBillboard(capability).Select(m => (m.Name, m.State)));
    }

    [Theory]
    [InlineData(false, 224)]
    [InlineData(true, 896)]
    public void AUsb3DeviceStatesItsPowerInBiggerSteps(bool isAtUsb3Speed, int expected)
        => Assert.Equal(expected, DescriptorParser.ParseConfiguration([9, 2, 9, 0, 1, 1, 0, 0x80, 112], isAtUsb3Speed)!.MaxPowerMilliAmps);

    [Theory]
    [InlineData("2006-06-21T00:00:00Z", "2006-06-21")] // a driver's date, wherever in the world the PC is
    [InlineData("2026-12-26T19:00:05Z", "2026-12-26 19:00:05 UTC")]
    public void StoredDatesAreShownInUtc(string stored, string expected)
    {
        const uint fileTime = 0x10;
        byte[] data = BitConverter.GetBytes(DateTimeOffset.Parse(stored, System.Globalization.CultureInfo.InvariantCulture).ToFileTime());
        Assert.Equal(expected, DevProp.Format((Windows.Win32.Devices.Properties.DEVPROPTYPE)fileTime, data));
    }

    [Theory]
    [InlineData(1, "D0")]
    [InlineData(4, "D3")]
    [InlineData(0, null)]
    public void PowerStateIsReadPastTheSizeField(int state, string? expected)
        => Assert.Equal(expected, PnpPropertyReader.DecodePowerState([56, 0, 0, 0, (byte)state, 0, 0, 0]));

    [Theory]
    [InlineData(@"USB\VID_0781&PID_5581\4C530001230101109573", "0781:5581", "4C530001230101109573")]
    [InlineData(@"USB\VID_046D&PID_C548\6&2a1b3c4d&0&3", "046D:C548", null)] // made up by Windows from the port
    public void HistoryOnlyShowsSerialNumbersThatAreReal(string instanceId, string hardwareId, string? serial)
    {
        Assert.Equal(hardwareId, DeviceHistoryReader.HardwareIdFrom(instanceId));
        Assert.Equal(serial, DeviceHistoryReader.SerialNumberFrom(instanceId));
    }
}
