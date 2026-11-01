using System.Net;
using System.Net.Sockets;

namespace Creoteca.Generation.Ingest;

public sealed class GuardedHttp : IDisposable
{
    const int MaxRedirects = 5;

    readonly UrlGuard guard;
    readonly HttpClient http;

    public GuardedHttp(UrlGuard guard, HttpMessageHandler? handler = null)
    {
        this.guard = guard;
        http = new HttpClient(handler ?? CreateHandler(), true) { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; CreotecaBot/0.1)");
    }

    public async Task<byte[]> DownloadAsync(Uri url, long maxBytes)
    {
        var current = url;
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            await guard.CheckAsync(current);
            using var response = await http.GetAsync(current, HttpCompletionOption.ResponseHeadersRead);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                current = location.IsAbsoluteUri ? location : new Uri(current, location);
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > maxBytes)
                throw new InvalidOperationException($"{current} is larger than {maxBytes} bytes");

            await using var stream = await response.Content.ReadAsStreamAsync();
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk)) > 0)
            {
                if (buffer.Length + read > maxBytes)
                    throw new InvalidOperationException($"{current} is larger than {maxBytes} bytes");
                buffer.Write(chunk, 0, read);
            }
            return buffer.ToArray();
        }
        throw new InvalidOperationException($"Too many redirects from {url}");
    }

    static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectCallback = async (context, cancellationToken) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
            var address = addresses.FirstOrDefault(UrlGuard.IsPublic);
            if (address is null || addresses.Any(a => !UrlGuard.IsPublic(a)))
                throw new BlockedUrlException($"Host {context.DnsEndPoint.Host} resolves to a non-public address");
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(address, context.DnsEndPoint.Port, cancellationToken);
                return new NetworkStream(socket, true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    public void Dispose() => http.Dispose();
}
