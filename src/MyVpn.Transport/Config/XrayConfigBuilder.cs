using System.Text.Json;
using System.Text.Json.Nodes;
using MyVpn.Core.Models;
using MyVpn.Transport.Environment;

namespace MyVpn.Transport.Config;

public sealed class XrayConfigBuilder
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public string Build(ProxyProfile profile)
        => Build(profile, LocalProxyPorts.DefaultSocksPort, LocalProxyPorts.DefaultHttpPort);

    public string Build(ProxyProfile profile, int socksPort, int httpPort)
        => BuildInternal(profile, settings: null, socksPort, httpPort);

    public string Build(ProxyProfile profile, AppSettings settings, int socksPort, int httpPort)
        => BuildInternal(profile, settings, socksPort, httpPort);

    private static string BuildInternal(ProxyProfile profile, AppSettings? settings, int socksPort, int httpPort)
    {
        if (profile.ProtocolType == ProtocolType.OpenVpn)
            throw new NotSupportedException("OpenVPN profiles are started by the OpenVPN process engine, not Xray.");

        if (profile.ProtocolType == ProtocolType.WireGuard)
            throw new NotSupportedException("WireGuard profiles require a WireGuard/sing-box engine and are not routed through Xray.");

        var config = new JsonObject
        {
            ["log"] = new JsonObject
            {
                ["loglevel"] = "info"
            },
            ["inbounds"] = new JsonArray
            {
                new JsonObject
                {
                    ["tag"] = "socks-in",
                    ["listen"] = "127.0.0.1",
                    ["port"] = socksPort,
                    ["protocol"] = "socks",
                    ["settings"] = new JsonObject
                    {
                        ["udp"] = true,
                        ["auth"] = "noauth"
                    },
                    ["sniffing"] = new JsonObject
                    {
                        ["enabled"] = true,
                        ["destOverride"] = new JsonArray("http", "tls", "quic")
                    }
                },
                new JsonObject
                {
                    ["tag"] = "http-in",
                    ["listen"] = "127.0.0.1",
                    ["port"] = httpPort,
                    ["protocol"] = "http",
                    ["settings"] = new JsonObject(),
                    ["sniffing"] = new JsonObject
                    {
                        ["enabled"] = true,
                        ["destOverride"] = new JsonArray("http", "tls")
                    }
                }
            },
            ["outbounds"] = new JsonArray
            {
                BuildProxyOutbound(profile),
                new JsonObject
                {
                    ["tag"] = "direct",
                    ["protocol"] = "freedom"
                },
                new JsonObject
                {
                    ["tag"] = "block",
                    ["protocol"] = "blackhole"
                }
            },
            ["routing"] = new JsonObject
            {
                ["domainStrategy"] = "AsIs",
                ["rules"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["type"] = "field",
                        ["port"] = "0-65535",
                        ["network"] = "tcp,udp",
                        ["outboundTag"] = "proxy"
                    }
                }
            }
        };

        var dnsSection = BuildDnsSection(settings);
        if (dnsSection is not null)
            config["dns"] = dnsSection;

        return config.ToJsonString(JsonOptions);
    }

    private static JsonObject BuildProxyOutbound(ProxyProfile profile) => profile.ProtocolType switch
    {
        ProtocolType.Vless => BuildVlessOutbound(ValidateCommon(profile, requireUuid: true)),
        ProtocolType.Vmess => BuildVmessOutbound(ValidateCommon(profile, requireUuid: true)),
        ProtocolType.Trojan => BuildTrojanOutbound(ValidateCommon(profile, requirePassword: true)),
        ProtocolType.Shadowsocks => BuildShadowsocksOutbound(ValidateCommon(profile, requirePassword: true, requireCipher: true)),
        _ => throw new NotSupportedException($"{ProtocolDisplayName(profile.ProtocolType)} is not supported by the Xray engine.")
    };

    private static ProxyProfile ValidateCommon(
        ProxyProfile profile,
        bool requireUuid = false,
        bool requirePassword = false,
        bool requireCipher = false)
    {
        if (string.IsNullOrWhiteSpace(profile.Address))
            throw new InvalidOperationException($"{ProtocolDisplayName(profile.ProtocolType)} profile is missing host/IP.");
        if (profile.Port is <= 0 or > 65535)
            throw new InvalidOperationException($"{ProtocolDisplayName(profile.ProtocolType)} profile has an invalid port.");
        if (requireUuid && string.IsNullOrWhiteSpace(profile.UserId))
            throw new InvalidOperationException($"{ProtocolDisplayName(profile.ProtocolType)} profile is missing UUID.");
        if (requirePassword && string.IsNullOrWhiteSpace(profile.Password))
            throw new InvalidOperationException($"{ProtocolDisplayName(profile.ProtocolType)} profile is missing password/key.");
        if (requireCipher && string.IsNullOrWhiteSpace(profile.Cipher))
            throw new InvalidOperationException($"{ProtocolDisplayName(profile.ProtocolType)} profile is missing cipher/method.");

        return profile;
    }

    private static JsonObject BuildVlessOutbound(ProxyProfile profile) => new()
    {
        ["tag"] = "proxy",
        ["protocol"] = "vless",
        ["settings"] = new JsonObject
        {
            ["vnext"] = new JsonArray
            {
                new JsonObject
                {
                    ["address"] = profile.Address,
                    ["port"] = profile.Port,
                    ["users"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["id"] = profile.UserId,
                            ["encryption"] = "none",
                            ["flow"] = string.IsNullOrWhiteSpace(profile.Flow) ? null : profile.Flow
                        }
                    }
                }
            }
        },
        ["streamSettings"] = BuildStreamSettings(profile, defaultSecurity: "none")
    };

    private static JsonObject BuildVmessOutbound(ProxyProfile profile) => new()
    {
        ["tag"] = "proxy",
        ["protocol"] = "vmess",
        ["settings"] = new JsonObject
        {
            ["vnext"] = new JsonArray
            {
                new JsonObject
                {
                    ["address"] = profile.Address,
                    ["port"] = profile.Port,
                    ["users"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["id"] = profile.UserId,
                            ["alterId"] = profile.AlterId,
                            ["security"] = string.IsNullOrWhiteSpace(profile.Cipher) ? "auto" : profile.Cipher
                        }
                    }
                }
            }
        },
        ["streamSettings"] = BuildStreamSettings(profile, defaultSecurity: string.IsNullOrWhiteSpace(profile.Security) ? "none" : profile.Security)
    };

    private static JsonObject BuildTrojanOutbound(ProxyProfile profile) => new()
    {
        ["tag"] = "proxy",
        ["protocol"] = "trojan",
        ["settings"] = new JsonObject
        {
            ["servers"] = new JsonArray
            {
                new JsonObject
                {
                    ["address"] = profile.Address,
                    ["port"] = profile.Port,
                    ["password"] = profile.Password
                }
            }
        },
        ["streamSettings"] = BuildStreamSettings(profile, defaultSecurity: "tls")
    };

    private static JsonObject BuildShadowsocksOutbound(ProxyProfile profile) => new()
    {
        ["tag"] = "proxy",
        ["protocol"] = "shadowsocks",
        ["settings"] = new JsonObject
        {
            ["servers"] = new JsonArray
            {
                new JsonObject
                {
                    ["address"] = profile.Address,
                    ["port"] = profile.Port,
                    ["method"] = string.IsNullOrWhiteSpace(profile.Cipher) ? "aes-256-gcm" : profile.Cipher,
                    ["password"] = profile.Password
                }
            }
        }
    };

    private static JsonObject BuildWireGuardOutbound(ProxyProfile profile)
    {
        var peer = new JsonObject
        {
            ["publicKey"] = profile.PublicKey,
            ["endpoint"] = $"{profile.Address}:{profile.Port}",
            ["allowedIPs"] = ToJsonArray(string.IsNullOrWhiteSpace(profile.AllowedIPs) ? "0.0.0.0/0,::/0" : profile.AllowedIPs)
        };

        if (!string.IsNullOrWhiteSpace(profile.PresharedKey))
            peer["preSharedKey"] = profile.PresharedKey;
        if (profile.PersistentKeepalive > 0)
            peer["keepAlive"] = profile.PersistentKeepalive;

        return new JsonObject
        {
            ["tag"] = "proxy",
            ["protocol"] = "wireguard",
            ["settings"] = new JsonObject
            {
                ["secretKey"] = profile.PrivateKey,
                ["address"] = ToJsonArray(string.IsNullOrWhiteSpace(profile.InterfaceAddress) ? "172.16.0.2/32" : profile.InterfaceAddress),
                ["peers"] = new JsonArray { peer },
                ["noKernelTun"] = true,
                ["mtu"] = 1420,
                ["domainStrategy"] = "ForceIP"
            }
        };
    }

    private static JsonObject BuildStreamSettings(ProxyProfile profile, string defaultSecurity)
    {
        var network = string.IsNullOrWhiteSpace(profile.Network) ? "tcp" : profile.Network;
        var security = string.IsNullOrWhiteSpace(profile.Security) ? defaultSecurity : profile.Security;

        var streamSettings = new JsonObject
        {
            ["network"] = network,
            ["security"] = security
        };

        if (security.Equals("tls", StringComparison.OrdinalIgnoreCase))
        {
            streamSettings["tlsSettings"] = new JsonObject
            {
                ["serverName"] = string.IsNullOrWhiteSpace(profile.Sni) ? profile.HostHeader : profile.Sni
            };
        }

        if (security.Equals("reality", StringComparison.OrdinalIgnoreCase))
        {
            streamSettings["realitySettings"] = new JsonObject
            {
                ["serverName"] = profile.Sni,
                ["fingerprint"] = string.IsNullOrWhiteSpace(profile.Fingerprint) ? "chrome" : profile.Fingerprint,
                ["publicKey"] = profile.PublicKey,
                ["shortId"] = profile.ShortId,
                ["spiderX"] = "/"
            };
        }

        if (network.Equals("ws", StringComparison.OrdinalIgnoreCase))
        {
            streamSettings["wsSettings"] = new JsonObject
            {
                ["path"] = string.IsNullOrWhiteSpace(profile.Path) ? "/" : profile.Path,
                ["headers"] = string.IsNullOrWhiteSpace(profile.HostHeader)
                    ? null
                    : new JsonObject { ["Host"] = profile.HostHeader }
            };
        }

        if (network.Equals("grpc", StringComparison.OrdinalIgnoreCase))
        {
            streamSettings["grpcSettings"] = new JsonObject
            {
                ["serviceName"] = profile.Path.TrimStart('/')
            };
        }

        return streamSettings;
    }

    private static JsonArray ToJsonArray(string csv)
    {
        var array = new JsonArray();
        foreach (var value in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            array.Add(value);

        return array;
    }

    private static string ProtocolDisplayName(ProtocolType protocolType) => protocolType switch
    {
        ProtocolType.Vmess => "VMess",
        ProtocolType.Shadowsocks => "Shadowsocks",
        ProtocolType.WireGuard => "WireGuard",
        ProtocolType.OpenVpn => "OpenVPN",
        _ => protocolType.ToString()
    };

    private static JsonObject? BuildDnsSection(AppSettings? settings)
    {
        if (settings is null)
            return null;

        string[] servers = settings.AdBlockMode switch
        {
            AdBlockMode.Balanced => new[]
            {
                "94.140.14.14",
                "94.140.15.15"
            },
            AdBlockMode.FamilySafe => new[]
            {
                "94.140.14.15",
                "94.140.15.16"
            },
            _ => Array.Empty<string>()
        };

        if (servers.Length == 0)
            return null;

        var serversJson = new JsonArray();
        foreach (var server in servers)
            serversJson.Add(server);

        return new JsonObject
        {
            ["servers"] = serversJson,
            ["queryStrategy"] = "UseIP"
        };
    }

    public string SaveLastConfig(string content)
    {
        AppPaths.EnsureCreated();
        var path = AppPaths.LastConfigPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        WriteConfigAtomically(path, content);
        return path;
    }

    private static void WriteConfigAtomically(string path, string content)
    {
        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, content);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }
}

