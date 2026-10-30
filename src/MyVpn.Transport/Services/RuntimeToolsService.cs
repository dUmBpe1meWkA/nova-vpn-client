using System.Diagnostics;
using System.Security.Principal;
using MyVpn.Core.Abstractions;
using MyVpn.Core.Models;
using MyVpn.Transport.Environment;

namespace MyVpn.Transport.Services;

public sealed class RuntimeToolsService : ICoreToolsService
{
    public string GetXrayPath(AppSettings settings) => ResolvePath(settings.XrayPath, "xray.exe", XrayCandidates()).Path;
    public string GetSingBoxPath(AppSettings settings) => ResolvePath(settings.SingBoxPath, "sing-box.exe", SingBoxCandidates()).Path;
    public string GetOpenVpnPath(AppSettings settings) => ResolvePath(settings.OpenVpnPath, "openvpn.exe", OpenVpnCandidates()).Path;

    public void SetXrayPath(AppSettings settings, string path) => settings.XrayPath = NormalizeSelectedPath(path);
    public void SetSingBoxPath(AppSettings settings, string path) => settings.SingBoxPath = NormalizeSelectedPath(path);
    public void SetOpenVpnPath(AppSettings settings, string path) => settings.OpenVpnPath = NormalizeSelectedPath(path);

    public Task<RuntimeToolStatus> ValidateXrayAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
        ValidateToolAsync("Xray", settings.XrayPath, "xray.exe", XrayCandidates(), "version", cancellationToken);

    public Task<RuntimeToolStatus> ValidateSingBoxAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
        ValidateToolAsync("sing-box", settings.SingBoxPath, "sing-box.exe", SingBoxCandidates(), "version", cancellationToken);

    public Task<RuntimeToolStatus> ValidateOpenVpnAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
        ValidateToolAsync("OpenVPN", settings.OpenVpnPath, "openvpn.exe", OpenVpnCandidates(), "--version", cancellationToken);

    public async Task<TunAvailabilityStatus> CheckTunAvailabilityAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var singBox = await ValidateSingBoxAsync(settings, cancellationToken);
        var wireGuardPath = ResolvePath(string.Empty, "wireguard.exe", WireGuardCandidates()).Path;
        var hasWireGuard = !string.IsNullOrWhiteSpace(wireGuardPath) && File.Exists(wireGuardPath);
        var isWindows = OperatingSystem.IsWindows();
        var isAdmin = IsAdministrator();
        var runtimePath = singBox.IsAvailable ? singBox.Path : wireGuardPath;

        var status = new TunAvailabilityStatus
        {
            IsWindows = isWindows,
            IsAdministrator = isAdmin,
            HasTunRuntime = singBox.IsAvailable || hasWireGuard,
            RuntimePath = runtimePath
        };

        if (!isWindows)
            status.ErrorMessage = "TUN mode is not available on this platform in the current build.";
        else if (!isAdmin)
            status.ErrorMessage = "TUN mode requires administrator privileges. Restart NovaVPN as administrator.";
        else if (!status.HasTunRuntime)
            status.ErrorMessage = "TUN mode requires sing-box or WireGuard runtime support.";

