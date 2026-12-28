using System.Globalization;
using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

/// <summary>The one place that names USB speeds, so every view and report uses the same words.</summary>
public static class UsbSpeeds
{
    /// <summary>The data rate alone, e.g. "480 Mbps". Empty when unknown.</summary>
    public static string Rate(UsbSpeed speed) => speed switch
    {
        UsbSpeed.Low => "1.5 Mbps",
        UsbSpeed.Full => "12 Mbps",
        UsbSpeed.High => "480 Mbps",
        UsbSpeed.Super => "5 Gbps",
        UsbSpeed.SuperPlus => "10 Gbps",
        UsbSpeed.SuperPlus20 or UsbSpeed.Usb4Gen2x2 => "20 Gbps",
        UsbSpeed.Usb4Gen3x2 => "40 Gbps",
        _ => string.Empty,
    };

    /// <summary>The rate plus the name the USB specification gives it, e.g. "480 Mbps (High Speed)".</summary>
    public static string Describe(UsbSpeed speed) => speed switch
    {
        UsbSpeed.Low => "1.5 Mbps (Low Speed)",
        UsbSpeed.Full => "12 Mbps (Full Speed)",
        UsbSpeed.High => "480 Mbps (High Speed)",
        UsbSpeed.Super => "5 Gbps (SuperSpeed)",
        UsbSpeed.SuperPlus => "10 Gbps (SuperSpeed+)",
        UsbSpeed.SuperPlus20 => "20 Gbps (SuperSpeed+ 2x2)",
        UsbSpeed.Usb4Gen2x2 => "20 Gbps (USB4)",
        UsbSpeed.Usb4Gen3x2 => "40 Gbps (USB4)",
        _ => "Unknown",
    };

    public static bool IsUsb3(UsbSpeed speed) => speed is UsbSpeed.Super or UsbSpeed.SuperPlus or UsbSpeed.SuperPlus20;

    public static string Gbps(double gbps) => gbps.ToString("0.#", CultureInfo.InvariantCulture) + " Gbps";
}
