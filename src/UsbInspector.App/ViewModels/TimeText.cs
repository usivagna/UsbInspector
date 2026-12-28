namespace UsbInspector_App.ViewModels;

public static class Text
{
    /// <summary>"1 socket", "3 sockets".</summary>
    public static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? string.Empty : "s")}";
}

public static class TimeText
{
    /// <summary>"Today, 18:07" or "26 Dec 2026, 18:07", in local time and the user's clock format.</summary>
    public static string Format(DateTimeOffset? time)
    {
        if (time is null)
        {
            return "Not recorded";
        }

        DateTimeOffset local = time.Value.ToLocalTime();
        return local.Date == DateTimeOffset.Now.Date ? $"Today, {local:t}" : $"{local:d MMM yyyy}, {local:t}";
    }
}
