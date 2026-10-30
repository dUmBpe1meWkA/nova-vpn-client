using System.Text;
using MyVpn.Core.Abstractions;
using MyVpn.Core.Models;
using MyVpn.Transport.Environment;
using MyVpn.Transport.Logging;
using MyVpn.Transport.Parsers;
using MyVpn.Transport.Repositories;
using MyVpn.Transport.Security;
using MyVpn.Transport.Services;

using MyVpn.Transport.Platform;

namespace MyVpn.Tests;

public sealed class ConnectionImportTests
{
    [Theory]
    [MemberData(nameof(ImportCases))]
    public async Task ImportFromText_ParsesSupportedFormats(string name, string input, ProtocolType expectedProtocol)
    {
        var result = await CreateService().ImportFromTextAsync(input);

        Assert.Empty(result.Errors);
        var profile = Assert.Single(result.Profiles);
        Assert.Equal(expectedProtocol, profile.ProtocolType);
        Assert.False(string.IsNullOrWhiteSpace(profile.Address), $"{name} should produce an endpoint address.");
    }

    [Fact]
    public async Task ImportFromText_ReportsEmptyInput()
    {
        var result = await CreateService().ImportFromTextAsync(string.Empty);

        Assert.Empty(result.Profiles);
        Assert.NotEmpty(result.Errors);
    }

    [Theory]
    [MemberData(nameof(FileImportCases))]
    public async Task ImportFromFile_ParsesConfigFiles(string fileName, string input, ProtocolType expectedProtocol)
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"novavpn-test-{Guid.NewGuid():N}-{fileName}");
        try
        {
            await File.WriteAllTextAsync(tempPath, input);

            var result = await CreateService().ImportFromFileAsync(tempPath);

            Assert.Empty(result.Errors);
            var profile = Assert.Single(result.Profiles);
            Assert.Equal(expectedProtocol, profile.ProtocolType);
            Assert.False(string.IsNullOrWhiteSpace(profile.Address));
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    public static IEnumerable<object[]> ImportCases()
    {
        var vmessJson = """
        {"v":"2","ps":"vmess-demo","add":"vmess.example.com","port":"443","id":"00000000-0000-0000-0000-000000000001","aid":"0","net":"ws","type":"none","host":"vmess.example.com","path":"/ws","tls":"tls","sni":"vmess.example.com","scy":"auto"}
        """;
        var vmess = "vmess://" + Convert.ToBase64String(Encoding.UTF8.GetBytes(vmessJson));
        var ssPayload = Convert.ToBase64String(Encoding.UTF8.GetBytes("aes-128-gcm:demo-password@ss.example.com:8388"));

        yield return ["VLESS", "vless://00000000-0000-0000-0000-000000000000@vless.example.com:443?security=tls&type=tcp&sni=vless.example.com#vless-demo", ProtocolType.Vless];
        yield return ["VMess", vmess, ProtocolType.Vmess];
        yield return ["Trojan", "trojan://demo-password@trojan.example.com:443?security=tls&sni=trojan.example.com#trojan-demo", ProtocolType.Trojan];
        yield return ["Shadowsocks", $"ss://{ssPayload}#ss-demo", ProtocolType.Shadowsocks];
    }

    public static IEnumerable<object[]> FileImportCases()
    {
        yield return ["demo.conf", """
            [Interface]
            PrivateKey = fake-private-key
            Address = 10.0.0.2/32
            DNS = 1.1.1.1

            [Peer]
            PublicKey = fake-public-key
            Endpoint = wg.example.com:51820
            AllowedIPs = 0.0.0.0/0, ::/0
            PersistentKeepalive = 25
            """, ProtocolType.WireGuard];

        yield return ["demo.ovpn", """
            client
            dev tun
            proto udp
            remote ovpn.example.com 1194
            auth-user-pass
            """, ProtocolType.OpenVpn];
    }

    private static ConnectionImportService CreateService() => new(new IConnectionProfileParser[]
    {
        new VlessUriParser(),
        new VmessUriParser(),
        new TrojanUriParser(),
        new ShadowsocksUriParser(),
        new WireGuardConfigParser(),
        new OpenVpnConfigParser(),
        new JsonConnectionProfileParser()
    });
}

