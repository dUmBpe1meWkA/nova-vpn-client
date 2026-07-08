using MyVpn.Core.Models;

namespace MyVpn.Core.Abstractions;

public interface IConnectionProfileParser
{
    string Name { get; }
    bool CanParse(string input, string? fileName = null);
    Task<IReadOnlyList<ProxyProfile>> ParseAsync(string input, string? fileName = null, CancellationToken cancellationToken = default);
}
