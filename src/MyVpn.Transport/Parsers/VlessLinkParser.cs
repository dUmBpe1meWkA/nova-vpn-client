using MyVpn.Core.Abstractions;
using MyVpn.Core.Models;

namespace MyVpn.Transport.Parsers;

public sealed class VlessLinkParser : ILinkParser
{
    public ProxyProfile Parse(string rawLink)
    {
        if (string.IsNullOrWhiteSpace(rawLink))
            throw new ArgumentException("Ссылка пустая.");

        if (!rawLink.StartsWith("vless://", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Сейчас поддерживается только формат vless://...");

        var uri = new Uri(rawLink);
        var query = ParseQuery(uri.Query);
        var name = Uri.UnescapeDataString(uri.Fragment.TrimStart('#'));

        return new ProxyProfile
        {
            Name = string.IsNullOrWhiteSpace(name) ? uri.Host : name,
            RawLink = rawLink,
            Address = uri.Host,
            Port = uri.Port,
            UserId = uri.UserInfo,
            Security = Get(query, "security"),
            Network = Get(query, "type"),
            Sni = Get(query, "sni"),
            Country = First(query, "country", "countryName", "location"),
            CountryCode = First(query, "countryCode", "country_code", "cc"),
            City = First(query, "city"),
            PublicKey = Get(query, "pbk"),
            ShortId = Get(query, "sid"),
            Fingerprint = Get(query, "fp"),
            Flow = Get(query, "flow")
        };
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(query))
            return result;

        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0]);
            var value = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty;
            result[key] = value;
        }

        return result;
    }

    private static string Get(IReadOnlyDictionary<string, string> values, string key)
        => values.TryGetValue(key, out var value) ? value : string.Empty;

    private static string First(IReadOnlyDictionary<string, string> values, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
                return value;
        }

        return string.Empty;
    }
}