public sealed class TransportSecurityTests
{
    [Fact]
    public void DpapiSelfTest_RoundTripsSecret()
    {
        var result = TransportSecuritySelfTest.Run();

        Assert.True(result.Passed);
        Assert.Equal("novavpn-self-test-secret", result.RestoredValue);
    }

    [Fact]
    public void ProtectedStoredCopy_DoesNotKeepSensitiveFieldsInPlainTextOnWindows()
    {
        var plain = CreateSensitiveProfile();

        var stored = ProfileSecretProtector.ProtectForStorage(plain);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(plain.Password, stored.Password);
            return;
        }

        AssertProtected(stored.RawLink, plain.RawLink);
        AssertProtected(stored.RawConfig, plain.RawConfig);
        AssertProtected(stored.Username, plain.Username);
        AssertProtected(stored.Password, plain.Password);
        AssertProtected(stored.UserId, plain.UserId);
        AssertProtected(stored.PrivateKey, plain.PrivateKey);
        AssertProtected(stored.PresharedKey, plain.PresharedKey);
    }

    public static ProxyProfile CreateSensitiveProfile() => new()
    {
        Id = "security-test",
        Name = "security-demo",
        ProtocolType = ProtocolType.Vless,
        RawLink = "vless://secret-link",
        RawConfig = "private config body",
        Address = "vpn.example.com",
        Port = 443,
        Username = "demo-user",
        Password = "demo-password",
        UserId = "00000000-0000-0000-0000-000000000010",
        PrivateKey = "private-key",
        PresharedKey = "preshared-key"
    };

    private static void AssertProtected(string storedValue, string plainText)
    {
        Assert.StartsWith("dpapi:", storedValue, StringComparison.Ordinal);
        Assert.NotEqual(plainText, storedValue);
    }
}

public sealed class RepositoryPersistenceTests
{
    [Fact]
    public async Task ProfileRepository_SaveAsync_ProtectsSecretsOnDiskAndLoadsPlaintext()
    {
        using var workspace = TestAppDataScope.Create();
        var repository = new JsonFileProfileRepository();
        var profile = TransportSecurityTests.CreateSensitiveProfile();

        await repository.SaveAsync(profile);

        var storedJson = await File.ReadAllTextAsync(Path.Combine(AppPaths.ProfilesDir, "profiles.json"));
        if (OperatingSystem.IsWindows())
        {
            Assert.Contains("dpapi:", storedJson);
            Assert.DoesNotContain(profile.RawLink, storedJson);
            Assert.DoesNotContain(profile.RawConfig, storedJson);
            Assert.DoesNotContain(profile.Password, storedJson);
            Assert.DoesNotContain(profile.PrivateKey, storedJson);
        }

        var loaded = Assert.Single(await repository.GetAllAsync());
        Assert.Equal(profile.RawLink, loaded.RawLink);
        Assert.Equal(profile.RawConfig, loaded.RawConfig);
        Assert.Equal(profile.Password, loaded.Password);
        Assert.Equal(profile.UserId, loaded.UserId);
        Assert.Equal(profile.PrivateKey, loaded.PrivateKey);
        Assert.Equal(profile.PresharedKey, loaded.PresharedKey);
    }

    [Fact]
    public async Task ProfileRepository_GetAllAsync_BacksUpCorruptProfileStore()
    {
        using var workspace = TestAppDataScope.Create();
        var repository = new JsonFileProfileRepository();
        Directory.CreateDirectory(AppPaths.ProfilesDir);
        await File.WriteAllTextAsync(Path.Combine(AppPaths.ProfilesDir, "profiles.json"), "{ definitely not json");

        var profiles = await repository.GetAllAsync();

        Assert.Empty(profiles);
        Assert.NotEmpty(Directory.GetFiles(AppPaths.ProfilesDir, "profiles.corrupt-*.json.bak"));
    }

