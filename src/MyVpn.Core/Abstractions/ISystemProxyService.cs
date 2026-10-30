namespace MyVpn.Core.Abstractions;

public interface ISystemProxyService
{
    Task EnableAsync(string host, int port, CancellationToken cancellationToken = default);
    Task DisableAsync(CancellationToken cancellationToken = default);
    Task<bool> RestoreSavedProxyAsync(CancellationToken cancellationToken = default);
}
