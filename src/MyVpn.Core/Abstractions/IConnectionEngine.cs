using MyVpn.Core.Models;

namespace MyVpn.Core.Abstractions;

public interface IConnectionEngine
{
    ConnectionState State { get; }
    ProxyRuntimeInfo RuntimeInfo { get; }
    event EventHandler<ConnectionState>? StateChanged;
    bool SupportsProtocol(ProtocolType protocol);
    bool SupportsMode(ConnectionMode mode);
    Task<ConnectionStartResult> StartAsync(ProxyProfile profile, ConnectionMode mode, CancellationToken cancellationToken = default);
    Task ConnectAsync(ProxyProfile profile, CancellationToken cancellationToken = default);
    Task DisconnectAsync(CancellationToken cancellationToken = default);
}