    [Fact]
    public async Task AppSettingsRepository_SaveAsync_ReplacesSettingsAndRemovesTempFile()
    {
        using var workspace = TestAppDataScope.Create();
        var repository = new JsonAppSettingsRepository();
        var settings = new AppSettings
        {
            Theme = "Light",
            AccentColor = "#123456",
            AutoConnect = true,
            PreferredEngine = "xray"
        };

        await repository.SaveAsync(settings);

        var loaded = await repository.LoadAsync();
        Assert.Equal("Light", loaded.Theme);
        Assert.Equal("#123456", loaded.AccentColor);
        Assert.True(loaded.AutoConnect);
        Assert.Equal("xray", loaded.PreferredEngine);
        Assert.Empty(Directory.GetFiles(AppPaths.DataDir, "settings.json.*.tmp"));
    }
}




public sealed class ConfigPreviewRedactorTests
{
    [Fact]
    public void Redact_JsonConfig_MasksRuntimeSecretsButKeepsEndpointContext()
    {
        const string raw = """
        {
          "outbounds": [
            {
              "protocol": "vless",
              "settings": {
                "vnext": [
                  {
                    "address": "vpn.example.com",
                    "users": [ { "id": "00000000-0000-0000-0000-000000000010", "password": "demo-password" } ]
                  }
                ]
              }
            }
          ]
        }
        """;

        var redacted = ConfigPreviewRedactor.Redact(raw);

        Assert.Contains("vpn.example.com", redacted);
        Assert.Contains("[redacted]", redacted);
        Assert.DoesNotContain("00000000-0000-0000-0000-000000000010", redacted);
        Assert.DoesNotContain("demo-password", redacted);
    }

    [Fact]
    public void Redact_OpenVpnConfig_MasksInlineSecretsAndPemBlocks()
    {
        const string raw = """
        client
        remote vpn.example.com 1194
        auth-user-pass password.txt
        <key>
        -----BEGIN PRIVATE KEY-----
        super-secret-key
        -----END PRIVATE KEY-----
        </key>
        """;

        var redacted = ConfigPreviewRedactor.Redact(raw);

        Assert.Contains("remote vpn.example.com 1194", redacted);
        Assert.Contains("auth-user-pass [redacted]", redacted);
        Assert.Contains("<key>", redacted);
        Assert.DoesNotContain("password.txt", redacted);
        Assert.DoesNotContain("super-secret-key", redacted);
    }
}
public sealed class SensitiveLogRedactorTests
{
    [Fact]
    public void Redact_MasksVpnLinksCredentialsAndKeys()
    {
        const string raw = "link=vless://00000000-0000-0000-0000-000000000010@example.com:443?security=tls password=demo-password PrivateKey = private-key PresharedKey=preshared-key dpapi:abc123==";

        var redacted = SensitiveLogRedactor.Redact(raw);

        Assert.Contains("vless://[redacted]", redacted);
        Assert.Contains("password=[redacted]", redacted);
        Assert.Contains("PrivateKey = [redacted]", redacted);
        Assert.Contains("PresharedKey=[redacted]", redacted);
        Assert.Contains("dpapi:[redacted]", redacted);
        Assert.DoesNotContain("demo-password", redacted);
        Assert.DoesNotContain("private-key", redacted);
        Assert.DoesNotContain("preshared-key", redacted);
        Assert.DoesNotContain("00000000-0000-0000-0000-000000000010", redacted);
    }

