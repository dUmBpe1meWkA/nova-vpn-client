using MyVpn.Core.Abstractions;
using MyVpn.Core.Models;
using MyVpn.Transport.Config;
using MyVpn.Transport.Environment;
using MyVpn.Transport.Platform;
using MyVpn.Transport.Runtime;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MyVpn.Transport.Services;

public sealed class XrayProcessConnectionEngine : IConnectionEngine
{
    private static readonly Regex AnsiEscapePattern = new("\u001b\\[[0-?]*[ -/]*[@-~]", RegexOptions.Compiled);
    private readonly XrayConfigBuilder _configBuilder;
    private readonly ISystemProxyService _systemProxyService;
    private readonly ICoreToolsService _toolsService;
    private readonly Func<AppSettings> _settingsAccessor;
    private readonly IAppLogService _log;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private Process? _process;
    private bool _isStopping;

    public XrayProcessConnectionEngine(
        XrayConfigBuilder configBuilder,
        ISystemProxyService systemProxyService,
        ICoreToolsService toolsService,
        Func<AppSettings> settingsAccessor,
        IAppLogService log)
    {
        _configBuilder = configBuilder;
        _systemProxyService = systemProxyService;
        _toolsService = toolsService;
        _settingsAccessor = settingsAccessor;
        _log = log;
    }

    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;
    public ProxyRuntimeInfo RuntimeInfo { get; } = new();
    public event EventHandler<ConnectionState>? StateChanged;

    public bool SupportsProtocol(ProtocolType protocol) => protocol is
        ProtocolType.Vless or
        ProtocolType.Vmess or
        ProtocolType.Trojan or
        ProtocolType.Shadowsocks or
        ProtocolType.OpenVpn;

    public bool SupportsMode(ConnectionMode mode) => mode == ConnectionMode.Proxy;

    public async Task<ConnectionStartResult> StartAsync(ProxyProfile profile, ConnectionMode mode, CancellationToken cancellationToken = default)
    {
        var logs = new List<string>();
        try
        {
            LogProfileDiagnostics(profile, mode);

            if (profile.ProtocolType == ProtocolType.WireGuard)
            {
                var validation = ValidateWireGuardProfile(profile);
                foreach (var line in validation)
                {
                    logs.Add(line);
                    _log.Write("wireguard.validation", line);
                }

                if (validation.Count > 0)
                    return ConnectionStartResult.Fail(validation[0], logs: logs);

                if (mode == ConnectionMode.Tun)
                {
                    var tunStatus = await _toolsService.CheckTunAvailabilityAsync(_settingsAccessor(), cancellationToken);
                    if (!tunStatus.IsAvailable)
                    {
                        var message = string.IsNullOrWhiteSpace(tunStatus.ErrorMessage)
                            ? "WireGuard/TUN mode requires administrator privileges and a TUN-capable runtime."
                            : tunStatus.ErrorMessage;
                        logs.Add(message);
                        _log.Write("engine", "selected engine -> WireGuard/sing-box");
                        _log.Write("tun.err", message);
                        RuntimeInfo.LastError = message;
                        SetState(ConnectionState.Error);
                        return ConnectionStartResult.Fail(message, logs: logs);
                    }
                }

                await ConnectWireGuardWithSingBoxAsync(profile, mode, cancellationToken);
                logs.Add("WireGuard connection started with sing-box.");
                return ConnectionStartResult.Ok(logs);
            }

            if (!SupportsMode(mode))
                return ConnectionStartResult.Fail("TUN mode requires a TUN-capable runtime. Current configured engine supports Proxy mode only.");

            if (!SupportsProtocol(profile.ProtocolType))
                return ConnectionStartResult.Fail($"{ProtocolDisplayName(profile.ProtocolType)} is not supported by the configured connection engine.");

            await ConnectAsync(profile, cancellationToken);
            logs.Add($"{ProtocolDisplayName(profile.ProtocolType)} connection started.");
            return ConnectionStartResult.Ok(logs);
        }
        catch (Exception ex)
        {
            RuntimeInfo.LastError = ex.Message;
            var message = BuildUserFacingError(profile, ex);
            logs.Add(message);
            logs.Add(ex.ToString());
            _log.Write("connect.err", message);
            _log.Write("connect.trace", ex.ToString());
            return ConnectionStartResult.Fail(message, ex, logs);
        }
    }

