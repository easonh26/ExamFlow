using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace QuizSys.Core.Services;

using QuizSys.Core.Models;

public sealed class NetworkAddressService
{
    public IReadOnlyList<NetworkAddress> GetAddresses()
    {
        var result = new List<NetworkAddress>();

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                IPInterfaceProperties properties;
                try
                {
                    properties = nic.GetIPProperties();
                }
                catch
                {
                    continue;
                }

                foreach (var unicast in properties.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                    {
                        continue;
                    }

                    var ip = unicast.Address;
                    if (IPAddress.IsLoopback(ip) || IsLinkLocal(ip) || IsUnspecified(ip))
                    {
                        continue;
                    }

                    var text = ip.ToString();
                    if (result.Any(x => x.Ip == text))
                    {
                        continue;
                    }

                    result.Add(new NetworkAddress
                    {
                        Ip = text,
                        AdapterName = nic.Name,
                        IsPrivate = IsPrivate(ip)
                    });
                }
            }
        }
        catch
        {
            // Fall back to host name below.
        }

        return result
            .OrderByDescending(address => address.IsPrivate)
            .ThenBy(address => address.Ip, StringComparer.Ordinal)
            .ToArray();
    }

    public IReadOnlyList<ServerUrl> GetUrls(int port)
    {
        if (port <= 0)
        {
            return Array.Empty<ServerUrl>();
        }

        var addresses = GetAddresses();
        var urls = new List<ServerUrl>();
        var first = true;

        foreach (var address in addresses)
        {
            urls.Add(new ServerUrl
            {
                Label = first ? "主要網址" : address.AdapterName,
                Url = $"http://{address.Ip}:{port}",
                IsPrimary = first
            });
            first = false;
        }

        if (!string.IsNullOrWhiteSpace(Environment.MachineName))
        {
            urls.Add(new ServerUrl
            {
                Label = "主機名稱",
                Url = $"http://{Environment.MachineName}:{port}",
                IsPrimary = false
            });
        }

        urls.Add(new ServerUrl
        {
            Label = "本機測試",
            Url = $"http://localhost:{port}",
            IsPrimary = false
        });

        return urls;
    }

    public static bool IsPrivate(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        if (bytes.Length != 4)
        {
            return false;
        }

        return bytes[0] == 10
            || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
            || (bytes[0] == 192 && bytes[1] == 168);
    }

    public static bool IsLinkLocal(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254;
    }

    private static bool IsUnspecified(IPAddress address) =>
        address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any);
}
