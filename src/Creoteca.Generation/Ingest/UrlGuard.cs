using System.Net;
using System.Net.Sockets;

namespace Creoteca.Generation.Ingest;

public sealed class BlockedUrlException(string message) : Exception(message);

public sealed class UrlGuard(Func<string, Task<IPAddress[]>> resolve)
{
    public static UrlGuard Default { get; } = new(host => Dns.GetHostAddressesAsync(host));

    public async Task CheckAsync(Uri url)
    {
        if (!url.IsAbsoluteUri || url.Scheme is not ("http" or "https"))
            throw new BlockedUrlException($"Only http and https are allowed: {url}");

        var host = url.DnsSafeHost;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
            throw new BlockedUrlException($"Local host is not allowed: {url}");

        IPAddress[] addresses;
        if (IPAddress.TryParse(host, out var literal))
            addresses = [literal];
        else
        {
            try
            {
                addresses = await resolve(host);
            }
            catch (SocketException e)
            {
                throw new BlockedUrlException($"Host {host} does not resolve: {e.Message}");
            }
        }

        if (addresses.Length == 0)
            throw new BlockedUrlException($"Host {host} does not resolve");
        foreach (var address in addresses)
            if (!IsPublic(address))
                throw new BlockedUrlException($"Address {address} of {host} is not public");
    }

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            return IsPublic(address.MapToIPv4());
        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => IsPublicV4(address.GetAddressBytes()),
            AddressFamily.InterNetworkV6 => IsPublicV6(address),
            _ => false,
        };
    }

    static bool IsPublicV4(byte[] b) => !(
        b[0] == 0
        || b[0] == 10
        || b[0] == 127
        || b[0] == 100 && b[1] >= 64 && b[1] <= 127
        || b[0] == 169 && b[1] == 254
        || b[0] == 172 && b[1] >= 16 && b[1] <= 31
        || b[0] == 192 && b[1] == 0 && b[2] == 0
        || b[0] == 192 && b[1] == 0 && b[2] == 2
        || b[0] == 192 && b[1] == 168
        || b[0] == 198 && (b[1] == 18 || b[1] == 19)
        || b[0] == 198 && b[1] == 51 && b[2] == 100
        || b[0] == 203 && b[1] == 0 && b[2] == 113
        || b[0] >= 224);

    static bool IsPublicV6(IPAddress address)
    {
        if (IPAddress.IPv6Loopback.Equals(address) || IPAddress.IPv6None.Equals(address)
            || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast)
            return false;

        var b = address.GetAddressBytes();
        if ((b[0] & 0xFE) == 0xFC)
            return false;
        if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B)
            return IsPublicV4(b[12..16]);
        if (b[0] == 0x20 && b[1] == 0x02)
            return IsPublicV4(b[2..6]);
        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x00)
            return false;
        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8)
            return false;
        return true;
    }
}
