using System.Net;
using System.Text;
using System.Text.Json;
using MyVpn.Core.Abstractions;
using MyVpn.Core.Models;

namespace MyVpn.Transport.Parsers;

public sealed class VlessUriParser : IConnectionProfileParser
{
    public string Name => "VLESS URI";
    public bool CanParse(string input, string? fileName = null) => input.TrimStart().StartsWith("vless://", StringComparison.OrdinalIgnoreCase);

    public Task<IReadOnlyList<ProxyProfile>> ParseAsync(string input, string? fileName = null, CancellationToken cancellationToken = default)
    {
        var uri = new Uri(input.Trim());
        var query = Query.Parse(uri.Query);
        var name = Uri.UnescapeDataString(uri.Fragment.TrimStart('#'));
        var profile = new ProxyProfile
        {
            Name = string.IsNullOrWhiteSpace(name) ? uri.Host : name,
            DisplayLabel = string.IsNullOrWhiteSpace(name) ? uri.Host : name,
            ProtocolType = ProtocolType.Vless,
            SourceType = ConnectionProfileSourceType.PastedLink,
            RawLink = input.Trim(),
            Address = uri.Host,
            Port = uri.Port,
            UserId = uri.UserInfo,
            Security = query.Get("security"),
            Network = query.Get("type"),
            Sni = query.Get("sni"),
            Country = query.First("country", "countryName", "location"),
            CountryCode = query.First("countryCode", "country_code", "cc"),
            City = query.Get("city"),
            PublicKey = query.Get("pbk"),
            ShortId = query.Get("sid"),
            Fingerprint = query.Get("fp"),
            Flow = query.Get("flow"),
            Path = query.Get("path")
        };

        ProfileValidator.RequireHostPort(profile);
        ProfileValidator.Require(profile.UserId, "VLESS UUID is missing.");
        return Task.FromResult<IReadOnlyList<ProxyProfile>>([profile]);
    }
}

public sealed class VmessUriParser : IConnectionProfileParser
{
    public string Name => "VMess URI";
    public bool CanParse(string input, string? fileName = null) => input.TrimStart().StartsWith("vmess://", StringComparison.OrdinalIgnoreCase);

    public Task<IReadOnlyList<ProxyProfile>> ParseAsync(string input, string? fileName = null, CancellationToken cancellationToken = default)
    {
        var payload = input.Trim()["vmess://".Length..].Trim();
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(PadBase64(payload.Replace('-', '+').Replace('_', '/'))));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var profile = new ProxyProfile
        {
            Name = root.String("ps", root.String("add", "VMess")),
            DisplayLabel = root.String("ps", root.String("add", "VMess")),
            ProtocolType = ProtocolType.Vmess,
            SourceType = ConnectionProfileSourceType.PastedLink,
            RawLink = input.Trim(),
            RawConfig = json,
            Address = root.String("add"),
            Port = root.Int("port"),
            UserId = root.String("id"),
            Cipher = root.String("scy", "auto"),
            Security = root.String("tls"),
            Network = root.String("net"),
            Sni = root.String("sni", root.String("host")),
            HostHeader = root.String("host"),
            Path = root.String("path"),
            AlterId = root.Int("aid")
        };

        ProfileValidator.RequireHostPort(profile);
        ProfileValidator.Require(profile.UserId, "VMess UUID is missing.");
        return Task.FromResult<IReadOnlyList<ProxyProfile>>([profile]);
    }

    private static string PadBase64(string value) => value.PadRight(value.Length + ((4 - value.Length % 4) % 4), '=');
}

public sealed class TrojanUriParser : IConnectionProfileParser
{
    public string Name => "Trojan URI";
    public bool CanParse(string input, string? fileName = null) => input.TrimStart().StartsWith("trojan://", StringComparison.OrdinalIgnoreCase);

