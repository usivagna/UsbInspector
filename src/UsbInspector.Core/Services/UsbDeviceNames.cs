using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

/// <summary>Builds readable device names from the strings a device reports about itself.</summary>
public static class UsbDeviceNames
{
    private const int LongestUsefulMaker = 24;

    private static readonly string[] CompanySuffixes = [" Ltd.", " Co.", " Inc.", " Inc", " Corporation", " Corp.", " COMPUTER INC."];

    private static readonly string[] MeaninglessMakers =
        ["generic", "usb", "unknown", "manufacturer", "usb device", "(standard", "n/a", "none"];

    /// <summary>
    /// "SanDisk" + "Ultra" → "SanDisk Ultra". The maker is left out when it is filler text or the
    /// product name already contains it. Returns null when there is no product name to build on.
    /// </summary>
    public static string? Compose(string? maker, string? product)
    {
        product = Clean(product);
        maker = Clean(maker);
        if (product is null)
        {
            return null;
        }

        if (maker is null
            || maker.Length > LongestUsefulMaker
            || product.Contains(maker, StringComparison.OrdinalIgnoreCase)
            || MeaninglessMakers.Any(m => maker.StartsWith(m, StringComparison.OrdinalIgnoreCase)))
        {
            return product;
        }

        // "Logitech, Inc." and "Logitech G Pro" already share the brand word.
        string brand = maker.Split(' ', ',', '.')[0];
        return brand.Length > 2 && product.StartsWith(brand, StringComparison.OrdinalIgnoreCase)
            ? product
            : $"{maker} {product}";
    }

    /// <summary>"Microsoft Corporation" + "Surface Laptop 4" → "Microsoft Surface Laptop 4". The PC's network name when neither is known.</summary>
    public static string ForPc(UsbSnapshot snapshot)
    {
        string? brand = Clean(snapshot.ComputerManufacturer);
        foreach (string suffix in CompanySuffixes)
        {
            if (brand?.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) == true)
            {
                brand = brand[..^suffix.Length].TrimEnd(' ', ',');
            }
        }

        string? model = Clean(snapshot.ComputerModel);
        return (brand, model) switch
        {
            (null, null) => snapshot.MachineName,
            (_, null) => brand,
            (null, _) => model,
            _ => model.StartsWith(brand, StringComparison.OrdinalIgnoreCase) ? model : $"{brand} {model}",
        };
    }

    private static string? Clean(string? text)
    {
        if (text is null)
        {
            return null;
        }

        string visible = new(text.Where(c => !char.IsControl(c)).ToArray());
        visible = visible.Trim();
        return visible.Length == 0 ? null : visible;
    }
}