    [Fact]
    public void Redact_MasksJsonSensitiveFields()
    {
        const string raw = "{\"password\":\"demo-password\",\"userId\":\"00000000-0000-0000-0000-000000000010\",\"host\":\"example.com\"}";

        var redacted = SensitiveLogRedactor.Redact(raw);

        Assert.Contains("\"password\":\"[redacted]\"", redacted);
        Assert.Contains("\"userId\":\"[redacted]\"", redacted);
        Assert.Contains("\"host\":\"example.com\"", redacted);
        Assert.DoesNotContain("demo-password", redacted);
        Assert.DoesNotContain("00000000-0000-0000-0000-000000000010", redacted);
    }

    [Fact]
    public void InMemoryAppLogService_Write_StoresOnlyRedactedMessages()
    {
        using var workspace = TestAppDataScope.Create();
        var log = new InMemoryAppLogService();

        log.Write("test", "trojan://secret@example.com:443 password=demo-password");

        var line = Assert.Single(log.GetRecent());
        var fileText = File.ReadAllText(AppPaths.AppLogPath);
        Assert.Contains("trojan://[redacted]", line);
        Assert.DoesNotContain("demo-password", line);
        Assert.DoesNotContain("secret@example.com", fileText);
        Assert.DoesNotContain("demo-password", fileText);
    }
}
public sealed class RuntimeToolSourceClassifierTests
{
    [Fact]
    public void Classify_MissingPath_IsUntrustedMissing()
    {
        var source = RuntimeToolSourceClassifier.Classify(string.Empty, "Missing");

        Assert.Equal("Missing", source.Label);
        Assert.False(source.IsTrusted);
    }

    [Fact]
    public void Classify_CustomConfiguredPath_IsUntrustedCustom()
    {
        var source = RuntimeToolSourceClassifier.Classify(Path.Combine(Path.GetTempPath(), "xray.exe"), "Custom");

        Assert.Equal("Custom", source.Label);
        Assert.False(source.IsTrusted);
    }

    [Fact]
    public void Classify_PathResolvedTool_IsUntrustedPath()
    {
        var source = RuntimeToolSourceClassifier.Classify(Path.Combine(Path.GetTempPath(), "xray.exe"), "PATH");

        Assert.Equal("PATH", source.Label);
        Assert.False(source.IsTrusted);
    }

    [Fact]
    public void Classify_BundledToolPath_IsTrustedBundled()
    {
        using var workspace = TestAppDataScope.Create();
        var source = RuntimeToolSourceClassifier.Classify(Path.Combine(AppPaths.ToolsDir, "xray", "xray.exe"), "Candidate");

        Assert.Equal("Bundled", source.Label);
        Assert.True(source.IsTrusted);
    }

    [Fact]
    public void Classify_AppDirectoryToolPath_IsTrustedApp()
    {
        var source = RuntimeToolSourceClassifier.Classify(Path.Combine(AppContext.BaseDirectory, "vendor", "xray", "xray.exe"), "Candidate");

        Assert.Equal("App", source.Label);
        Assert.True(source.IsTrusted);
    }

    [Fact]
    public void Classify_SystemToolPath_IsTrustedSystemWhenProgramFilesExists()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (string.IsNullOrWhiteSpace(programFiles))
            return;

        var source = RuntimeToolSourceClassifier.Classify(Path.Combine(programFiles, "OpenVPN", "bin", "openvpn.exe"), "Candidate");

        Assert.Equal("System", source.Label);
        Assert.True(source.IsTrusted);
    }

    [Fact]
    public void Classify_ExternalCandidate_IsUntrustedExternal()
    {
        using var workspace = TestAppDataScope.Create();
        var source = RuntimeToolSourceClassifier.Classify(Path.Combine(Path.GetTempPath(), "novavpn-external", "xray.exe"), "Candidate");

        Assert.Equal("External", source.Label);
        Assert.False(source.IsTrusted);
    }

    [Fact]
    public void IsUnder_DoesNotTreatSiblingPrefixAsChild()
    {
        var root = Path.Combine(Path.GetTempPath(), "novavpn-root");
        var sibling = root + "-sibling";

        Assert.False(RuntimeToolSourceClassifier.IsUnder(Path.Combine(sibling, "xray.exe"), root));
    }
}