    public Task<IReadOnlyList<ProxyProfile>> ParseAsync(string input, string? fileName = null, CancellationToken cancellationToken = default)
    {
        var uri = new Uri(input.Trim());
        var query = Query.Parse(uri.Query);
        var name = Uri.UnescapeDataString(uri.Fragment.TrimStart('#'));
        var profile = new ProxyProfile
        {
            Name = string.IsNullOrWhiteSpace(name) ? uri.Host : name,
            DisplayLabel = string.IsNullOrWhiteSpace(name) ? uri.Host : name,
            ProtocolType = ProtocolType.Trojan,
            SourceType = ConnectionProfileSourceType.PastedLink,
            RawLink = input.Trim(),
            Address = uri.Host,
            Port = uri.Port,
            Password = Uri.UnescapeDataString(uri.UserInfo),
            Security = query.Get("security"),
            Network = query.Get("type"),
            Sni = query.Get("sni"),
            HostHeader = query.Get("host"),
            Path = query.Get("path"),
            Country = query.First("country", "countryName", "location"),
            CountryCode = query.First("countryCode", "country_code", "cc"),
            City = query.Get("city")
        };

        ProfileValidator.RequireHostPort(profile);
        ProfileValidator.Require(profile.Password, "Trojan password is missing.");
        return Task.FromResult<IReadOnlyList<ProxyProfile>>([profile]);
    }
}

public sealed class ShadowsocksUriParser : IConnectionProfileParser
{
    public string Name => "Shadowsocks URI";
    public bool CanParse(string input, string? fileName = null) => input.TrimStart().StartsWith("ss://", StringComparison.OrdinalIgnoreCase);

    public Task<IReadOnlyList<ProxyProfile>> ParseAsync(string input, string? fileName = null, CancellationToken cancellationToken = default)
    {
        var raw = input.Trim();
        var body = raw["ss://".Length..];
        var fragmentIndex = body.IndexOf('#');
        var name = fragmentIndex >= 0 ? Uri.UnescapeDataString(body[(fragmentIndex + 1)..]) : "Shadowsocks";
        if (fragmentIndex >= 0)
            body = body[..fragmentIndex];

        var atIndex = body.IndexOf('@');
        string credentials;
        string endpoint;
        if (atIndex >= 0)
        {
            credentials = DecodeMaybeBase64(body[..atIndex]);
            endpoint = body[(atIndex + 1)..];
        }
        else
        {
            var decoded = DecodeMaybeBase64(body);
            atIndex = decoded.IndexOf('@');
            if (atIndex < 0)
                throw new FormatException("Shadowsocks link must contain credentials and endpoint.");
            credentials = decoded[..atIndex];
            endpoint = decoded[(atIndex + 1)..];
        }

        var credentialParts = credentials.Split(':', 2);
        var endpointParts = endpoint.Split(':', 2);
        var profile = new ProxyProfile
        {
            Name = name,
            DisplayLabel = name,
            ProtocolType = ProtocolType.Shadowsocks,
            SourceType = ConnectionProfileSourceType.PastedLink,
            RawLink = raw,
            Cipher = Uri.UnescapeDataString(credentialParts.ElementAtOrDefault(0) ?? string.Empty),
            Password = Uri.UnescapeDataString(credentialParts.ElementAtOrDefault(1) ?? string.Empty),
            Address = endpointParts.ElementAtOrDefault(0) ?? string.Empty,
            Port = int.TryParse((endpointParts.ElementAtOrDefault(1) ?? string.Empty).Split('?', 2)[0], out var port) ? port : 0
        };

        ProfileValidator.RequireHostPort(profile);
        ProfileValidator.Require(profile.Password, "Shadowsocks password is missing.");
        return Task.FromResult<IReadOnlyList<ProxyProfile>>([profile]);
    }

    private static string DecodeMaybeBase64(string value)
    {
        try
        {
            var padded = value.PadRight(value.Length + ((4 - value.Length % 4) % 4), '=');
            return Encoding.UTF8.GetString(Convert.FromBase64String(padded.Replace('-', '+').Replace('_', '/')));
        }
        catch
        {
            return Uri.UnescapeDataString(value);
        }
    }
}

public sealed class WireGuardConfigParser : IConnectionProfileParser
{
    public string Name => "WireGuard config";
    public bool CanParse(string input, string? fileName = null)
        => input.Contains("[Interface]", StringComparison.OrdinalIgnoreCase) && input.Contains("[Peer]", StringComparison.OrdinalIgnoreCase);

