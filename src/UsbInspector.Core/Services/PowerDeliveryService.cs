using System.Globalization;
using Windows.Devices.Power;
using Windows.System.Power;

namespace UsbInspector.Core.Services;

/// <summary>
/// The PC's own charging state. Windows does not say which socket power arrives through, nor expose the
/// USB Power Delivery contract, so this describes the whole PC rather than a port.
/// </summary>
public sealed class PowerDeliveryInfo
{
    public bool BatteryPresent { get; init; }
    public string? ChargingState { get; init; }

    /// <summary>Power flowing into the battery. Negative while the battery is draining.</summary>
    public double? ChargeRateWatts { get; init; }

    public int? RemainingCapacityMilliwattHours { get; init; }
    public int? FullChargeCapacityMilliwattHours { get; init; }
    public bool IsPluggedIn { get; init; }

    /// <summary>True when Windows considers the connected charger too weak for this PC.</summary>
    public bool IsSupplyInadequate { get; init; }

    public string Describe()
    {
        if (!BatteryPresent)
        {
            return "No battery";
        }

        string? watts = ChargeRateWatts is double rate and not 0
            ? Math.Abs(rate).ToString("0.#", CultureInfo.CurrentCulture) + " W"
            : null;
        return (IsPluggedIn, ChargeRateWatts) switch
        {
            (true, > 0) => $"Charging at {watts}",
            (true, < 0) => $"Plugged in, but still using {watts} from the battery",
            (true, _) => "Plugged in, not charging",
            (false, < 0) => $"On battery, using {watts}",
            _ => "On battery",
        };
    }
}

public static class PowerDeliveryService
{
    public static PowerDeliveryInfo Read()
    {
        try
        {
            BatteryReport report = Battery.AggregateBattery.GetReport();
            PowerSupplyStatus supply = PowerManager.PowerSupplyStatus;
            return new PowerDeliveryInfo
            {
                BatteryPresent = report.Status != BatteryStatus.NotPresent,
                ChargingState = report.Status.ToString(),
                ChargeRateWatts = report.ChargeRateInMilliwatts / 1000.0,
                RemainingCapacityMilliwattHours = report.RemainingCapacityInMilliwattHours,
                FullChargeCapacityMilliwattHours = report.FullChargeCapacityInMilliwattHours,
                IsPluggedIn = supply != PowerSupplyStatus.NotPresent,
                IsSupplyInadequate = supply == PowerSupplyStatus.Inadequate,
            };
        }
        catch (Exception)
        {
            return new PowerDeliveryInfo { ChargingState = "Unavailable" };
        }
    }
}