public sealed class WindowsProxyControllerTests
{
    [Fact]
    public void Enable_SavesSnapshotOnceAndSetsNovaProxy()
    {
        var settings = new FakeWindowsProxySettingsStore(new ProxySettingsSnapshot
        {
            ProxyEnableExists = true,
            ProxyEnable = 1,
            ProxyServerExists = true,
            ProxyServer = "http=old.proxy:8080",
            ProxyOverrideExists = true,
            ProxyOverride = "localhost"
        });
        var snapshots = new FakeProxySettingsSnapshotStore();
        var notifyCount = 0;
        var controller = new WindowsProxyController(settings, snapshots, () => notifyCount++);

        controller.Enable("127.0.0.1", 2080);
        controller.Enable("127.0.0.1", 2081);

        Assert.Equal(1, snapshots.SaveCount);
        Assert.Equal(2, notifyCount);
        Assert.Equal(1, settings.Current.ProxyEnable);
        Assert.Equal("http=127.0.0.1:2081;https=127.0.0.1:2081", settings.Current.ProxyServer);
        Assert.Equal("localhost", snapshots.StoredSnapshot?.ProxyOverride);
    }

    [Fact]
    public void Disable_WithSnapshot_RestoresOriginalProxyAndDeletesSnapshot()
    {
        var original = new ProxySettingsSnapshot
        {
            ProxyEnableExists = true,
            ProxyEnable = 1,
            ProxyServerExists = true,
            ProxyServer = "http=old.proxy:8080",
            ProxyOverrideExists = true,
            ProxyOverride = "localhost"
        };
        var settings = new FakeWindowsProxySettingsStore(new ProxySettingsSnapshot());
        var snapshots = new FakeProxySettingsSnapshotStore { StoredSnapshot = original };
        var notifyCount = 0;
        var controller = new WindowsProxyController(settings, snapshots, () => notifyCount++);

        controller.Disable();

        Assert.Equal(1, notifyCount);
        Assert.Null(snapshots.StoredSnapshot);
        Assert.Equal(1, settings.Current.ProxyEnable);
        Assert.Equal("http=old.proxy:8080", settings.Current.ProxyServer);
        Assert.Equal("localhost", settings.Current.ProxyOverride);
    }

    [Fact]
    public void Disable_WithoutSnapshot_DisablesProxyWithoutDeletingMissingValuesTwice()
    {
        var settings = new FakeWindowsProxySettingsStore(new ProxySettingsSnapshot
        {
            ProxyEnableExists = true,
            ProxyEnable = 1,
            ProxyServerExists = true,
            ProxyServer = "http=novavpn:2080",
            ProxyOverrideExists = true,
            ProxyOverride = "<local>"
        });
        var snapshots = new FakeProxySettingsSnapshotStore();
        var controller = new WindowsProxyController(settings, snapshots, () => { });

        controller.Disable();

        Assert.True(settings.Current.ProxyEnableExists);
        Assert.Equal(0, settings.Current.ProxyEnable);
        Assert.False(settings.Current.ProxyServerExists);
        Assert.Null(settings.Current.ProxyServer);
        Assert.False(settings.Current.ProxyOverrideExists);
        Assert.Null(settings.Current.ProxyOverride);
    }

    [Fact]
    public void RestoreSavedProxy_WithSnapshot_RestoresAndDeletesSnapshot()
    {
        var settings = new FakeWindowsProxySettingsStore(new ProxySettingsSnapshot());
        var snapshots = new FakeProxySettingsSnapshotStore
        {
            StoredSnapshot = new ProxySettingsSnapshot
            {
                ProxyEnableExists = false,
                ProxyServerExists = false,
                ProxyOverrideExists = true,
                ProxyOverride = "localhost"
            }
        };
        var notifyCount = 0;
        var controller = new WindowsProxyController(settings, snapshots, () => notifyCount++);

        var restored = controller.RestoreSavedProxy();

        Assert.True(restored);
        Assert.Equal(1, notifyCount);
        Assert.Null(snapshots.StoredSnapshot);
        Assert.False(settings.Current.ProxyEnableExists);
        Assert.False(settings.Current.ProxyServerExists);
        Assert.True(settings.Current.ProxyOverrideExists);
        Assert.Equal("localhost", settings.Current.ProxyOverride);
    }

