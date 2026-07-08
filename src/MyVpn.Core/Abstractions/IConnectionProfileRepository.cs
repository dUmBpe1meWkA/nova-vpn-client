using MyVpn.Core.Models;

namespace MyVpn.Core.Abstractions;

public interface IConnectionProfileRepository
{
    Task<IReadOnlyList<ProxyProfile>> LoadProfilesAsync(CancellationToken cancellationToken = default);
    Task SaveProfilesAsync(IReadOnlyList<ProxyProfile> profiles, CancellationToken cancellationToken = default);
    Task AddProfileAsync(ProxyProfile profile, CancellationToken cancellationToken = default);
    Task UpdateProfileAsync(ProxyProfile profile, CancellationToken cancellationToken = default);
    Task DeleteProfileAsync(string profileId, CancellationToken cancellationToken = default);
    Task SetFavoriteAsync(string profileId, bool isFavorite, CancellationToken cancellationToken = default);
}
