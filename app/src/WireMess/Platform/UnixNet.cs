using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using WireMess.Core;

namespace WireMess.Platform;

/// <summary>Physical Ethernet/Wi-Fi links from .NET, filtered for the virtual adapters Linux and macOS pile up.</summary>
internal static class UnixNet
{
    static readonly Regex Skip = new(@"^(lo|utun|veth|br-|virbr|docker|tun|tap|wg|awdl|llw|ip6tnl|sit|anpi)", RegexOptions.IgnoreCase);

    public static List<NetInfo> ReadNet()
    {
        string Speed(long bps) => bps <= 0 ? "0 bps" : bps >= 1_000_000_000 ? $"{bps / 1e9:0.#} Gbps" : $"{bps / 1e6:0} Mbps";
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 && !Skip.IsMatch(n.Name))
            .Select(n => new NetInfo(n.Name,
                System.OperatingSystem.IsLinux() && Directory.Exists($"/sys/class/net/{n.Name}/wireless") ? "Wi-Fi adapter"
                : System.OperatingSystem.IsLinux() ? "Ethernet adapter"
                : n.Description,
                n.OperationalStatus == OperationalStatus.Up, Speed(n.OperationalStatus == OperationalStatus.Up ? n.Speed : 0)))
            .ToList();
    }
}
