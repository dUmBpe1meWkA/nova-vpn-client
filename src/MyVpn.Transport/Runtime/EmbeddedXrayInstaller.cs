using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using MyVpn.Transport.Environment;

namespace MyVpn.Transport.Runtime;

public static class EmbeddedXrayInstaller
{
    private const string ResourceName = "MyVpn.App.Assets.Embedded.xray.zip";

    public static bool IsInstalled() => File.Exists(AppPaths.XrayExePath);

    public static async Task EnsureInstalledAsync()
    {
        AppPaths.EnsureCreated();

        if (IsInstalled())
            return;

        var entryAssembly = Assembly.GetEntryAssembly();
        var assembly = entryAssembly ?? typeof(EmbeddedXrayInstaller).Assembly;

        await using var stream = assembly.GetManifestResourceStream(ResourceName);
        if (stream == null)
            throw new FileNotFoundException($"Embedded resource not found: {ResourceName}");

        var tempZip = Path.Combine(AppPaths.StateDir, "xray_embedded.zip");

        await using (var file = File.Create(tempZip))
        {
            await stream.CopyToAsync(file);
        }

        await Task.Run(() =>
        {
            Directory.CreateDirectory(AppPaths.XrayDir);
            ZipFile.ExtractToDirectory(tempZip, AppPaths.XrayDir, true);
        });

        try
        {
            File.Delete(tempZip);
        }
        catch
        {
        }

        if (!File.Exists(AppPaths.XrayExePath))
        {
            var exe = Directory
                .GetFiles(AppPaths.XrayDir, "xray.exe", SearchOption.AllDirectories)
                .FirstOrDefault();

            if (exe == null)
                throw new FileNotFoundException("xray.exe was not found after extraction.");

            if (!string.Equals(exe, AppPaths.XrayExePath, StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(exe, AppPaths.XrayExePath, true);
            }
        }

        if (!File.Exists(AppPaths.XrayExePath))
            throw new FileNotFoundException("xray.exe installation failed.");
    }
}
