using Microsoft.Win32;
using MyVpn.Core.Abstractions;
using MyVpn.Transport.Environment;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;

namespace MyVpn.Transport.Platform;

public sealed class WindowsSystemProxyService : ISystemProxyService
{
    private const int InternetOptionSettingsChanged = 39;
    private const int InternetOptionRefresh = 37;
    private readonly WindowsProxyController _controller;

    public WindowsSystemProxyService()
        : this(new RegistryWindowsProxySettingsStore(), new FileProxySettingsSnapshotStore(), NotifyWinInet)
    {
    }

    public WindowsSystemProxyService(
        IWindowsProxySettingsStore settingsStore,
        IProxySettingsSnapshotStore snapshotStore,
        Action? notifyWinInet = null)
    {
        _controller = new WindowsProxyController(settingsStore, snapshotStore, notifyWinInet ?? (() => { }));
    }

    public Task EnableAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
            return Task.CompletedTask;

        AppPaths.EnsureCreated();
        _controller.Enable(host, port);
        return Task.CompletedTask;
    }

    public Task DisableAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
            return Task.CompletedTask;

        _controller.Disable();
        return Task.CompletedTask;
    }

    public Task<bool> RestoreSavedProxyAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
            return Task.FromResult(false);

        return Task.FromResult(_controller.RestoreSavedProxy());
    }

    private static void NotifyWinInet()
    {
        InternetSetOption(IntPtr.Zero, InternetOptionSettingsChanged, IntPtr.Zero, 0);
        InternetSetOption(IntPtr.Zero, InternetOptionRefresh, IntPtr.Zero, 0);
    }

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);
}

public sealed class WindowsProxyController(
    IWindowsProxySettingsStore settingsStore,
    IProxySettingsSnapshotStore snapshotStore,
    Action notifyWinInet)
{
    public void Enable(string host, int port)
    {
        snapshotStore.SaveIfMissing(settingsStore.Capture());
        settingsStore.SetNovaProxy(host, port);
        notifyWinInet();
    }

    public void Disable()
    {
        var snapshot = snapshotStore.Load();
        if (snapshot is null)
        {
            settingsStore.DisableProxy();
        }
        else
        {
            settingsStore.Restore(snapshot);
            snapshotStore.Delete();
        }

        notifyWinInet();
    }

    public bool RestoreSavedProxy()
    {
        var snapshot = snapshotStore.Load();
        if (snapshot is null)
            return false;

        settingsStore.Restore(snapshot);
        snapshotStore.Delete();
        notifyWinInet();
        return true;
    }
}

public interface IWindowsProxySettingsStore
{
    ProxySettingsSnapshot Capture();
    void SetNovaProxy(string host, int port);
    void DisableProxy();
    void Restore(ProxySettingsSnapshot snapshot);
}

public interface IProxySettingsSnapshotStore
{
    ProxySettingsSnapshot? Load();
    void SaveIfMissing(ProxySettingsSnapshot snapshot);
    void Delete();
}

public sealed class FileProxySettingsSnapshotStore : IProxySettingsSnapshotStore
{
    private static string SnapshotPath => Path.Combine(AppPaths.StateDir, "windows-proxy-before-novavpn.json");

    public ProxySettingsSnapshot? Load()
    {
        try
        {
            if (!File.Exists(SnapshotPath))
                return null;

            return JsonSerializer.Deserialize<ProxySettingsSnapshot>(File.ReadAllText(SnapshotPath));
        }
        catch
        {
            return null;
        }
    }

    public void SaveIfMissing(ProxySettingsSnapshot snapshot)
    {
        if (File.Exists(SnapshotPath))
            return;

        Directory.CreateDirectory(Path.GetDirectoryName(SnapshotPath)!);
        File.WriteAllText(SnapshotPath, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
    }

    public void Delete()
    {
        try
        {
            if (File.Exists(SnapshotPath))
                File.Delete(SnapshotPath);
        }
        catch
        {
        }
    }
}

public sealed class RegistryWindowsProxySettingsStore : IWindowsProxySettingsStore
{
    private const string InternetSettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    [SupportedOSPlatform("windows")]
    public ProxySettingsSnapshot Capture()
    {
        using var key = OpenInternetSettingsKey();
        return new ProxySettingsSnapshot
        {
            ProxyEnableExists = key.GetValue("ProxyEnable") is not null,
            ProxyEnable = Convert.ToInt32(key.GetValue("ProxyEnable", 0)),
            ProxyServerExists = key.GetValue("ProxyServer") is not null,
            ProxyServer = key.GetValue("ProxyServer") as string,
            ProxyOverrideExists = key.GetValue("ProxyOverride") is not null,
            ProxyOverride = key.GetValue("ProxyOverride") as string
        };
    }

    [SupportedOSPlatform("windows")]
    public void SetNovaProxy(string host, int port)
    {
        using var key = OpenInternetSettingsKey();
        key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
        key.SetValue("ProxyServer", $"http={host}:{port};https={host}:{port}", RegistryValueKind.String);
        key.SetValue("ProxyOverride", "<local>", RegistryValueKind.String);
    }

    [SupportedOSPlatform("windows")]
    public void DisableProxy()
    {
        using var key = OpenInternetSettingsKey();
        key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
        key.DeleteValue("ProxyServer", false);
        key.DeleteValue("ProxyOverride", false);
    }

    [SupportedOSPlatform("windows")]
    public void Restore(ProxySettingsSnapshot snapshot)
    {
        using var key = OpenInternetSettingsKey();
        RestoreValue(key, "ProxyEnable", snapshot.ProxyEnableExists, snapshot.ProxyEnable, RegistryValueKind.DWord);
        RestoreValue(key, "ProxyServer", snapshot.ProxyServerExists, snapshot.ProxyServer, RegistryValueKind.String);
        RestoreValue(key, "ProxyOverride", snapshot.ProxyOverrideExists, snapshot.ProxyOverride, RegistryValueKind.String);
    }

    [SupportedOSPlatform("windows")]
    private static RegistryKey OpenInternetSettingsKey() =>
        Registry.CurrentUser.OpenSubKey(InternetSettingsKey, writable: true)
        ?? throw new InvalidOperationException("Не удалось открыть ключ Internet Settings.");

    [SupportedOSPlatform("windows")]
    private static void RestoreValue(RegistryKey key, string name, bool exists, object? value, RegistryValueKind kind)
    {
        if (!exists)
        {
            key.DeleteValue(name, false);
            return;
        }

        key.SetValue(name, value ?? string.Empty, kind);
    }
}

public sealed class ProxySettingsSnapshot
{
    public bool ProxyEnableExists { get; set; }
    public int ProxyEnable { get; set; }
    public bool ProxyServerExists { get; set; }
    public string? ProxyServer { get; set; }
    public bool ProxyOverrideExists { get; set; }
    public string? ProxyOverride { get; set; }
}



