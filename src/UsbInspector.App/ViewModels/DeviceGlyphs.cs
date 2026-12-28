using UsbInspector.Core.Models;
using UsbInspector.Core.Services;

namespace UsbInspector_App.ViewModels;

/// <summary>Segoe Fluent Icons glyphs for device categories.</summary>
public static class DeviceGlyphs
{
    public const string Unrecognized = "\uE9CE"; // question mark

    public static string For(PhysicalDevice device)
        => device.Failure is not null ? Unrecognized : For(UsbDeviceClassifier.Classify(device.Primary));

    public static string For(UsbDeviceCategory category) => category switch
    {
        UsbDeviceCategory.HostController => "\uE950",
        UsbDeviceCategory.Hub => "\uE964",
        UsbDeviceCategory.Keyboard => "\uE765",
        UsbDeviceCategory.Mouse => "\uE962",
        UsbDeviceCategory.InputDevice => "\uE961",
        UsbDeviceCategory.Storage => "\uEDA2",
        UsbDeviceCategory.Camera => "\uE722",
        UsbDeviceCategory.Audio => "\uE7F5",
        UsbDeviceCategory.Printer => "\uE749",
        UsbDeviceCategory.Scanner => "\uE8FE",
        UsbDeviceCategory.Network => "\uE839",
        UsbDeviceCategory.Phone => "\uE8EA",
        UsbDeviceCategory.SmartCard => "\uE963",
        UsbDeviceCategory.SerialPort => "\uE756",
        UsbDeviceCategory.Fingerprint => "\uE928",
        UsbDeviceCategory.Usb4Router => "\uE945",
        UsbDeviceCategory.Bluetooth => "\uE702",
        UsbDeviceCategory.Wireless => "\uE701",
        UsbDeviceCategory.UsbCAdapter => "\uE8AB",
        UsbDeviceCategory.Display => "\uE7F4",
        _ => "\uE88E",
    };
}
