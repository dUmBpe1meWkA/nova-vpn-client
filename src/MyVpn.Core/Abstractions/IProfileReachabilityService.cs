using MyVpn.Core.Models;

namespace MyVpn.Core.Abstractions;

public interface IProfileReachabilityService
{
    Task<ReachabilityResult> CheckAsync(ProxyProfile profile, CancellationToken cancellationToken = default);
}