    public async Task ConnectAsync(ProxyProfile profile, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (State is ConnectionState.Connected or ConnectionState.Connecting)
                return;

            if (profile.ProtocolType == ProtocolType.WireGuard)
                throw new NotSupportedException("WireGuard profiles must be started through StartAsync so connection mode and runtime dependencies can be validated.");

            RuntimeInfo.LastError = string.Empty;
            SetState(ConnectionState.Connecting);

            if (profile.ProtocolType == ProtocolType.OpenVpn)
            {
                await ConnectOpenVpnAsync(profile, cancellationToken);
                return;
            }

            var socksPort = PortFinder.GetAvailablePort(LocalProxyPorts.DefaultSocksPort);
            var httpPort = PortFinder.GetAvailablePort(socksPort == LocalProxyPorts.DefaultHttpPort
                ? LocalProxyPorts.DefaultHttpPort + 1
                : LocalProxyPorts.DefaultHttpPort);

            if (httpPort == socksPort)
                httpPort = PortFinder.GetAvailablePort(httpPort + 1);

            RuntimeInfo.SocksProxyPort = socksPort;
            RuntimeInfo.HttpProxyPort = httpPort;

            await EmbeddedXrayInstaller.EnsureInstalledAsync();
            var xrayStatus = await _toolsService.ValidateXrayAsync(_settingsAccessor(), cancellationToken);
            if (!xrayStatus.IsAvailable)
                throw new FileNotFoundException("Xray executable not found. Select xray.exe in Settings.", xrayStatus.Path);

            var xrayPath = xrayStatus.Path;
            var configJson = _configBuilder.Build(profile, socksPort, httpPort);
            var configPath = _configBuilder.SaveLastConfig(configJson);

            RuntimeInfo.XrayExecutablePath = xrayPath;
            RuntimeInfo.LastConfigPath = configPath;

            _log.Write("engine", $"using xray: {xrayPath}");
            _log.Write("engine", $"protocol -> {ProtocolDisplayName(profile.ProtocolType)}");
            _log.Write("engine", $"using config: {configPath}");
            _log.Write("engine", $"proxy ports -> http:{httpPort}, socks:{socksPort}");

            var startInfo = new ProcessStartInfo
            {
                FileName = xrayPath,
                ArgumentList = { "run", "-c", configPath },
                WorkingDirectory = Path.GetDirectoryName(xrayPath)!,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            _process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            _process.OutputDataReceived += (_, args) =>
            {
                if (!string.IsNullOrWhiteSpace(args.Data))
                    _log.Write("xray", args.Data);
            };
            _process.ErrorDataReceived += (_, args) =>
            {
                if (!string.IsNullOrWhiteSpace(args.Data))
                {
                    RuntimeInfo.LastError = args.Data;
                    _log.Write("xray.err", args.Data);
                }
            };
            _process.Exited += (_, _) => HandleRuntimeProcessExited("xray", disableSystemProxy: true);

            if (!_process.Start())
                throw new InvalidOperationException("Не удалось запустить xray.exe.");

            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();

            var listening = await PortFinder.WaitUntilListeningAsync(httpPort, TimeSpan.FromSeconds(6), cancellationToken);
            if (!listening)
            {
                if (_process.HasExited)
                    throw new InvalidOperationException($"xray завершился сразу после запуска. Код: {_process.ExitCode}");

                throw new InvalidOperationException("Локальный HTTP proxy не поднялся за 6 секунд.");
            }

            await _systemProxyService.EnableAsync("127.0.0.1", httpPort, cancellationToken);
            RuntimeInfo.IsSystemProxyEnabled = true;
            _log.Write("proxy", $"windows proxy -> 127.0.0.1:{httpPort}");
            SetState(ConnectionState.Connected);
        }
        catch (Exception ex)
        {
            RuntimeInfo.LastError = ex.Message;
            await SafeCleanupAsync(cancellationToken);
            SetState(ConnectionState.Error);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static List<string> ValidateWireGuardProfile(ProxyProfile profile)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(profile.PrivateKey))
            errors.Add("WireGuard config is missing Interface.PrivateKey.");
        if (string.IsNullOrWhiteSpace(profile.InterfaceAddress))
            errors.Add("WireGuard config is missing Interface.Address.");
        if (string.IsNullOrWhiteSpace(profile.PublicKey))
            errors.Add("WireGuard config is missing Peer.PublicKey.");
        if (string.IsNullOrWhiteSpace(profile.Address) || profile.Port <= 0)
            errors.Add("WireGuard config is missing Peer.Endpoint.");
        if (string.IsNullOrWhiteSpace(profile.AllowedIPs))
            errors.Add("WireGuard config is missing Peer.AllowedIPs.");

        return errors;
    }

