using MyVpn.Core.Models;

namespace MyVpn.Core.Abstractions;

public interface ICoreToolsService
{
    string GetXrayPath(AppSettings settings);
    string GetSingBoxPath(AppSettings settings);
    string GetOpenVpnPath(AppSettings settings);
    void SetXrayPath(AppSettings settings, string path);
    void SetSingBoxPath(AppSettings settings, string path);
    void SetOpenVpnPath(AppSettings settings, string path);
    Task<RuntimeToolStatus> ValidateXrayAsync(AppSettings settings, CancellationToken cancellationToken = default);
    Task<RuntimeToolStatus> ValidateSingBoxAsync(AppSettings settings, CancellationToken cancellationToken = default);
    Task<RuntimeToolStatus> ValidateOpenVpnAsync(AppSettings settings, CancellationToken cancellationToken = default);
    Task<TunAvailabilityStatus> CheckTunAvailabilityAsync(AppSettings settings, CancellationToken cancellationToken = default);
    Task<RuntimeToolsSnapshot> ValidateAllAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
