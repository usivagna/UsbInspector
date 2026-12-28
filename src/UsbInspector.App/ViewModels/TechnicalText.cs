using System.Text;
using UsbInspector.Core.Models;

namespace UsbInspector_App.ViewModels;

/// <summary>Descriptors and every raw property, as plain text for reading, searching and copying.</summary>
public static class TechnicalText
{
    public static string Build(IReadOnlyList<UsbNode> nodes)
    {
        var sb = new StringBuilder();
        foreach (UsbNode node in nodes)
        {
            if (nodes.Count > 1)
            {
                sb.AppendLine($"######## {node.InstanceId ?? node.Name}");
                sb.AppendLine();
            }

            AppendDescriptors(sb, node);
            AppendProperties(sb, node);
            AppendList(sb, "SCAN NOTES", node.Warnings);
        }

        return sb.ToString().TrimEnd();
    }

    private static void AppendDescriptors(StringBuilder sb, UsbNode node)
    {
        if (node.DeviceDescriptor is { } d)
        {
            sb.AppendLine("DEVICE DESCRIPTOR");
            sb.AppendLine($"  bcdUSB              {d.UsbVersion}");
            sb.AppendLine($"  bDeviceClass        0x{d.DeviceClass:X2}");
            sb.AppendLine($"  bDeviceSubClass     0x{d.DeviceSubClass:X2}");
            sb.AppendLine($"  bDeviceProtocol     0x{d.DeviceProtocol:X2}");
            sb.AppendLine($"  bMaxPacketSize0     {d.MaxPacketSize0}");
            sb.AppendLine($"  idVendor            {d.VendorIdHex}");
            sb.AppendLine($"  idProduct           {d.ProductIdHex}");
            sb.AppendLine($"  bcdDevice           0x{d.BcdDevice:X4}");
            sb.AppendLine($"  iManufacturer       {d.ManufacturerIndex}  {d.Manufacturer}");
            sb.AppendLine($"  iProduct            {d.ProductIndex}  {d.Product}");
            sb.AppendLine($"  iSerialNumber       {d.SerialNumberIndex}  {d.SerialNumber}");
            sb.AppendLine($"  bNumConfigurations  {d.NumConfigurations}");
            sb.AppendLine($"  (address on bus)    {node.DeviceAddress}");
            sb.AppendLine();
        }

        foreach (UsbConfigurationDescriptorInfo config in node.Configurations)
        {
            sb.AppendLine($"CONFIGURATION {config.ConfigurationValue}  {config.Description}");
            sb.AppendLine($"  bNumInterfaces      {config.NumInterfaces}");
            sb.AppendLine($"  bmAttributes        0x{config.Attributes:X2} (self-powered={config.SelfPowered}, remote-wakeup={config.RemoteWakeup})");
            sb.AppendLine($"  MaxPower            {config.MaxPowerMilliAmps} mA");
            foreach (UsbInterfaceDescriptorInfo iface in config.Interfaces)
            {
                sb.AppendLine($"  INTERFACE {iface.InterfaceNumber}.{iface.AlternateSetting}  {iface.ClassName}  {iface.Description}");
                sb.AppendLine($"    class/subclass/proto  0x{iface.InterfaceClass:X2}/0x{iface.InterfaceSubClass:X2}/0x{iface.InterfaceProtocol:X2}");
                foreach (UsbEndpointDescriptorInfo ep in iface.Endpoints)
                {
                    sb.AppendLine($"    ENDPOINT 0x{ep.EndpointAddress:X2}  {ep.Direction}  {ep.TransferType}  maxPacket={DescribePacketSize(ep.MaxPacketSize)}  interval={ep.Interval}");
                }
            }

            sb.AppendLine();
        }

        if (node.BosCapabilities.Count > 0)
        {
            sb.AppendLine("BOS CAPABILITIES");
            foreach (UsbBosCapabilityInfo cap in node.BosCapabilities)
            {
                sb.AppendLine($"  {cap.CapabilityName}  {cap.Summary}");
                sb.AppendLine($"    {Convert.ToHexString(cap.RawData)}");
            }

            sb.AppendLine();
        }

        AppendList(sb, "STRING DESCRIPTORS", node.StringDescriptors.Select(s => $"[{s.Index}] (lang 0x{s.LanguageId:X4})  {s.Value}"));
    }

    /// <summary>Bits 11 and 12 of wMaxPacketSize count the extra packets a USB 2 endpoint may send per microframe.</summary>
    private static string DescribePacketSize(int maxPacketSize)
    {
        int packets = ((maxPacketSize >> 11) & 3) + 1;
        return packets == 1 ? $"{maxPacketSize}" : $"{packets}x{maxPacketSize & 0x7FF}";
    }

    private static void AppendProperties(StringBuilder sb, UsbNode node)
    {
        if (node.Pnp is not { } pnp)
        {
            return;
        }

        AppendList(sb, "HARDWARE IDS", pnp.HardwareIds.Concat(pnp.CompatibleIds));
        AppendList(sb, "LOCATION PATHS", pnp.LocationPaths);
        AppendList(sb, "DRIVER FILTERS", pnp.UpperFilters.Select(f => $"upper: {f}").Concat(pnp.LowerFilters.Select(f => $"lower: {f}")));
        if (pnp.AllProperties.Count > 0)
        {
            sb.AppendLine("ALL PNP PROPERTIES");
            foreach (KeyValuePair<string, string> property in pnp.AllProperties.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                sb.AppendLine($"  {property.Key}");
                sb.AppendLine($"      {property.Value}");
            }

            sb.AppendLine();
        }
    }

    private static void AppendList(StringBuilder sb, string heading, IEnumerable<string> lines)
    {
        List<string> list = lines.ToList();
        if (list.Count > 0)
        {
            sb.AppendLine(heading);
            list.ForEach(line => sb.AppendLine($"  {line}"));
            sb.AppendLine();
        }
    }
}