    private void LogProfileDiagnostics(ProxyProfile profile, ConnectionMode mode)
    {
        _log.Write("diag", $"profile id={profile.Id} name={profile.EffectiveName} protocol={ProtocolDisplayName(profile.ProtocolType)} source={profile.SourceType} mode={mode}");
        _log.Write("diag", $"endpoint hostPresent={!string.IsNullOrWhiteSpace(profile.Address)} port={profile.Port}");
        _log.Write("diag", $"fields uuid={Present(profile.UserId)} password={Present(profile.Password)} cipher={Present(profile.Cipher)} security={Safe(profile.Security)} transport={Safe(profile.Network)} rawConfig={Present(profile.RawConfig)}");
        if (profile.ProtocolType == ProtocolType.WireGuard)
            _log.Write("diag", $"wireguard privateKey={Present(profile.PrivateKey)} publicKey={Present(profile.PublicKey)} address={Present(profile.InterfaceAddress)} allowedIPs={Present(profile.AllowedIPs)} endpoint={Present(profile.Address)}");
    }

    private static string Present(string value) => string.IsNullOrWhiteSpace(value) ? "missing" : "present";
    private static string Safe(string value) => string.IsNullOrWhiteSpace(value) ? "missing" : value;

    private static string BuildUserFacingError(ProxyProfile profile, Exception ex)
    {
        if (profile.ProtocolType == ProtocolType.WireGuard)
        {
            if (ex is FileNotFoundException)
                return "WireGuard runtime not found. Configure sing-box or WireGuard path in Settings.";
            if (ex is UnauthorizedAccessException)
                return "WireGuard connection failed because NovaVPN could not access the runtime or config path.";
            return $"WireGuard connection failed: {ex.Message}";
        }

        return ex.Message;
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (State is ConnectionState.Disconnected or ConnectionState.Disconnecting)
                return;

            SetState(ConnectionState.Disconnecting);
            await SafeCleanupAsync(cancellationToken);
            SetState(ConnectionState.Disconnected);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SafeCleanupAsync(CancellationToken cancellationToken)
    {
        _isStopping = true;
        if (RuntimeInfo.IsSystemProxyEnabled)
        {
            try
            {
                await _systemProxyService.DisableAsync(cancellationToken);
                RuntimeInfo.IsSystemProxyEnabled = false;
                _log.Write("proxy", "windows proxy restored");
            }
            catch (Exception ex)
            {
                _log.Write("proxy.err", ex.Message);
            }
        }

        try
        {
            if (_process is not null && !_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync(cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _log.Write("engine.err", ex.Message);
        }
        finally
        {
            _process?.Dispose();
            _process = null;
            DeleteRuntimeConfig();
            _isStopping = false;
        }
    }

    private void HandleRuntimeProcessExited(string name, bool disableSystemProxy)
    {
        var exitCode = _process?.ExitCode;
        _log.Write("engine", $"{name} exited with code {exitCode}");
        if (_isStopping)
            return;

        _ = Task.Run(async () =>
        {
            if (disableSystemProxy)
            {
                try
                {
                    await _systemProxyService.DisableAsync(CancellationToken.None);
                    _log.Write("proxy", "windows proxy restored after runtime exit");
                }
                catch (Exception ex)
                {
                    _log.Write("proxy.err", ex.Message);
                }

                RuntimeInfo.IsSystemProxyEnabled = false;
            }

            DeleteRuntimeConfig();
            if (State is ConnectionState.Connected or ConnectionState.Connecting)
                SetState(ConnectionState.Disconnected);
        });
    }

    private static string ResolveXrayExecutablePath()
    {
        var candidates = new[]
        {
            AppPaths.XrayExePath,
            Path.Combine(AppContext.BaseDirectory, "xray.exe"),
            Path.Combine(AppContext.BaseDirectory, "vendor", "xray", "xray.exe")
        };

        var existing = candidates.FirstOrDefault(File.Exists);
        if (!string.IsNullOrWhiteSpace(existing))
            return existing;

        throw new FileNotFoundException(
            "xray.exe не найден. Положи его в папку vendor\\xray рядом с solution или рядом с исполняемым файлом.",
            candidates[0]);
    }

    private static string? ResolveWireGuardExecutablePath()
    {
        var programFiles = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFilesX86);
        var candidates = new[]
        {
            Path.Combine(AppPaths.VendorDir, "wireguard", "wireguard.exe"),
            Path.Combine(AppPaths.VendorDir, "wireguard", "wg.exe"),
            Path.Combine(AppContext.BaseDirectory, "wireguard.exe"),
            Path.Combine(AppContext.BaseDirectory, "wg.exe"),
            Path.Combine(programFiles, "WireGuard", "wireguard.exe"),
            Path.Combine(programFiles, "WireGuard", "wg.exe"),
            Path.Combine(programFilesX86, "WireGuard", "wireguard.exe"),
            Path.Combine(programFilesX86, "WireGuard", "wg.exe")
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private async Task ConnectOpenVpnAsync(ProxyProfile profile, CancellationToken cancellationToken)
    {
        var openVpnStatus = await _toolsService.ValidateOpenVpnAsync(_settingsAccessor(), cancellationToken);
        if (!openVpnStatus.IsAvailable)
            throw new FileNotFoundException("OpenVPN executable not found. Select openvpn.exe in Settings.", openVpnStatus.Path);

        var openVpnPath = openVpnStatus.Path;
        var configPath = SaveOpenVpnConfig(profile);

        RuntimeInfo.XrayExecutablePath = openVpnPath;
        RuntimeInfo.LastConfigPath = configPath;

        _log.Write("engine", $"using openvpn: {openVpnPath}");
        _log.Write("engine", $"using config: {configPath}");

        var startInfo = new ProcessStartInfo
        {
            FileName = openVpnPath,
            ArgumentList = { "--config", configPath, "--verb", "3" },
            WorkingDirectory = Path.GetDirectoryName(openVpnPath)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        _process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _process.OutputDataReceived += (_, args) =>
        {
            if (string.IsNullOrWhiteSpace(args.Data))
                return;

            _log.Write("openvpn", args.Data);
            if (args.Data.Contains("Initialization Sequence Completed", StringComparison.OrdinalIgnoreCase))
                connected.TrySetResult();
        };
        _process.ErrorDataReceived += (_, args) =>
        {
            if (string.IsNullOrWhiteSpace(args.Data))
                return;

            RuntimeInfo.LastError = args.Data;
            _log.Write("openvpn.err", args.Data);
        };
        _process.Exited += (_, _) => HandleRuntimeProcessExited("openvpn", disableSystemProxy: false);

        if (!_process.Start())
            throw new InvalidOperationException("Failed to start openvpn.exe.");

        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        try
        {
            await connected.Task.WaitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            if (_process.HasExited)
                throw new InvalidOperationException($"OpenVPN exited before connection was established. Exit code: {_process.ExitCode}");

            throw new TimeoutException("OpenVPN did not report a completed connection within 25 seconds.");
        }

        SetState(ConnectionState.Connected);
    }

    private static string SaveOpenVpnConfig(ProxyProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.RawConfig))
            throw new InvalidOperationException("OpenVPN profile does not contain raw .ovpn config.");

        AppPaths.EnsureCreated();
        Directory.CreateDirectory(Path.GetDirectoryName(AppPaths.LastOpenVpnConfigPath)!);
        WriteRuntimeConfigAtomically(AppPaths.LastOpenVpnConfigPath, profile.RawConfig);
        return AppPaths.LastOpenVpnConfigPath;
    }

    private static string ResolveOpenVpnExecutablePath()
    {
        var candidates = new[]
        {
            AppPaths.OpenVpnExePath,
            Path.Combine(AppContext.BaseDirectory, "openvpn.exe"),
            Path.Combine(AppContext.BaseDirectory, "vendor", "openvpn", "openvpn.exe"),
            Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles), "OpenVPN", "bin", "openvpn.exe"),
            Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFilesX86), "OpenVPN", "bin", "openvpn.exe")
        };

