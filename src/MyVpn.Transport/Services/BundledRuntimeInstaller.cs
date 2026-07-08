using MyVpn.Core.Abstractions;
using MyVpn.Core.Models;
using MyVpn.Transport.Environment;

namespace MyVpn.Transport.Services;

public sealed class BundledRuntimeInstaller : IBundledRuntimeInstaller
{
    public async Task<BundledRuntimeInstallResult> EnsureBundledRuntimesInstalledAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var result = new BundledRuntimeInstallResult();

        var xrayPath = await InstallToolAsync("xray", "xray.exe", cancellationToken);
        if (!string.IsNullOrWhiteSpace(xrayPath))
        {
            result.Messages.Add($"Bundled Xray available at {xrayPath}");
            if (string.IsNullOrWhiteSpace(settings.XrayPath))
            {
                settings.XrayPath = xrayPath;
                result.SettingsChanged = true;
            }
        }
        else
        {
            result.Messages.Add("Bundled Xray not found in app Tools directory.");
        }

        var singBoxPath = await InstallToolAsync("sing-box", "sing-box.exe", cancellationToken);
        if (!string.IsNullOrWhiteSpace(singBoxPath))
        {
            result.Messages.Add($"Bundled sing-box available at {singBoxPath}");
            if (string.IsNullOrWhiteSpace(settings.SingBoxPath))
            {
                settings.SingBoxPath = singBoxPath;
                result.SettingsChanged = true;
            }
        }
        else
        {
            result.Messages.Add("Bundled sing-box not found in app Tools directory.");
        }

        return result;
    }

    public async Task<string> UseBundledXrayAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var path = await InstallToolAsync("xray", "xray.exe", cancellationToken);
        if (string.IsNullOrWhiteSpace(path))
            throw new FileNotFoundException("Bundled xray.exe was not found in the app Tools directory.");

        settings.XrayPath = path;
        return path;
    }

    public async Task<string> UseBundledSingBoxAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var path = await InstallToolAsync("sing-box", "sing-box.exe", cancellationToken);
        if (string.IsNullOrWhiteSpace(path))
            throw new FileNotFoundException("Bundled sing-box.exe was not found in the app Tools directory.");

        settings.SingBoxPath = path;
        return path;
    }

    private static async Task<string> InstallToolAsync(string toolName, string executableName, CancellationToken cancellationToken)
    {
        AppPaths.EnsureCreated();

        var sourceDirectory = FindBundledToolDirectory(toolName);
        if (string.IsNullOrWhiteSpace(sourceDirectory))
            return string.Empty;

        var destinationDirectory = Path.Combine(AppPaths.NovaToolsBase, toolName);
        Directory.CreateDirectory(destinationDirectory);

        foreach (var sourceFile in Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var relative = Path.GetRelativePath(sourceDirectory, sourceFile);
            var destinationFile = Path.Combine(destinationDirectory, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destinationFile)!);

            if (ShouldCopy(sourceFile, destinationFile))
            {
                await using var source = File.Open(sourceFile, FileMode.Open, FileAccess.Read, FileShare.Read);
                await using var destination = File.Open(destinationFile, FileMode.Create, FileAccess.Write, FileShare.None);
                await source.CopyToAsync(destination, cancellationToken);
                File.SetLastWriteTimeUtc(destinationFile, File.GetLastWriteTimeUtc(sourceFile));
            }
        }

        var installedExe = Path.Combine(destinationDirectory, executableName);
        return File.Exists(installedExe) ? installedExe : string.Empty;
    }

    private static bool ShouldCopy(string sourceFile, string destinationFile)
    {
        if (!File.Exists(destinationFile))
            return true;

        var source = new FileInfo(sourceFile);
        var destination = new FileInfo(destinationFile);
        return source.Length != destination.Length || source.LastWriteTimeUtc > destination.LastWriteTimeUtc;
    }

    private static string FindBundledToolDirectory(string toolName)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Tools", toolName),
            Path.Combine(AppContext.BaseDirectory, "tools", toolName),
            Path.Combine(AppContext.BaseDirectory, "vendor", toolName),
            Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "MyVpn.App", "Tools", toolName),
            Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "tools", toolName)
        };

        return candidates.FirstOrDefault(path => Directory.Exists(path)) ?? string.Empty;
    }

    private static string FindRepositoryRoot(string startDirectory)
    {
        var dir = new DirectoryInfo(startDirectory);
        for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "MyVpn.App")))
                return dir.FullName;
        }

        return startDirectory;
    }
}
