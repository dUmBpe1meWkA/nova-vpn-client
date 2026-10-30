using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MyVpn.Transport.Logging;

public static partial class ConfigPreviewRedactor
{
    public static string Redact(string config)
    {
        if (string.IsNullOrWhiteSpace(config))
            return string.Empty;

        var trimmed = config.TrimStart();
        var redacted = trimmed.StartsWith('{') || trimmed.StartsWith('[')
            ? RedactJson(config)
            : config;

        redacted = SensitiveLogRedactor.Redact(redacted);
        redacted = PemBlockRegex().Replace(redacted, match => RedactedBlock(match.Groups[1].Value));
        redacted = InlineTagBlockRegex().Replace(redacted, match => RedactedTagBlock(match.Groups[1].Value));
        redacted = ConfigLineRegex().Replace(redacted, "$1 [redacted]");
        return redacted;
    }

    private static string RedactJson(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            RedactNode(node);
            return node?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "<invalid config>";
        }
        catch
        {
            return SensitiveLogRedactor.Redact(json);
        }
    }

    private static void RedactNode(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            foreach (var key in obj.Select(x => x.Key).ToList())
            {
                if (IsSensitiveKey(key))
                {
                    obj[key] = "[redacted]";
                    continue;
                }

                RedactNode(obj[key]);
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
                RedactNode(item);
        }
    }

    private static bool IsSensitiveKey(string key) =>
        key.Equals("id", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("uuid", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("private", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("pre_shared", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("preshared", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("password", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("token", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("secret", StringComparison.OrdinalIgnoreCase);

    private static string RedactedBlock(string label) =>
        $"-----BEGIN {label}-----\n[redacted]\n-----END {label}-----";

    private static string RedactedTagBlock(string tag) =>
        $"<{tag}>\n[redacted]\n</{tag}>";

    [GeneratedRegex(@"-----BEGIN ([A-Z0-9 ]+?)-----[\s\S]*?-----END \1-----", RegexOptions.CultureInvariant)]
    private static partial Regex PemBlockRegex();

    [GeneratedRegex(@"<(?i:(key|tls-auth|tls-crypt|secret|ca|cert))>[\s\S]*?</(?i:\1)>", RegexOptions.CultureInvariant)]
    private static partial Regex InlineTagBlockRegex();

    [GeneratedRegex(@"(?im)^(\s*(?:auth-user-pass|askpass|secret|pkcs12|cryptoapicert|tls-auth|tls-crypt|key|cert)\b)\s+.+$")]
    private static partial Regex ConfigLineRegex();
}
