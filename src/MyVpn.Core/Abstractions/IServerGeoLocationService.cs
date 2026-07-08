using MyVpn.Core.Models;

namespace MyVpn.Core.Abstractions;

public interface IServerGeoLocationService
{
    Task<ServerGeoLocation?> ResolveAsync(ProxyProfile profile, CancellationToken cancellationToken = default);
}
