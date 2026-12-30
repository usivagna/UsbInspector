namespace UsbInspector.Core.Models;

/// <summary>How much to tell the user while the window is out of sight. Each level includes the ones before it.</summary>
public enum NotificationLevel
{
    /// <summary>Something isn't working as it should.</summary>
    Problems,

    /// <summary>A device came, went or was plugged in somewhere else.</summary>
    PlugAndUnplug,

    /// <summary>Anything else that Windows reports about USB.</summary>
    Everything,
}

/// <summary>What the user chose on the Settings page, apart from starting at sign-in, which Windows keeps.</summary>
public sealed record AppSettings
{
    /// <summary>Closing the window leaves the app running next to the clock.</summary>
    public bool KeepRunning { get; init; }

    public bool ShowNotifications { get; init; } = true;
    public NotificationLevel NotificationLevel { get; init; } = NotificationLevel.PlugAndUnplug;

    /// <summary>
    /// The problems there were at the last scan, as short codes. Without them, one that is there to stay would be
    /// announced again every time the PC starts.
    /// </summary>
    public IReadOnlyList<string> KnownProblems { get; init; } = [];
}
