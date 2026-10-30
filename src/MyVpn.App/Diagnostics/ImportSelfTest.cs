using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using MyVpn.Core.Abstractions;
using MyVpn.Core.Models;
using MyVpn.Transport.Parsers;
using MyVpn.Transport.Security;
using MyVpn.Transport.Services;

namespace MyVpn.App.Diagnostics;

internal static class ImportSelfTest
{
    public static async Task<bool> RunAsync()
    {
        var service = new ConnectionImportService(new IConnectionProfileParser[]
        {
            new VlessUriParser(),
            new VmessUriParser(),
            new TrojanUriParser(),
            new ShadowsocksUriParser(),
            new WireGuardConfigParser(),
            new OpenVpnConfigParser(),
            new JsonConnectionProfileParser()
        });

        var cases = BuildCases();
        var passed = 0;
        foreach (var testCase in cases)
        {
            var result = testCase.FileName is null
                ? await service.ImportFromTextAsync(testCase.Input)
                : await InvokeFileParserEquivalentAsync(service, testCase.Input, testCase.FileName);

            var ok = testCase.ExpectError
                ? result.Profiles.Count == 0 && result.Errors.Count > 0
                : result.Profiles.Count == testCase.ExpectedProfiles &&
                  result.Profiles.TrueForAll(x => x.ProtocolType == testCase.ExpectedProtocol);

            Console.WriteLine(ok
                ? $"PASS {testCase.Name}"
                : $"FAIL {testCase.Name}: profiles={result.Profiles.Count}, errors={string.Join(" | ", result.Errors)}");

            if (ok)
                passed++;
        }

        var securityPassed = RunSecurityChecks();

        Console.WriteLine($"Import self-test: {passed}/{cases.Count} passed");
        return passed == cases.Count && securityPassed;
    }

    private static async Task<ConnectionProfileImportResult> InvokeFileParserEquivalentAsync(
        IConnectionImportService service,
        string input,
        string fileName)
    {
        var tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"novavpn-import-{Guid.NewGuid():N}-{fileName}");
        try
        {
            await System.IO.File.WriteAllTextAsync(tempPath, input);
            return await service.ImportFromFileAsync(tempPath);
        }
        finally
        {
            try
            {
                if (System.IO.File.Exists(tempPath))
                    System.IO.File.Delete(tempPath);
            }
            catch
            {
                // Test cleanup failure should not mask parser diagnostics.
            }
        }
    }

    private static List<ImportCase> BuildCases()
    {
        var vmessJson = """
        {"v":"2","ps":"vmess-demo","add":"vmess.example.com","port":"443","id":"00000000-0000-0000-0000-000000000001","aid":"0","net":"ws","type":"none","host":"vmess.example.com","path":"/ws","tls":"tls","sni":"vmess.example.com","scy":"auto"}
        """;
        var vmess = "vmess://" + Convert.ToBase64String(Encoding.UTF8.GetBytes(vmessJson));
        var ssPayload = Convert.ToBase64String(Encoding.UTF8.GetBytes("aes-128-gcm:demo-password@ss.example.com:8388"));

        return
        [
            new("VLESS", "vless://00000000-0000-0000-0000-000000000000@vless.example.com:443?security=tls&type=tcp&sni=vless.example.com#vless-demo", ProtocolType.Vless),
            new("VMess", vmess, ProtocolType.Vmess),
            new("Trojan", "trojan://demo-password@trojan.example.com:443?security=tls&sni=trojan.example.com#trojan-demo", ProtocolType.Trojan),
            new("Shadowsocks", $"ss://{ssPayload}#ss-demo", ProtocolType.Shadowsocks),
            new("WireGuard", """
                [Interface]
                PrivateKey = fake-private-key
                Address = 10.0.0.2/32
                DNS = 1.1.1.1

                [Peer]
                PublicKey = fake-public-key
                Endpoint = wg.example.com:51820
                AllowedIPs = 0.0.0.0/0, ::/0
                PersistentKeepalive = 25
                """, ProtocolType.WireGuard, FileName: "demo.conf"),
            new("OpenVPN", """
                client
                dev tun
                proto udp
                remote ovpn.example.com 1194
                auth-user-pass
                """, ProtocolType.OpenVpn, FileName: "demo.ovpn"),
            new("Empty input", "", ProtocolType.Custom, ExpectError: true)
        ];
    }

    private static bool RunSecurityChecks()
    {
        var dpapi = TransportSecuritySelfTest.Run();
        Console.WriteLine(dpapi.Passed
            ? $"PASS {dpapi.Name}: protectionAvailable={dpapi.ProtectionAvailable}"
            : $"FAIL {dpapi.Name}: protectionAvailable={dpapi.ProtectionAvailable}");

        var stored = ProfileSecretProtector.ProtectForStorage(new ProxyProfile
        {
            Name = "security-demo",
            ProtocolType = ProtocolType.Vless,
            RawLink = "vless://secret-link",
            RawConfig = "private config body",
            Username = "demo-user",
            Password = "demo-password",
            UserId = "00000000-0000-0000-0000-000000000010",
            PrivateKey = "private-key",
            PresharedKey = "preshared-key"
        });

        var storageProtected = !OperatingSystem.IsWindows() ||
            (IsProtectedAndDifferent(stored.RawLink, "vless://secret-link") &&
             IsProtectedAndDifferent(stored.RawConfig, "private config body") &&
             IsProtectedAndDifferent(stored.Username, "demo-user") &&
             IsProtectedAndDifferent(stored.Password, "demo-password") &&
             IsProtectedAndDifferent(stored.UserId, "00000000-0000-0000-0000-000000000010") &&
             IsProtectedAndDifferent(stored.PrivateKey, "private-key") &&
             IsProtectedAndDifferent(stored.PresharedKey, "preshared-key"));

        Console.WriteLine(storageProtected
            ? "PASS profile secret storage"
            : "FAIL profile secret storage: sensitive fields are not protected");

        return dpapi.Passed && storageProtected;
    }

    private static bool IsProtectedAndDifferent(string value, string plainText) =>
        value.StartsWith("dpapi:", StringComparison.Ordinal) &&
        !string.Equals(value, plainText, StringComparison.Ordinal);

    private sealed record ImportCase(
        string Name,
        string Input,
        ProtocolType ExpectedProtocol,
        int ExpectedProfiles = 1,
        string? FileName = null,
        bool ExpectError = false);
}