    public Task<IReadOnlyList<ProxyProfile>> ParseAsync(string input, string? fileName = null, CancellationToken cancellationToken = default)
    {
        var endpoint = Lines.Value(input, "Endpoint", "Peer");
        var (endpointHost, endpointPort) = ParseEndpoint(endpoint);
        var name = string.IsNullOrWhiteSpace(fileName) ? "WireGuard" : Path.GetFileNameWithoutExtension(fileName);
        var profile = new ProxyProfile
        {
            Name = name,
            DisplayLabel = name,
            ProtocolType = ProtocolType.WireGuard,
            SourceType = ConnectionProfileSourceType.ConfigFile,
            RawConfig = input,
            Address = endpointHost,
            Port = endpointPort,
            PrivateKey = Lines.Value(input, "PrivateKey", "Interface"),
            PublicKey = Lines.Value(input, "PublicKey", "Peer"),
            PresharedKey = Lines.Value(input, "PresharedKey", "Peer"),
            InterfaceAddress = Lines.Value(input, "Address", "Interface"),
            Dns = Lines.Value(input, "DNS", "Interface"),
            AllowedIPs = Lines.Value(input, "AllowedIPs", "Peer"),
            PersistentKeepalive = int.TryParse(Lines.Value(input, "PersistentKeepalive", "Peer"), out var keepAlive) ? keepAlive : 0
        };

        return Task.FromResult<IReadOnlyList<ProxyProfile>>([profile]);
    }

    private static (string Host, int Port) ParseEndpoint(string endpoint)
    {
        endpoint = endpoint.Trim();
        if (string.IsNullOrWhiteSpace(endpoint))
            return (string.Empty, 0);

        if (endpoint.StartsWith('['))
        {
            var endBracket = endpoint.IndexOf(']');
            if (endBracket > 1)
            {
                var host = endpoint[1..endBracket];
                var portText = endpoint[(endBracket + 1)..].TrimStart(':');
                return (host, int.TryParse(portText, out var port) ? port : 0);
            }
        }

        var lastColon = endpoint.LastIndexOf(':');
        if (lastColon <= 0 || lastColon == endpoint.Length - 1)
            return (endpoint, 0);

        return (endpoint[..lastColon], int.TryParse(endpoint[(lastColon + 1)..], out var parsedPort) ? parsedPort : 0);
    }
}

public sealed class OpenVpnConfigParser : IConnectionProfileParser
{
    public string Name => "OpenVPN config";
    public bool CanParse(string input, string? fileName = null)
        => (fileName?.EndsWith(".ovpn", StringComparison.OrdinalIgnoreCase) ?? false) ||
           input.Contains("remote ", StringComparison.OrdinalIgnoreCase) ||
           input.Contains("dev tun", StringComparison.OrdinalIgnoreCase) && input.Contains("proto ", StringComparison.OrdinalIgnoreCase);

