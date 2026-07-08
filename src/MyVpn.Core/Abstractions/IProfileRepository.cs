using MyVpn.Core.Models;

namespace MyVpn.Core.Abstractions;

public interface IProfileRepository
{
    Task SaveAsync(ProxyProfile profile, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProxyProfile>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<ProxyProfile?> GetActiveAsync(CancellationToken cancellationToken = default);
    Task SetActiveAsync(string profileId, CancellationToken cancellationToken = default);
    Task DeleteAsync(string profileId, CancellationToken cancellationToken = default);
}
