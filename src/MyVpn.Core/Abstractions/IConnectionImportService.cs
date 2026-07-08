using MyVpn.Core.Models;

namespace MyVpn.Core.Abstractions;

public interface IConnectionImportService
{
    Task<ConnectionProfileImportResult> ImportFromTextAsync(string text, CancellationToken cancellationToken = default);
    Task<ConnectionProfileImportResult> ImportFromFileAsync(string filePath, CancellationToken cancellationToken = default);
    Task<ConnectionProfileImportResult> ImportFromManualInputAsync(ManualConnectionInput input, CancellationToken cancellationToken = default);
}
