using Microsoft.Win32;
using MyVpn.Core.Abstractions;
using System.Runtime.InteropServices;

namespace MyVpn.Transport.Platform;

public sealed class WindowsSystemProxyService : ISystemProxyService
{
    private const int InternetOptionSettingsChanged = 39;
    private const int InternetOptionRefresh = 37;

    public Task EnableAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
            return Task.CompletedTask;

        using var key = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Internet Settings", writable: true)
            ?? throw new InvalidOperationException("Не удалось открыть ключ Internet Settings.");

        key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
        key.SetValue("ProxyServer", $"http={host}:{port};https={host}:{port}", RegistryValueKind.String);
        key.SetValue("ProxyOverride", "<local>", RegistryValueKind.String);

        NotifyWinInet();
        return Task.CompletedTask;
    }

    public Task DisableAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
            return Task.CompletedTask;

        using var key = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Internet Settings", writable: true)
            ?? throw new InvalidOperationException("Не удалось открыть ключ Internet Settings.");

        key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
        key.DeleteValue("ProxyServer", true);
        key.DeleteValue("ProxyOverride", true);

        NotifyWinInet();
        return Task.CompletedTask;
    }

    private static void NotifyWinInet()
    {
        InternetSetOption(IntPtr.Zero, InternetOptionSettingsChanged, IntPtr.Zero, 0);
        InternetSetOption(IntPtr.Zero, InternetOptionRefresh, IntPtr.Zero, 0);
    }

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);
}