        var existing = candidates.FirstOrDefault(File.Exists);
        if (!string.IsNullOrWhiteSpace(existing))
            return existing;

        throw new FileNotFoundException(
            "OpenVPN executable not found. Install OpenVPN or place openvpn.exe in NovaVPN vendor\\openvpn.",
            candidates[0]);
    }

    private async Task ConnectWireGuardWithSingBoxAsync(ProxyProfile profile, ConnectionMode mode, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (State is ConnectionState.Connected or ConnectionState.Connecting)
                return;

            var singBoxStatus = await _toolsService.ValidateSingBoxAsync(_settingsAccessor(), cancellationToken);
            if (!singBoxStatus.IsAvailable)
                throw new FileNotFoundException("WireGuard Proxy mode requires sing-box. Select sing-box.exe in Settings.", singBoxStatus.Path);

            RuntimeInfo.LastError = string.Empty;
            SetState(ConnectionState.Connecting);

            var httpPort = PortFinder.GetAvailablePort(LocalProxyPorts.DefaultHttpPort);
            var socksPort = httpPort;

            RuntimeInfo.SocksProxyPort = socksPort;
            RuntimeInfo.HttpProxyPort = httpPort;

            var configJson = BuildSingBoxWireGuardConfig(profile, mode, socksPort, httpPort);
            var configPath = SaveSingBoxConfig(configJson);

            RuntimeInfo.XrayExecutablePath = singBoxStatus.Path;
            RuntimeInfo.LastConfigPath = configPath;

            _log.Write("engine", "selected engine -> SingBoxWireGuardEngine");
            _log.Write("engine", $"using sing-box: {singBoxStatus.Path}");
            _log.Write("engine", "protocol -> WireGuard");
            _log.Write("engine", $"mode -> {mode}");
            _log.Write("engine", $"using config: {configPath}");
            _log.Write("engine", $"proxy ports -> http:{httpPort}, socks:{socksPort}");
            _log.Write("engine", $"sing-box check args -> check -c \"{configPath}\"");
            _log.Write("engine", $"sing-box run args -> run -c \"{configPath}\"");
            _log.Write("sing-box.config", RedactSensitiveConfig(configJson));

            var check = await RunProcessToCompletionAsync(
                singBoxStatus.Path,
                ["check", "-c", configPath],
                Path.GetDirectoryName(singBoxStatus.Path)!,
                TimeSpan.FromSeconds(12),
                cancellationToken);

            WriteProcessResult("sing-box.check", check);
            if (check.ExitCode != 0)
            {
                var detail = FirstNonEmpty(check.StandardError, check.StandardOutput, "sing-box check failed.");
                RuntimeInfo.LastError = detail;
                throw new InvalidOperationException($"sing-box config validation failed: {detail}");
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = singBoxStatus.Path,
                ArgumentList = { "run", "-c", configPath },
                WorkingDirectory = Path.GetDirectoryName(singBoxStatus.Path)!,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            var output = new ProcessOutputCapture();
            _process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            _process.OutputDataReceived += (_, args) =>
            {
                var line = CleanProcessText(args.Data);
                if (!string.IsNullOrWhiteSpace(line))
                {
                    output.AppendOutput(line);
                    _log.Write("sing-box", line);
                }
            };
            _process.ErrorDataReceived += (_, args) =>
            {
                var line = CleanProcessText(args.Data);
                if (!string.IsNullOrWhiteSpace(line))
                {
                    output.AppendError(line);
                    RuntimeInfo.LastError = line;
                    _log.Write("sing-box.err", line);
                }
            };
            _process.Exited += (_, _) => HandleRuntimeProcessExited("sing-box", disableSystemProxy: true);

            if (!_process.Start())
                throw new InvalidOperationException("Failed to start sing-box.exe.");

            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();

            if (mode == ConnectionMode.Proxy)
            {
                var listening = await PortFinder.WaitUntilListeningAsync(httpPort, TimeSpan.FromSeconds(8), cancellationToken);
                if (!listening)
                {
                    if (_process.HasExited)
                    {
                        var detail = FirstNonEmpty(output.ErrorText, output.OutputText, "no stderr/stdout captured");
                        throw new InvalidOperationException($"sing-box exited before local proxy was ready. Exit code: {_process.ExitCode}. {detail}");
                    }

                    throw new InvalidOperationException("Local HTTP proxy did not become ready within 8 seconds.");
                }

                _log.Write("proxy", $"local mixed proxy ready -> 127.0.0.1:{httpPort}");
                var health = await CheckLocalProxyHealthAsync(httpPort, cancellationToken);
                _log.Write("proxy.health", health);

                await _systemProxyService.EnableAsync("127.0.0.1", httpPort, cancellationToken);
                RuntimeInfo.IsSystemProxyEnabled = true;
                _log.Write("proxy", $"windows proxy -> 127.0.0.1:{httpPort}");
            }

            SetState(ConnectionState.Connected);
        }
        catch
        {
            await SafeCleanupAsync(cancellationToken);
            SetState(ConnectionState.Error);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string BuildSingBoxWireGuardConfig(ProxyProfile profile, ConnectionMode mode, int socksPort, int httpPort)
    {
        var localAddresses = ToJsonArray(profile.InterfaceAddress);
        var allowedIps = ToJsonArray(profile.AllowedIPs);
        var peer = new JsonObject
        {
            ["address"] = profile.Address,
            ["port"] = profile.Port,
            ["public_key"] = profile.PublicKey,
            ["allowed_ips"] = allowedIps
        };

        if (!string.IsNullOrWhiteSpace(profile.PresharedKey))
            peer["pre_shared_key"] = profile.PresharedKey;

        if (profile.PersistentKeepalive > 0)
            peer["persistent_keepalive_interval"] = profile.PersistentKeepalive;

        var endpoints = new JsonArray
        {
            new JsonObject
            {
                ["type"] = "wireguard",
                ["tag"] = "wg-ep",
                ["system"] = mode == ConnectionMode.Tun,
                ["mtu"] = 1408,
                ["address"] = localAddresses,
                ["private_key"] = profile.PrivateKey,
                ["peers"] = new JsonArray(peer)
            }
        };

        var inbounds = mode == ConnectionMode.Tun
            ? new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "tun",
                    ["tag"] = "tun-in",
                    ["interface_name"] = "NovaVPN",
                    ["inet4_address"] = FirstAddress(localAddresses),
                    ["auto_route"] = true,
                    ["strict_route"] = true,
                    ["sniff"] = true
                }
            }
            : new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "mixed",
                    ["tag"] = "mixed-in",
                    ["listen"] = "127.0.0.1",
                    ["listen_port"] = httpPort
                }
            };

        var routeRules = mode == ConnectionMode.Tun
            ? new JsonArray
            {
                new JsonObject
                {
                    ["inbound"] = new JsonArray("tun-in"),
                    ["action"] = "route",
                    ["outbound"] = "wg-ep"
                }
            }
            : new JsonArray
            {
                new JsonObject
                {
                    ["inbound"] = new JsonArray("mixed-in"),
                    ["action"] = "route",
                    ["outbound"] = "wg-ep"
                }
            };

        var config = new JsonObject
        {
            ["log"] = new JsonObject
            {
                ["level"] = "info"
            },
            ["inbounds"] = inbounds,
            ["endpoints"] = endpoints,
            ["route"] = new JsonObject
            {
                ["rules"] = routeRules,
                ["final"] = "wg-ep"
            }
        };

        if (!string.IsNullOrWhiteSpace(profile.Dns))
        {
            config["dns"] = new JsonObject
            {
                ["servers"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["type"] = "udp",
                        ["tag"] = "wireguard-dns",
                        ["server"] = profile.Dns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "1.1.1.1",
                        ["server_port"] = 53,
                        ["detour"] = "wg-ep"
                    }
                }
            };
        }

        return config.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static async Task<ProcessExecutionResult> RunProcessToCompletionAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start {Path.GetFileName(fileName)}.");

        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, cancellationToken);

        var stdoutTask = process.StandardOutput.ReadToEndAsync(linkedCts.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(linkedCts.Token);

        try
        {
            await process.WaitForExitAsync(linkedCts.Token);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Process may have exited between checks.
            }

            return new ProcessExecutionResult(-1, string.Empty, $"{Path.GetFileName(fileName)} timed out after {timeout.TotalSeconds:0}s.");
        }

        return new ProcessExecutionResult(
            process.ExitCode,
            CleanProcessText(await stdoutTask),
            CleanProcessText(await stderrTask));
    }

    private void WriteProcessResult(string category, ProcessExecutionResult result)
    {
        _log.Write(category, $"exit={result.ExitCode}");
        if (!string.IsNullOrWhiteSpace(result.StandardOutput))
            _log.Write($"{category}.out", CleanProcessText(result.StandardOutput).Trim());
        if (!string.IsNullOrWhiteSpace(result.StandardError))
            _log.Write($"{category}.err", CleanProcessText(result.StandardError).Trim());
    }

    private static string FirstNonEmpty(params string[] values) =>
        CleanProcessText(values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty).Trim();

    private static string CleanProcessText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        return AnsiEscapePattern.Replace(value, string.Empty);
    }

    private static string RedactSensitiveConfig(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            RedactNode(node);
            return node?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "<invalid config>";
        }
        catch
        {
            return "<config redaction failed>";
        }
    }

    private static void RedactNode(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            foreach (var key in obj.Select(x => x.Key).ToList())
            {
                if (key.Contains("private", StringComparison.OrdinalIgnoreCase) ||
                    key.Contains("pre_shared", StringComparison.OrdinalIgnoreCase) ||
                    key.Contains("password", StringComparison.OrdinalIgnoreCase) ||
                    key.Contains("uuid", StringComparison.OrdinalIgnoreCase) ||
                    key.Contains("token", StringComparison.OrdinalIgnoreCase))
                {
                    obj[key] = "<redacted>";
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

    private static string SaveSingBoxConfig(string content)
    {
        AppPaths.EnsureCreated();
        var path = Path.Combine(AppPaths.StateDir, "last-sing-box-wireguard.json");
        WriteRuntimeConfigAtomically(path, content);
        return path;
    }

    private static void WriteRuntimeConfigAtomically(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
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

    private void DeleteRuntimeConfig()
    {
        var path = RuntimeInfo.LastConfigPath;
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            if (File.Exists(path) && Path.GetFullPath(path).StartsWith(AppPaths.StateDir, StringComparison.OrdinalIgnoreCase))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            _log.Write("config.err", ex.Message);
        }
    }

    private static async Task<string> CheckLocalProxyHealthAsync(int httpPort, CancellationToken cancellationToken)
    {
        var handler = new HttpClientHandler
        {
            Proxy = new WebProxy($"http://127.0.0.1:{httpPort}"),
            UseProxy = true
        };

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };

        try
        {
            using var response = await client.GetAsync("https://api.ipify.org", linked.Token);
            var body = (await response.Content.ReadAsStringAsync(linked.Token)).Trim();
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Proxy health check returned HTTP {(int)response.StatusCode}.");

            return string.IsNullOrWhiteSpace(body)
                ? "proxy health check passed"
                : $"proxy health check passed; external ip {body}";
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"WireGuard local proxy started, but traffic health check failed: {ex.Message}", ex);
        }
    }

    private static JsonArray ToJsonArray(string csv)
    {
        var array = new JsonArray();
        foreach (var value in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            array.Add(value);

        return array;
    }

    private static string FirstAddress(JsonArray addresses) =>
        addresses.FirstOrDefault()?.GetValue<string>() ?? "172.16.0.2/32";

    private void SetState(ConnectionState state)
    {
        State = state;
        StateChanged?.Invoke(this, state);
    }

    private static string ProtocolDisplayName(ProtocolType protocolType) => protocolType switch
    {
        ProtocolType.Vmess => "VMess",
        ProtocolType.Shadowsocks => "Shadowsocks",
        ProtocolType.WireGuard => "WireGuard",
        ProtocolType.OpenVpn => "OpenVPN",
        _ => protocolType.ToString()
    };

    private sealed record ProcessExecutionResult(int ExitCode, string StandardOutput, string StandardError);

    private sealed class ProcessOutputCapture
    {
        private readonly StringBuilder _output = new();
        private readonly StringBuilder _error = new();

        public string OutputText => _output.ToString();
        public string ErrorText => _error.ToString();

        public void AppendOutput(string line)
        {
            lock (_output)
                _output.AppendLine(line);
        }

        public void AppendError(string line)
        {
            lock (_error)
                _error.AppendLine(line);
        }
    }
}




