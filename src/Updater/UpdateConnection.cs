using System.Net;
using System.Net.Sockets;

namespace VscnLanguagePackUpdater;

internal static class UpdateConnection
{
    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, endpoint.AddressFamily, token);
        return await ConnectFirstAsync(addresses, endpoint.Port, OpenSocketAsync, token);
    }

    internal static async Task<Stream> ConnectFirstAsync(
        IPAddress[] addresses, int port, Func<IPEndPoint, CancellationToken, ValueTask<Stream>> connect, CancellationToken token)
    {
        if (addresses.Length == 0) throw new SocketException((int)SocketError.HostNotFound);
        if (addresses.Length == 1) return await connect(new IPEndPoint(addresses[0], port), token);

        // Interleave the address families so an unreachable first route cannot use the whole request timeout.
        var ordered = addresses.GroupBy(address => address.AddressFamily)
            .SelectMany(family => family.Select((address, index) => (address, index)))
            .OrderBy(item => item.index);
        using var attempts = CancellationTokenSource.CreateLinkedTokenSource(token);
        Stream? winner = null;
        SocketException? lastFailure = null;
        try
        {
            await Task.WhenAll(ordered.Select((item, index) => TryAddressAsync(item.address, index)));
            token.ThrowIfCancellationRequested();
            return winner ?? throw lastFailure ?? new SocketException((int)SocketError.NotConnected);
        }
        catch
        {
            winner?.Dispose();
            throw;
        }

        async Task TryAddressAsync(IPAddress address, int index)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(index * 250), attempts.Token);
                var stream = await connect(new IPEndPoint(address, port), attempts.Token);
                if (Interlocked.CompareExchange(ref winner, stream, null) is null)
                    attempts.Cancel();
                else
                    stream.Dispose();
            }
            catch (OperationCanceledException) when (attempts.IsCancellationRequested) { }
            catch (SocketException ex) { Interlocked.Exchange(ref lastFailure, ex); }
        }
    }

    private static async ValueTask<Stream> OpenSocketAsync(IPEndPoint endpoint, CancellationToken token)
    {
        var socket = new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.NoDelay = true;
            await socket.ConnectAsync(endpoint, token);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
