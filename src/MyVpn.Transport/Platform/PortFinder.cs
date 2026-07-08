using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace MyVpn.Transport.Platform;

public static class PortFinder
{
    public static int GetAvailablePort(int preferredPort)
    {
        if (IsPortAvailable(preferredPort))
            return preferredPort;

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public static bool IsPortAvailable(int port)
    {
        var ipProperties = IPGlobalProperties.GetIPGlobalProperties();
        var tcpListeners = ipProperties.GetActiveTcpListeners();
        var udpListeners = ipProperties.GetActiveUdpListeners();

        return tcpListeners.All(endpoint => endpoint.Port != port) &&
               udpListeners.All(endpoint => endpoint.Port != port);
    }

    public static async Task<bool> WaitUntilListeningAsync(int port, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var started = DateTime.UtcNow;
        while (DateTime.UtcNow - started < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var client = new TcpClient();
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken);
                return true;
            }
            catch
            {
                await Task.Delay(150, cancellationToken);
            }
        }

        return false;
    }
}
