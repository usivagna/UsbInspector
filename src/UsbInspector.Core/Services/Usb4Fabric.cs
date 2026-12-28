namespace UsbInspector.Core.Services;

/// <summary>Pure helpers for interpreting USB4 fabric data (topology IDs, link bandwidth).</summary>
public static class Usb4Fabric
{
    /// <summary>Formats a 7-byte topology ID as "a:b:c:d:e:f:g".</summary>
    public static string FormatTopologyId(byte[]? topologyId)
    {
        if (topologyId is null || topologyId.Length == 0)
        {
            return string.Empty;
        }

        return string.Join(":", topologyId.Select(b => b.ToString()));
    }

    /// <summary>
    /// The topology ID of a router's upstream parent: the same route with the deepest non-zero hop
    /// cleared. The host router's own topology ID is all-zeros and has no parent (returns null).
    /// </summary>
    public static byte[]? ParentTopologyId(byte[]? topologyId)
    {
        int lastNonZero = topologyId is null ? -1 : Array.FindLastIndex(topologyId, b => b != 0);
        if (lastNonZero < 0)
        {
            return null;
        }

        var parent = (byte[])topologyId!.Clone();
        parent[lastNonZero] = 0;
        return parent;
    }

    /// <summary>True for the root router, whose topology ID is all zeros.</summary>
    public static bool IsRoot(string? topologyId)
        => topologyId is not null && topologyId.Split(':').All(part => part is "0" or "");

    /// <summary>
    /// The host router port a router hangs off: the first hop of its topology ID, which is that port's
    /// lane 0 adapter number. Null for the root router itself.
    /// </summary>
    public static int? HostPort(string? topologyId)
        => int.TryParse(topologyId?.Split(':')[0], out int port) && port > 0 ? port : null;

    /// <summary>Result of interpreting a USB4 port's negotiated link.</summary>
    public readonly record struct LinkBandwidth(double DownGbps, double UpGbps, int Generation, int Lanes);

    /// <summary>
    /// Computes link bandwidth from the raw LANE_ADP_CS_1 "Current Link Speed" and "Negotiated Link Width"
    /// fields. Speed is one-hot: 8h = Gen 2 (10 Gbps per lane), 4h = Gen 3 (20), 2h = Gen 4 (40).
    /// Width is one-hot too: 1h = one lane, 2h = two, 4h/8h = asymmetric (three lanes out or in, one back).
    /// </summary>
    public static LinkBandwidth? ComputeBandwidth(
        byte currentLinkSpeed, byte negotiatedLinkWidth, bool laneBonded, bool isDownstreamPort = false)
    {
        (int generation, int perLaneGbps) = FastestOf(currentLinkSpeed);
        if (generation == 0)
        {
            return null;
        }

        bool threeOut = (negotiatedLinkWidth & 0x4) != 0;
        bool threeIn = (negotiatedLinkWidth & 0x8) != 0;
        if (threeOut || threeIn)
        {
            // "Out" is away from the PC only when the port itself faces away from it.
            bool wideTowardsDevice = threeOut == isDownstreamPort;
            return new LinkBandwidth(perLaneGbps * (wideTowardsDevice ? 3 : 1), perLaneGbps * (wideTowardsDevice ? 1 : 3), generation, 4);
        }

        int lanes = laneBonded || (negotiatedLinkWidth & 0x2) != 0 ? 2 : 1;
        return new LinkBandwidth(perLaneGbps * lanes, perLaneGbps * lanes, generation, lanes);
    }

    /// <summary>
    /// The most a port can do in each direction, from the LANE_ADP_CS_0 "Supported Link Speeds" and "Supported
    /// Link Widths" fields. They use the same bits as the current values, with one set for each that is supported.
    /// </summary>
    public static double? SupportedGbps(byte supportedLinkSpeeds, byte supportedLinkWidths)
    {
        int perLaneGbps = FastestOf(supportedLinkSpeeds).PerLaneGbps;
        return perLaneGbps == 0 ? null : perLaneGbps * ((supportedLinkWidths & 0x2) != 0 ? 2 : 1);
    }

    private static (int Generation, int PerLaneGbps) FastestOf(byte linkSpeeds) =>
        (linkSpeeds & 0x2) != 0 ? (4, 40) :
        (linkSpeeds & 0x4) != 0 ? (3, 20) :
        (linkSpeeds & 0x8) != 0 ? (2, 10) : (0, 0);

    /// <summary>
    /// Names what a router was built to, from its ROUTER_CS_4 version byte: major version in the top three
    /// bits, minor below. Routers from before USB4 have no major version.
    /// </summary>
    public static string DescribeVersion(byte version)
        => version >> 5 == 0 ? "Thunderbolt 3" : $"USB4 {version >> 5}.{version & 0x1F}";
}