        return status;
    }

    public async Task<RuntimeToolsSnapshot> ValidateAllAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var xray = await ValidateXrayAsync(settings, cancellationToken);
        var singBox = await ValidateSingBoxAsync(settings, cancellationToken);
        var openVpn = await ValidateOpenVpnAsync(settings, cancellationToken);
        var tun = await CheckTunAvailabilityAsync(settings, cancellationToken);
        return new RuntimeToolsSnapshot
        {
            Xray = xray,
            SingBox = singBox,
            OpenVpn = openVpn,
            Tun = tun
        };
    }

    private static async Task<RuntimeToolStatus> ValidateToolAsync(
        string name,
        string configuredPath,
        string expectedFileName,
        IEnumerable<string> candidates,
        string versionArgument,
        CancellationToken cancellationToken)
    {
        var resolved = ResolvePath(configuredPath, expectedFileName, candidates);
        var source = RuntimeToolSourceClassifier.Classify(resolved.Path, resolved.Source);
        var status = new RuntimeToolStatus
        {
            ToolName = name,
            Path = resolved.Path,
            IsFound = resolved.Exists,
            SourceLabel = source.Label,
            IsTrustedSource = source.IsTrusted
        };

        if (!resolved.Exists)
        {
            status.ErrorMessage = string.IsNullOrWhiteSpace(configuredPath)
                ? $"{name} executable was not found."
                : $"{name} executable was not found at the configured path.";
            return status;
        }

        var fileName = Path.GetFileName(resolved.Path);
        status.IsExecutable = fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        if (!status.IsExecutable)
        {
            status.ErrorMessage = $"{name} path must point to an .exe file.";
            return status;
        }

        if (!fileName.Equals(expectedFileName, StringComparison.OrdinalIgnoreCase))
            status.ErrorMessage = $"{name} path should point to {expectedFileName}.";

        var version = await TryReadVersionAsync(resolved.Path, versionArgument, cancellationToken);
        if (!string.IsNullOrWhiteSpace(version))
            status.Version = version;

        return status;
    }

    private static async Task<string> TryReadVersionAsync(string executablePath, string argument, CancellationToken cancellationToken)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                WorkingDirectory = Path.GetDirectoryName(executablePath)!,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add(argument);

            using var process = Process.Start(startInfo);
            if (process is null)
                return string.Empty;

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
            await process.WaitForExitAsync(linked.Token);
            var output = (await process.StandardOutput.ReadToEndAsync(cancellationToken)).Trim();
            var error = (await process.StandardError.ReadToEndAsync(cancellationToken)).Trim();
            var firstLine = (output.Length == 0 ? error : output)
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault();
            return firstLine ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static (string Path, bool Exists, string Source) ResolvePath(string configuredPath, string expectedFileName, IEnumerable<string> candidates)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var normalized = System.Environment.ExpandEnvironmentVariables(configuredPath.Trim());
            return (normalized, File.Exists(normalized), "Custom");
        }

        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
                return (candidate, true, "Candidate");
        }

        var fromPath = FindOnPath(expectedFileName);
        if (!string.IsNullOrWhiteSpace(fromPath))
            return (fromPath, true, "PATH");

        return (candidates.FirstOrDefault() ?? expectedFileName, false, "Missing");
    }


    private static string NormalizeSelectedPath(string path) =>
        string.IsNullOrWhiteSpace(path) ? string.Empty : Path.GetFullPath(path.Trim());

    private static IEnumerable<string> XrayCandidates()
    {
        foreach (var baseDir in ToolBases())
            yield return Path.Combine(baseDir, "xray", "xray.exe");
        yield return AppPaths.XrayExePath;
        yield return Path.Combine(AppContext.BaseDirectory, "xray.exe");
        yield return Path.Combine(AppContext.BaseDirectory, "vendor", "xray", "xray.exe");
    }

    private static IEnumerable<string> SingBoxCandidates()
    {
        foreach (var baseDir in ToolBases())
            yield return Path.Combine(baseDir, "sing-box", "sing-box.exe");
        yield return AppPaths.SingBoxExePath;
        yield return Path.Combine(AppContext.BaseDirectory, "sing-box.exe");
        yield return Path.Combine(AppContext.BaseDirectory, "vendor", "sing-box", "sing-box.exe");
    }

    private static IEnumerable<string> OpenVpnCandidates()
    {
        foreach (var baseDir in ToolBases())
            yield return Path.Combine(baseDir, "openvpn", "openvpn.exe");
        yield return AppPaths.OpenVpnExePath;
        yield return Path.Combine(AppContext.BaseDirectory, "openvpn.exe");
        yield return Path.Combine(AppContext.BaseDirectory, "vendor", "openvpn", "openvpn.exe");
        yield return Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles), "OpenVPN", "bin", "openvpn.exe");
        yield return Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFilesX86), "OpenVPN", "bin", "openvpn.exe");
    }

    private static IEnumerable<string> WireGuardCandidates()
    {
        foreach (var baseDir in ToolBases())
        {
            yield return Path.Combine(baseDir, "wireguard", "wireguard.exe");
            yield return Path.Combine(baseDir, "wireguard", "wg.exe");
        }

        yield return Path.Combine(AppContext.BaseDirectory, "wireguard.exe");
        yield return Path.Combine(AppContext.BaseDirectory, "wg.exe");
        yield return Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles), "WireGuard", "wireguard.exe");
        yield return Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles), "WireGuard", "wg.exe");
        yield return Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFilesX86), "WireGuard", "wireguard.exe");
        yield return Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFilesX86), "WireGuard", "wg.exe");
    }

    private static IEnumerable<string> ToolBases()
    {
        yield return AppPaths.NovaToolsBase;
        yield return AppPaths.ToolsDir;
        yield return Path.Combine(AppContext.BaseDirectory, "Tools");
        yield return Path.Combine(AppContext.BaseDirectory, "tools");
        yield return Path.Combine(AppContext.BaseDirectory, "runtime");

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && dir is not null; i++, dir = dir.Parent)
        {
            yield return Path.Combine(dir.FullName, "tools");
            yield return Path.Combine(dir.FullName, "runtime");
            yield return Path.Combine(dir.FullName, "src", "MyVpn.App", "Tools");
        }
    }

    private static string FindOnPath(string fileName)
    {
        var pathValue = System.Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var path in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var candidate = Path.Combine(path, fileName);
            if (File.Exists(candidate))
                return candidate;
        }

        return string.Empty;
    }

    private static bool IsAdministrator()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}






