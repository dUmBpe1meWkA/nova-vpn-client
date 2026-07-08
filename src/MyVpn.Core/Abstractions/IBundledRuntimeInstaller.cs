using MyVpn.Core.Models;

namespace MyVpn.Core.Abstractions;

public interface IBundledRuntimeInstaller
{
    Task<BundledRuntimeInstallResult> EnsureBundledRuntimesInstalledAsync(AppSettings settings, CancellationToken cancellationToken = default);
    Task<string> UseBundledXrayAsync(AppSettings settings, CancellationToken cancellationToken = default);
    Task<string> UseBundledSingBoxAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
