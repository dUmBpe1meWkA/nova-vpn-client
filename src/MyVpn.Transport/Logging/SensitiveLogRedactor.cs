using System.Text.RegularExpressions;

namespace MyVpn.Transport.Logging;

public static partial class SensitiveLogRedactor
{
    public static string Redact(string message)
    {
        if (string.IsNullOrEmpty(message))
            return message;

        var redacted = DpapiValueRegex().Replace(message, "dpapi:[redacted]");
        redacted = ProxyUriRegex().Replace(redacted, match => $"{match.Groups[1].Value}://[redacted]");
        redacted = UrlUserInfoRegex().Replace(redacted, "$1://[redacted]@");
        redacted = SensitiveJsonValueRegex().Replace(redacted, "$1\"[redacted]\"");
        redacted = SensitiveKeyValueRegex().Replace(redacted, "$1[redacted]");
        redacted = SensitiveQueryValueRegex().Replace(redacted, "$1[redacted]");
        redacted = UuidRegex().Replace(redacted, "[uuid-redacted]");
        return redacted;
    }

    [GeneratedRegex(@"\bdpapi:[A-Za-z0-9+/=]+", RegexOptions.CultureInvariant)]
    private static partial Regex DpapiValueRegex();

    [GeneratedRegex(@"\b(vless|vmess|trojan|ss)://[^\s\""'<>]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProxyUriRegex();

    [GeneratedRegex(@"\b([a-z][a-z0-9+.-]*)://[^\s:/@]+:[^\s@]+@", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlUserInfoRegex();

    [GeneratedRegex(@"((?i:\""(?:password|passwd|privateKey|private_key|presharedKey|preshared_key|userId|uuid|token|access_token|refresh_token|apiKey|api_key|secret)\""\s*:\s*))\""(?:\\.|[^\""\\])*\""", RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveJsonValueRegex();

    [GeneratedRegex(@"((?i:\b(?:password|passwd|privateKey|private_key|presharedKey|preshared_key|userId|uuid|token|access_token|refresh_token|apiKey|api_key|secret)\b)\s*[:=]\s*)[^\s,;]+", RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveKeyValueRegex();

    [GeneratedRegex(@"((?i:[?&](?:password|passwd|privateKey|private_key|presharedKey|preshared_key|userId|uuid|token|access_token|refresh_token|apiKey|api_key|secret)=))[^&#\s]+", RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveQueryValueRegex();

    [GeneratedRegex(@"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b", RegexOptions.CultureInvariant)]
    private static partial Regex UuidRegex();
}
