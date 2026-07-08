using MyVpn.Core.Abstractions;
using MyVpn.Core.Models;
using MyVpn.Transport.Environment;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyVpn.Transport.Services;

public sealed class LocalServerGeoLocationService : IServerGeoLocationService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<ServerGeoLocationRule>? _rules;

    public async Task<ServerGeoLocation?> ResolveAsync(ProxyProfile profile, CancellationToken cancellationToken = default)
    {
        var hasExplicitCountryCode = HasExplicitCountryCode(profile);
        var explicitCode = hasExplicitCountryCode ? NormalizeCountryCode(profile.CountryCode) : null;
        if (explicitCode is not null)
        {
            return new ServerGeoLocation
            {
                CountryCode = explicitCode,
                Country = string.IsNullOrWhiteSpace(profile.Country) ? CountryName(explicitCode) : profile.Country,
                City = profile.City,
                Source = "profile"
            };
        }

        var rules = await LoadRulesAsync(cancellationToken);
        var host = NormalizeHost(profile.Address);
        var mapped = MatchRules(host, rules);
        if (mapped is not null)
            return mapped;

        foreach (var address in await ResolveHostAddressesAsync(host, cancellationToken))
        {
            mapped = MatchRules(address.ToString(), rules);
            if (mapped is not null)
                return mapped;
        }

        var metadataCode = HasExplicitLocationMetadata(profile) || string.IsNullOrWhiteSpace(profile.RawLink)
            ? CountryCodeFromMetadata(profile.Country, profile.City, profile.Name)
            : CountryCodeFromMetadata(profile.Name);
        if (metadataCode is not null)
        {
            return new ServerGeoLocation
            {
                CountryCode = metadataCode,
                Country = string.IsNullOrWhiteSpace(profile.Country) ? CountryName(metadataCode) : profile.Country,
                City = profile.City,
                Source = "profile-metadata"
            };
        }

        var tldCode = CountryCodeFromHostTld(host);
        if (tldCode is not null)
        {
            return new ServerGeoLocation
            {
                CountryCode = tldCode,
                Country = CountryName(tldCode),
                Source = "host-tld"
            };
        }

        return null;
    }

    private async Task<IReadOnlyList<ServerGeoLocationRule>> LoadRulesAsync(CancellationToken cancellationToken)
    {
        if (_rules is not null)
            return _rules;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_rules is not null)
                return _rules;

            AppPaths.EnsureCreated();
            if (!File.Exists(AppPaths.ServerGeoLocationsPath))
            {
                var defaultRules = new List<ServerGeoLocationRule>();
                await File.WriteAllTextAsync(AppPaths.ServerGeoLocationsPath, JsonSerializer.Serialize(defaultRules, JsonOptions), cancellationToken);
                _rules = defaultRules;
                return _rules;
            }

            await using var stream = File.OpenRead(AppPaths.ServerGeoLocationsPath);
            _rules = await JsonSerializer.DeserializeAsync<List<ServerGeoLocationRule>>(stream, JsonOptions, cancellationToken)
                ?? [];

            return _rules;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static ServerGeoLocation? MatchRules(string hostOrIp, IReadOnlyList<ServerGeoLocationRule> rules)
    {
        if (string.IsNullOrWhiteSpace(hostOrIp))
            return null;

        foreach (var rule in rules)
        {
            if (!rule.IsMatch(hostOrIp))
                continue;

            var code = NormalizeCountryCode(rule.CountryCode);
            if (code is null)
                continue;

            return new ServerGeoLocation
            {
                CountryCode = code,
                Country = string.IsNullOrWhiteSpace(rule.Country) ? CountryName(code) : rule.Country,
                City = rule.City,
                Source = $"local-rule:{rule.Match}"
            };
        }

        return null;
    }

    private static async Task<IReadOnlyList<IPAddress>> ResolveHostAddressesAsync(string host, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(host) || IPAddress.TryParse(host, out _))
            return [];

        try
        {
            return await Dns.GetHostAddressesAsync(host, cancellationToken);
        }
        catch
        {
            return [];
        }
    }

    private static string NormalizeHost(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var host = value.Trim().ToLowerInvariant();
        if (Uri.TryCreate(host, UriKind.Absolute, out var uri))
            host = uri.Host;

        var portIndex = host.LastIndexOf(':');
        if (portIndex > -1 && host.Count(c => c == ':') == 1)
            host = host[..portIndex];

        return host.Trim('.');
    }

    private static string? CountryCodeFromHostTld(string host)
    {
        if (string.IsNullOrWhiteSpace(host) || IPAddress.TryParse(host, out _))
            return null;

        var labels = host.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (labels.Length == 0)
            return null;

        var tld = labels[^1].ToUpperInvariant();
        if (tld == "UK")
            tld = "GB";

        if (NonCountryTlds.Contains(tld))
            return null;

        return NormalizeCountryCode(tld);
    }

    private static bool HasExplicitCountryCode(ProxyProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.CountryCode))
            return false;

        if (string.IsNullOrWhiteSpace(profile.RawLink))
            return true;

        return QueryContainsAny(profile.RawLink, "countryCode", "country_code", "cc");
    }

    private static bool HasExplicitLocationMetadata(ProxyProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.RawLink))
            return !string.IsNullOrWhiteSpace(profile.Country) || !string.IsNullOrWhiteSpace(profile.City);

        return QueryContainsAny(profile.RawLink, "country", "countryName", "location", "city");
    }

    private static bool QueryContainsAny(string rawLink, params string[] keys)
    {
        if (!Uri.TryCreate(rawLink, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Query))
            return false;

        var names = uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(pair => Uri.UnescapeDataString(pair.Split('=', 2)[0]));

        return names.Any(name => keys.Contains(name, StringComparer.OrdinalIgnoreCase));
    }

    private static string? CountryCodeFromMetadata(params string?[] values)
    {
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
                continue;

            var normalized = NormalizeCountryCode(value);
            if (normalized is not null)
                return normalized;

            var text = value.ToLowerInvariant();
            foreach (var (code, _, tokens) in CountryTokens)
            {
                if (tokens.Any(token => Regex.IsMatch(text, $"(^|[^a-z0-9]){Regex.Escape(token)}([^a-z0-9]|$)", RegexOptions.IgnoreCase)))
                    return code;
            }
        }

        return null;
    }

    private static string? NormalizeCountryCode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var normalized = value.Trim().ToUpperInvariant();
        if (normalized == "UK")
            normalized = "GB";

        return Regex.IsMatch(normalized, "^[A-Z]{2}$") ? normalized : null;
    }

    private static string CountryName(string code)
        => CountryTokens.FirstOrDefault(x => x.Code == code).Name ?? code;

    private static readonly HashSet<string> NonCountryTlds = new(StringComparer.OrdinalIgnoreCase)
    {
        "COM", "NET", "ORG", "INFO", "BIZ", "IO", "CC", "TV", "APP", "DEV", "ME", "XYZ", "TOP", "ONLINE", "SITE", "CLOUD"
    };

    private static readonly (string Code, string Name, string[] Tokens)[] CountryTokens =
    [
        ("DE", "Germany", ["germany", "deutschland", "frankfurt", "berlin"]),
        ("NL", "Netherlands", ["netherlands", "holland", "amsterdam"]),
        ("US", "United States", ["usa", "united states", "new york", "los angeles", "miami", "dallas", "ashburn", "chicago", "seattle"]),
        ("GB", "United Kingdom", ["uk", "united kingdom", "britain", "england", "london", "manchester"]),
        ("SG", "Singapore", ["singapore"]),
        ("JP", "Japan", ["japan", "tokyo", "osaka"]),
        ("FR", "France", ["france", "paris"]),
        ("CA", "Canada", ["canada", "toronto", "montreal"]),
        ("RU", "Russia", ["russia", "moscow", "saint petersburg", "st petersburg", "spb"]),
        ("FI", "Finland", ["finland", "helsinki"]),
        ("PL", "Poland", ["poland", "warsaw"]),
        ("SE", "Sweden", ["sweden", "stockholm"]),
        ("TR", "Turkey", ["turkey", "istanbul"]),
        ("ES", "Spain", ["spain", "madrid", "barcelona"]),
        ("IT", "Italy", ["italy", "milan", "rome"]),
        ("IE", "Ireland", ["ireland", "dublin"])
    ];

    private sealed class ServerGeoLocationRule
    {
        public string Match { get; set; } = string.Empty;
        public string CountryCode { get; set; } = string.Empty;
        public string Country { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;

        public bool IsMatch(string hostOrIp)
        {
            if (string.IsNullOrWhiteSpace(Match))
                return false;

            var match = Match.Trim().ToLowerInvariant();
            var target = hostOrIp.Trim().ToLowerInvariant();

            if (match.StartsWith("*."))
                return target.EndsWith(match[1..], StringComparison.OrdinalIgnoreCase);

            if (match.Contains('/'))
                return IsCidrMatch(target, match);

            return string.Equals(target, match, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsCidrMatch(string target, string cidr)
        {
            var parts = cidr.Split('/', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2 ||
                !IPAddress.TryParse(target, out var targetIp) ||
                !IPAddress.TryParse(parts[0], out var networkIp) ||
                !int.TryParse(parts[1], out var prefixLength))
            {
                return false;
            }

            var targetBytes = targetIp.GetAddressBytes();
            var networkBytes = networkIp.GetAddressBytes();
            if (targetBytes.Length != 4 || networkBytes.Length != 4 || prefixLength is < 0 or > 32)
                return false;

            var targetValue = BitConverter.ToUInt32(targetBytes.Reverse().ToArray());
            var networkValue = BitConverter.ToUInt32(networkBytes.Reverse().ToArray());
            var mask = prefixLength == 0 ? 0U : uint.MaxValue << (32 - prefixLength);

            return (targetValue & mask) == (networkValue & mask);
        }
    }
}
