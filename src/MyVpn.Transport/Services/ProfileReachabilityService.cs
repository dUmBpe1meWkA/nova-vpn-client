using System.Diagnostics;
using System.Net;
using MyVpn.Core.Abstractions;
using MyVpn.Core.Models;
using SocketException = System.Net.Sockets.SocketException;
using TcpClient = System.Net.Sockets.TcpClient;

namespace MyVpn.Transport.Services;

public sealed class ProfileReachabilityService : IProfileReachabilityService
{
    public async Task<ReachabilityResult> CheckAsync(ProxyProfile profile, CancellationToken cancellationToken = default)
    {
        return profile.ProtocolType switch
        {
            ProtocolType.WireGuard => await CheckWireGuardAsync(profile, cancellationToken),
            ProtocolType.OpenVpn => CheckConfigProfile(profile, "OpenVPN"),
            _ => await CheckTcpAsync(profile, cancellationToken)
        };
    }

    private static async Task<ReachabilityResult> CheckTcpAsync(ProxyProfile profile, CancellationToken cancellationToken)
    {
        var result = BaseResult(profile, string.IsNullOrWhiteSpace(profile.Network) ? "TCP" : profile.Network.ToUpperInvariant());
        var validation = ValidateHostPort(profile);
        if (!string.IsNullOrWhiteSpace(validation))
            return Invalid(result, validation);

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(1400));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
            using var client = new TcpClient();
            var sw = Stopwatch.StartNew();
            await client.ConnectAsync(profile.Address, profile.Port, linked.Token);
            sw.Stop();

            result.IsReachable = true;
            result.LatencyMs = (int)Math.Max(1, sw.ElapsedMilliseconds);
            result.StatusText = $"{result.LatencyMs} ms";
            result.Details = "TCP connect succeeded.";
            return result;
        }
        catch (OperationCanceledException)
        {
            result.StatusText = "Timeout";
            result.ErrorMessage = "TCP connect timed out.";
            return result;
        }
        catch (Exception ex)
        {
            result.StatusText = "TCP error";
            result.ErrorMessage = ex.Message;
            return result;
        }
    }

    private static async Task<ReachabilityResult> CheckWireGuardAsync(ProxyProfile profile, CancellationToken cancellationToken)
    {
        var result = BaseResult(profile, "UDP");
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(profile.PrivateKey))
            missing.Add("Interface.PrivateKey");
        if (string.IsNullOrWhiteSpace(profile.InterfaceAddress))
            missing.Add("Interface.Address");
        if (string.IsNullOrWhiteSpace(profile.PublicKey))
            missing.Add("Peer.PublicKey");
        if (string.IsNullOrWhiteSpace(profile.Address) || profile.Port <= 0)
            missing.Add("Peer.Endpoint");
        if (string.IsNullOrWhiteSpace(profile.AllowedIPs))
            missing.Add("Peer.AllowedIPs");

        if (missing.Count > 0)
            return Invalid(result, $"Missing {string.Join(", ", missing)}.");

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(profile.Address, cancellationToken);
            if (addresses.Length == 0)
                return Invalid(result, "DNS returned no addresses.");

            result.IsReachable = true;
            result.StatusText = "UDP";
            result.Details = $"Endpoint DNS resolved to {addresses[0]}; UDP reachability is verified during sing-box startup.";
            return result;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            result.StatusText = "DNS error";
            result.ErrorMessage = ex.Message;
            return result;
        }
    }

    private static ReachabilityResult CheckConfigProfile(ProxyProfile profile, string protocolName)
    {
        var result = BaseResult(profile, protocolName);
        if (string.IsNullOrWhiteSpace(profile.RawConfig))
            return Invalid(result, $"{protocolName} profile is missing its raw config.");

        result.IsReachable = true;
        result.StatusText = "Config";
        result.Details = $"{protocolName} is validated during engine startup.";
        return result;
    }

    private static ReachabilityResult BaseResult(ProxyProfile profile, string transport) => new()
    {
        ProtocolType = profile.ProtocolType,
        Host = profile.Address,
        Port = profile.Port,
        Transport = transport,
        StatusText = "Check"
    };

    private static string ValidateHostPort(ProxyProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Address))
            return "Endpoint host is missing.";
        if (profile.Port <= 0 || profile.Port > 65535)
            return "Endpoint port is invalid.";
        return string.Empty;
    }

    private static ReachabilityResult Invalid(ReachabilityResult result, string error)
    {
        result.IsReachable = false;
        result.StatusText = "Invalid";
        result.ErrorMessage = error;
        return result;
    }
}
