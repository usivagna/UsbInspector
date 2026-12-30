namespace UsbInspector.Core.Services;

/// <summary>How to restart a device, which depends on whether anyone can reach its plug.</summary>
/// <param name="BuiltInTo">What the device is part of: <see cref="ThePc"/>, or the name of a dock. Null when it has a plug of its own.</param>
public readonly record struct Restarting(string? BuiltInTo)
{
    public const string ThePc = "the PC";

    public string Advice => BuiltInTo switch
    {
        null => "Unplug it, wait a few seconds and plug it back in. If that doesn't help, try another cable or socket.",
        ThePc => "Shut the PC down completely, then start it again. If that doesn't help, look for driver and firmware updates from the PC's maker.",
        _ => $"Unplug {BuiltInTo}, wait a few seconds and plug it back in.",
    };
}

/// <summary>Plain-language versions of the Device Manager error codes a USB device can show.</summary>
/// <param name="MayPass">Windows may be about to solve it: by finding a driver, or by finishing what it is doing.</param>
public readonly record struct DeviceProblem(string Meaning, string NextStep, bool MayPass = false)
{
    /// <param name="code">The Device Manager error code.</param>
    /// <param name="builtInTo">See <see cref="Restarting.BuiltInTo"/>.</param>
    public static DeviceProblem FromCode(uint code, string? builtInTo = null)
    {
        const string restartPc = "Restart the PC.";
        string reconnect = new Restarting(builtInTo).Advice;
        string reinstall = "In Device Manager, right-click the device, choose Uninstall device, then "
            + (builtInTo is null ? "unplug it and plug it back in." : "restart the PC.");

        return code switch
        {
            1 => new("Windows has no working configuration for it.", reinstall, MayPass: true),
            10 => new("It was recognized but failed to start.", reconnect),
            12 => new("The PC has run out of a resource it needs.", "Unplug devices you aren't using, then try again."),
            14 or 38 => new("Its driver can't load until the PC restarts.", restartPc),
            18 or 19 or 31 or 37 or 39 or 40 or 41 => new("Its driver is damaged or didn't load.", reinstall),
            21 or 46 => new("Windows is in the middle of removing it.", "Wait a moment, then refresh.", MayPass: true),
            22 => new("Someone, or an app, disabled it.", "In Device Manager, right-click the device and choose Enable device."),
            24 or 45 => new("Windows has a record of it but can't reach it.", reconnect),
            28 => new("No driver is installed for it.", builtInTo == Restarting.ThePc
                ? "Check Windows Update, including optional updates, or get the driver from the PC maker's website."
                : "Check Windows Update, including optional updates, or get the driver from the maker's website.", MayPass: true),
            32 => new("The driver service it needs is disabled.", reinstall),
            43 => new("It stopped after reporting a fault.", builtInTo is null
                ? "Try another cable and another socket. If the same error follows the device to another PC, the device is faulty."
                : reconnect),
            44 => new("An app or service shut it down.", restartPc),
            47 => new("It was ejected but is still plugged in.", "Unplug it and plug it back in to use it again."),
            48 => new("Windows blocked its driver because the driver is known to cause problems.", "Get an updated driver from the maker's website."),
            52 => new("Its driver isn't digitally signed, so Windows won't run it.", "Get a signed driver from the maker's website."),
            54 => new("It failed and is being reset.", "Wait a moment, then refresh. " + reconnect, MayPass: true),
            _ => new("Windows reported a problem with it.", reconnect),
        };
    }
}
