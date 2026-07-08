using MyVpn.Core.Abstractions;
using MyVpn.Core.Models;
using MyVpn.Transport.Parsers;

namespace MyVpn.Transport.Services;

public sealed class ConnectionImportService : IConnectionImportService
{
    private readonly IReadOnlyList<IConnectionProfileParser> _parsers;

    public ConnectionImportService(IEnumerable<IConnectionProfileParser> parsers)
    {
        _parsers = parsers.ToList();
    }

    public async Task<ConnectionProfileImportResult> ImportFromTextAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return ConnectionProfileImportResult.FromError("Paste a connection link, key, or config first.");

        var result = new ConnectionProfileImportResult
        {
            Source = "pasted text",
            DetectedFormat = DetectFormat(text, fileName: null)
        };

        result.Diagnostics.Add($"import source=pasted text format={result.DetectedFormat} summary={SanitizeInputSummary(text, null)}");
        foreach (var chunk in SplitInput(text))
        {
            var parsed = await ParseOneAsync(chunk, fileName: null, cancellationToken);
            result.Merge(parsed);
        }

        if (result.Profiles.Count == 0 && result.Errors.Count == 0)
            result.Errors.Add("Unsupported or invalid connection format.");

        return result;
    }

    public async Task<ConnectionProfileImportResult> ImportFromFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return ConnectionProfileImportResult.FromError("Config file was not found.");

        var text = await File.ReadAllTextAsync(filePath, cancellationToken);
        if (string.IsNullOrWhiteSpace(text))
            return ConnectionProfileImportResult.FromError($"Config file is empty: {Path.GetFileName(filePath)}.");

        var result = await ParseOneAsync(text, Path.GetFileName(filePath), cancellationToken);
        result.Source = $"file {Path.GetFileName(filePath)}";
        result.DetectedFormat = string.IsNullOrWhiteSpace(result.DetectedFormat)
            ? DetectFormat(text, Path.GetFileName(filePath))
            : result.DetectedFormat;
        result.Diagnostics.Insert(0, $"import source=file path={filePath} format={result.DetectedFormat} summary={SanitizeInputSummary(text, filePath)}");
        return result;
    }

    public Task<ConnectionProfileImportResult> ImportFromManualInputAsync(ManualConnectionInput input, CancellationToken cancellationToken = default)
    {
        try
        {
            ProfileValidator.ValidateManual(input);
            var now = DateTimeOffset.Now;
            var profile = new ProxyProfile
            {
                Name = string.IsNullOrWhiteSpace(input.DisplayName) ? input.Host : input.DisplayName.Trim(),
                DisplayLabel = string.IsNullOrWhiteSpace(input.DisplayName) ? input.Host : input.DisplayName.Trim(),
                ProtocolType = input.ProtocolType,
                SourceType = ConnectionProfileSourceType.ManualIpPassword,
                CreatedAt = now,
                UpdatedAt = now,
                Address = input.Host.Trim(),
                Port = input.Port,
                Username = input.Username.Trim(),
                Password = input.Password,
                UserId = input.Uuid.Trim(),
                Sni = input.Sni.Trim(),
                Security = input.Security.Trim(),
                Cipher = input.ProtocolType == ProtocolType.Shadowsocks ? input.Security.Trim() : string.Empty,
                Network = input.Transport.Trim(),
                CountryCode = input.CountryCode.Trim().ToUpperInvariant(),
                City = input.City.Trim()
            };

            var result = ConnectionProfileImportResult.FromProfile(profile);
            result.Source = "manual form";
            result.DetectedFormat = input.ProtocolType.ToString();
            result.ParserName = "Manual input";
            result.Diagnostics.Add($"import source=manual protocol={input.ProtocolType} hostPresent={!string.IsNullOrWhiteSpace(input.Host)} port={input.Port}");
            return Task.FromResult(result);
        }
        catch (Exception ex)
        {
            var result = ConnectionProfileImportResult.FromError(ex.Message);
            result.Source = "manual form";
            result.DetectedFormat = input.ProtocolType.ToString();
            result.ParserName = "Manual input";
            result.ExceptionTrace = ex.ToString();
            result.Diagnostics.Add($"import source=manual protocol={input.ProtocolType} validation=failed");
            return Task.FromResult(result);
        }
    }

    private async Task<ConnectionProfileImportResult> ParseOneAsync(string input, string? fileName, CancellationToken cancellationToken)
    {
        var result = new ConnectionProfileImportResult
        {
            Source = fileName is null ? "pasted text" : $"file {fileName}",
            DetectedFormat = DetectFormat(input, fileName)
        };

        result.Diagnostics.Add($"parser selection format={result.DetectedFormat} source={result.Source}");

        var candidates = new List<IConnectionProfileParser>();
        foreach (var parser in _parsers)
        {
            try
            {
                if (parser.CanParse(input, fileName))
                    candidates.Add(parser);
            }
            catch (Exception ex)
            {
                result.Diagnostics.Add($"{parser.Name}.CanParse failed: {ex.Message}");
            }
        }

        if (candidates.Count == 0)
        {
            result.Errors.Add($"Unsupported connection format{(fileName is null ? string.Empty : $" in {fileName}")}. Detected: {result.DetectedFormat}.");
            return result;
        }

        foreach (var parser in candidates)
        {
            try
            {
                result.ParserName = parser.Name;
                result.Diagnostics.Add($"parser selected={parser.Name}");
                var profiles = await parser.ParseAsync(input, fileName, cancellationToken);
                foreach (var profile in profiles)
                {
                    NormalizeProfile(profile);
                    result.Profiles.Add(profile);
                    result.Diagnostics.Add($"parsed profile protocol={profile.ProtocolType} hostPresent={!string.IsNullOrWhiteSpace(profile.Address)} port={profile.Port} rawConfigPresent={!string.IsNullOrWhiteSpace(profile.RawConfig)}");
                }

                if (result.Profiles.Count == 0)
                    result.Errors.Add($"{parser.Name}: no profiles found.");

                return result;
            }
            catch (Exception ex)
            {
                result.Errors.Add($"{parser.Name}: {ex.Message}");
                result.ExceptionTrace = ex.ToString();
                result.Diagnostics.Add($"{parser.Name}.ParseAsync failed: {ex.Message}");
            }
        }

        return result;
    }

    private static IEnumerable<string> SplitInput(string text)
    {
        var trimmed = text.Trim();
        if (LooksLikeWireGuard(trimmed) ||
            LooksLikeOpenVpn(trimmed) ||
            trimmed.StartsWith('{') ||
            trimmed.StartsWith('['))
        {
            yield return trimmed;
            yield break;
        }

        foreach (var line in trimmed.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            yield return line;
    }

    private static string DetectFormat(string input, string? fileName)
    {
        var trimmed = input.TrimStart();
        var extension = string.IsNullOrWhiteSpace(fileName) ? string.Empty : Path.GetExtension(fileName).ToLowerInvariant();
        if (trimmed.StartsWith("vless://", StringComparison.OrdinalIgnoreCase))
            return "VLESS URI";
        if (trimmed.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase))
            return "VMess URI";
        if (trimmed.StartsWith("trojan://", StringComparison.OrdinalIgnoreCase))
            return "Trojan URI";
        if (trimmed.StartsWith("ss://", StringComparison.OrdinalIgnoreCase))
            return "Shadowsocks URI";
        if (LooksLikeWireGuard(input))
            return "WireGuard config";
        if (extension == ".conf")
            return "Config file";
        if (LooksLikeOpenVpn(input) || extension == ".ovpn")
            return "OpenVPN config";
        if (trimmed.StartsWith('{') || trimmed.StartsWith('[') || extension == ".json")
            return "JSON";
        return string.IsNullOrWhiteSpace(extension) ? "unknown text" : $"{extension.TrimStart('.')} file";
    }

    private static string SanitizeInputSummary(string input, string? fileName)
    {
        if (!string.IsNullOrWhiteSpace(fileName))
            return Path.GetFileName(fileName);

        var firstLine = input.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? string.Empty;
        if (firstLine.Contains("://", StringComparison.Ordinal))
            return firstLine.Split("://", 2)[0] + "://...";
        if (firstLine.StartsWith('['))
            return firstLine;
        if (firstLine.StartsWith('{'))
            return "{...}";
        return firstLine.Length <= 48 ? firstLine : firstLine[..48] + "...";
    }

    private static bool LooksLikeWireGuard(string input) =>
        input.Contains("[Interface]", StringComparison.OrdinalIgnoreCase) &&
        input.Contains("[Peer]", StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikeOpenVpn(string input)
    {
        var hasRemote = input.Contains("remote ", StringComparison.OrdinalIgnoreCase);
        var hasClient = input.Contains("client", StringComparison.OrdinalIgnoreCase);
        var hasTun = input.Contains("dev tun", StringComparison.OrdinalIgnoreCase) ||
                     input.Contains("dev-type tun", StringComparison.OrdinalIgnoreCase);
        var hasProto = input.Contains("proto ", StringComparison.OrdinalIgnoreCase);
        return hasRemote || (hasClient && (hasTun || hasProto));
    }

    private static void NormalizeProfile(ProxyProfile profile)
    {
        var now = DateTimeOffset.Now;
        if (profile.CreatedAt == default)
            profile.CreatedAt = now;

        profile.UpdatedAt = now;
        if (string.IsNullOrWhiteSpace(profile.DisplayLabel))
            profile.DisplayLabel = !string.IsNullOrWhiteSpace(profile.Name) ? profile.Name : profile.Address;
        if (string.IsNullOrWhiteSpace(profile.Name))
            profile.Name = profile.DisplayLabel;
    }
}