    [Fact]
    public void RestoreSavedProxy_WithoutSnapshot_DoesNothing()
    {
        var settings = new FakeWindowsProxySettingsStore(new ProxySettingsSnapshot { ProxyEnableExists = true, ProxyEnable = 1 });
        var snapshots = new FakeProxySettingsSnapshotStore();
        var notifyCount = 0;
        var controller = new WindowsProxyController(settings, snapshots, () => notifyCount++);

        var restored = controller.RestoreSavedProxy();

        Assert.False(restored);
        Assert.Equal(0, notifyCount);
        Assert.True(settings.Current.ProxyEnableExists);
        Assert.Equal(1, settings.Current.ProxyEnable);
    }
}

internal sealed class FakeWindowsProxySettingsStore(ProxySettingsSnapshot initial) : IWindowsProxySettingsStore
{
    public ProxySettingsSnapshot Current { get; private set; } = Clone(initial);

    public ProxySettingsSnapshot Capture() => Clone(Current);

    public void SetNovaProxy(string host, int port)
    {
        Current.ProxyEnableExists = true;
        Current.ProxyEnable = 1;
        Current.ProxyServerExists = true;
        Current.ProxyServer = $"http={host}:{port};https={host}:{port}";
        Current.ProxyOverrideExists = true;
        Current.ProxyOverride = "<local>";
    }

    public void DisableProxy()
    {
        Current.ProxyEnableExists = true;
        Current.ProxyEnable = 0;
        Current.ProxyServerExists = false;
        Current.ProxyServer = null;
        Current.ProxyOverrideExists = false;
        Current.ProxyOverride = null;
    }

    public void Restore(ProxySettingsSnapshot snapshot) => Current = Clone(snapshot);

    private static ProxySettingsSnapshot Clone(ProxySettingsSnapshot snapshot) => new()
    {
        ProxyEnableExists = snapshot.ProxyEnableExists,
        ProxyEnable = snapshot.ProxyEnable,
        ProxyServerExists = snapshot.ProxyServerExists,
        ProxyServer = snapshot.ProxyServer,
        ProxyOverrideExists = snapshot.ProxyOverrideExists,
        ProxyOverride = snapshot.ProxyOverride
    };
}

internal sealed class FakeProxySettingsSnapshotStore : IProxySettingsSnapshotStore
{
    public ProxySettingsSnapshot? StoredSnapshot { get; set; }
    public int SaveCount { get; private set; }

    public ProxySettingsSnapshot? Load() => StoredSnapshot;

    public void SaveIfMissing(ProxySettingsSnapshot snapshot)
    {
        if (StoredSnapshot is not null)
            return;

        SaveCount++;
        StoredSnapshot = snapshot;
    }

    public void Delete() => StoredSnapshot = null;
}
internal sealed class TestAppDataScope : IDisposable
{
    private readonly IDisposable _appPathScope;
    private readonly string _root;

    private TestAppDataScope(string root, IDisposable appPathScope)
    {
        _root = root;
        _appPathScope = appPathScope;
    }

    public static TestAppDataScope Create()
    {
        var root = Path.Combine(Path.GetTempPath(), $"novavpn-tests-{Guid.NewGuid():N}");
        var appPathScope = AppPaths.UseUserBaseForCurrentAsyncFlow(root);
        return new TestAppDataScope(root, appPathScope);
    }

    public void Dispose()
    {
        _appPathScope.Dispose();
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // Best-effort cleanup for test temp data.
        }
    }
}






