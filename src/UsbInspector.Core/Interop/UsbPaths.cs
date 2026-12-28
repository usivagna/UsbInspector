namespace UsbInspector.Core.Interop;

/// <summary>
/// Hub symbolic links arrive in several spellings (<c>USB#ROOT_HUB30#…</c>, <c>\\?\usb#root_hub30#…</c>).
/// This produces one comparable form.
/// </summary>
public static class UsbPaths
{
    private static readonly string[] Prefixes = [@"\\?\", @"\\.\", @"\??\"];

    public static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string trimmed = path.Trim();
        foreach (string prefix in Prefixes)
        {
            if (trimmed.StartsWith(prefix, StringComparison.Ordinal))
            {
                trimmed = trimmed[prefix.Length..];
                break;
            }
        }

        return trimmed.ToLowerInvariant();
    }
}