    public Task<IReadOnlyList<ProxyProfile>> ParseAsync(string input, string? fileName = null, CancellationToken cancellationToken = default)
    {
        var remote = input.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .FirstOrDefault(x => x.StartsWith("remote ", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
        var parts = remote.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var name = string.IsNullOrWhiteSpace(fileName) ? "OpenVPN" : Path.GetFileNameWithoutExtension(fileName);
        var profile = new ProxyProfile
        {
            Name = name,
            DisplayLabel = name,
            ProtocolType = ProtocolType.OpenVpn,
            SourceType = ConnectionProfileSourceType.ConfigFile,
            RawConfig = input,
            Address = parts.ElementAtOrDefault(1) ?? string.Empty,
            Port = int.TryParse(parts.ElementAtOrDefault(2), out var port) ? port : 1194
        };

        ProfileValidator.RequireHostPort(profile);
        return Task.FromResult<IReadOnlyList<ProxyProfile>>([profile]);
    }
}

public sealed class JsonConnectionProfileParser : IConnectionProfileParser
{
    public string Name => "JSON profile";
    public bool CanParse(string input, string? fileName = null)
        => (fileName?.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ?? false) || input.TrimStart().StartsWith('{') || input.TrimStart().StartsWith('[');

    public Task<IReadOnlyList<ProxyProfile>> ParseAsync(string input, string? fileName = null, CancellationToken cancellationToken = default)
    {
        List<ProxyProfile>? profiles = null;
        try
        {
            profiles = JsonSerializer.Deserialize<List<ProxyProfile>>(input, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException)
        {
            // The JSON may be a single profile object; fall through to that parser.
        }

        if (profiles is { Count: > 0 })
        {
            foreach (var profile in profiles)
            {
                profile.SourceType = ConnectionProfileSourceType.ImportedJson;
                profile.RawConfig = input;
                ProfileValidator.RequireHostPort(profile);
            }

            return Task.FromResult<IReadOnlyList<ProxyProfile>>(profiles);
        }

        var single = JsonSerializer.Deserialize<ProxyProfile>(input, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new FormatException("JSON does not contain a connection profile.");
        single.SourceType = ConnectionProfileSourceType.ImportedJson;
        single.RawConfig = input;
        ProfileValidator.RequireHostPort(single);
        return Task.FromResult<IReadOnlyList<ProxyProfile>>([single]);
    }
}

internal static class ProfileValidator
{
    public static void RequireHostPort(ProxyProfile profile)
    {
        Require(profile.Address, "Server host/IP is missing.");
        if (profile.Port is <= 0 or > 65535)
            throw new FormatException("Server port must be between 1 and 65535.");
    }

    public static void Require(string value, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new FormatException(message);
    }

    public static void ValidateManual(ManualConnectionInput input)
    {
        Require(input.Host, "Server host/IP is required.");
        if (input.Port is <= 0 or > 65535)
            throw new FormatException("Port must be between 1 and 65535.");

        switch (input.ProtocolType)
        {
            case ProtocolType.Vless:
            case ProtocolType.Vmess:
                Require(input.Uuid, $"{input.ProtocolType} UUID is required.");
                break;
            case ProtocolType.Trojan:
            case ProtocolType.Shadowsocks:
            case ProtocolType.Custom:
                Require(input.Password, $"{input.ProtocolType} password/key is required.");
                break;
        }

        if (IPAddress.TryParse(input.Host, out _) || input.Host.Contains('.'))
            return;

        throw new FormatException("Host must be an IP address or DNS name.");
    }
}

internal static class JsonElementExtensions
{
    public static string String(this JsonElement element, string propertyName, string fallback = "")
    {
        if (!element.TryGetProperty(propertyName, out var value))
            return fallback;

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? fallback,
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => fallback
        };
    }

    public static int Int(this JsonElement element, string propertyName, int fallback = 0)
    {
        if (!element.TryGetProperty(propertyName, out var value))
            return fallback;

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return number;

        return int.TryParse(value.GetString(), out var parsed) ? parsed : fallback;
    }
}

internal sealed class Query
{
    private readonly Dictionary<string, string> _values;
    private Query(Dictionary<string, string> values) => _values = values;

    public static Query Parse(string query)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            values[Uri.UnescapeDataString(parts[0])] = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty;
        }

        return new Query(values);
    }

    public string Get(string key) => _values.TryGetValue(key, out var value) ? value : string.Empty;
    public string First(params string[] keys) => keys.Select(Get).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? string.Empty;
}

internal static class Lines
{
    public static string Value(string input, string key, string? section = null)
    {
        var currentSection = string.Empty;
        foreach (var rawLine in input.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = StripComment(rawLine).Trim();
            if (string.IsNullOrWhiteSpace(line))
                continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                currentSection = line.Trim('[', ']').Trim();
                continue;
            }

            if (!string.IsNullOrWhiteSpace(section) &&
                !currentSection.Equals(section, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = line.Split('=', 2);
            if (parts.Length != 2)
                continue;

            if (parts[0].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return parts[1].Trim();
        }

        return string.Empty;
    }

    private static string StripComment(string line)
    {
        var hash = line.IndexOf('#');
        var semicolon = line.IndexOf(';');
        var cut = new[] { hash, semicolon }.Where(x => x >= 0).DefaultIfEmpty(-1).Min();
        return cut >= 0 ? line[..cut] : line;
    }
}
