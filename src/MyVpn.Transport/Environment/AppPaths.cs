using System;
using System.IO;
using System.Threading;

namespace MyVpn.Transport.Environment;

public static class AppPaths
{
    private static readonly AsyncLocal<string?> UserBaseOverride = new();

    public static string InstallBase => AppContext.BaseDirectory;

    public static string UserBase => UserBaseOverride.Value ??
        Path.Combine(
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
            "MyVpnClient");

    public static string VendorDir => Path.Combine(UserBase, "vendor");
    public static string NovaToolsBase => UserBaseOverride.Value is { } userBase
        ? Path.Combine(userBase, "nova-tools")
        : Path.Combine(
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData),
            "NovaVPN",
            "tools");
    public static string ToolsDir => Path.Combine(UserBase, "tools");
    public static string XrayDir => Path.Combine(VendorDir, "xray");
    public static string XrayExePath => Path.Combine(XrayDir, "xray.exe");
    public static string OpenVpnDir => Path.Combine(VendorDir, "openvpn");
    public static string OpenVpnExePath => Path.Combine(OpenVpnDir, "openvpn.exe");
    public static string SingBoxDir => Path.Combine(VendorDir, "sing-box");
    public static string SingBoxExePath => Path.Combine(SingBoxDir, "sing-box.exe");

    public static string DataDir => Path.Combine(UserBase, "data");
    public static string LogsDir => Path.Combine(DataDir, "logs");
    public static string StateDir => Path.Combine(DataDir, "state");
    public static string ProfilesDir => Path.Combine(DataDir, "profiles");

    public static string LastConfigPath => Path.Combine(StateDir, "last-xray-config.json");
    public static string LastOpenVpnConfigPath => Path.Combine(StateDir, "last-openvpn-config.ovpn");
    public static string AppLogPath => Path.Combine(LogsDir, "app.log");
    public static string StartupErrorLogPath => Path.Combine(LogsDir, "startup-error.log");
    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string ServerGeoLocationsPath => Path.Combine(DataDir, "server-geolocation.json");

    public static IDisposable UseUserBaseForCurrentAsyncFlow(string userBase)
    {
        var previous = UserBaseOverride.Value;
        UserBaseOverride.Value = userBase;
        return new UserBaseScope(previous);
    }

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(UserBase);
        Directory.CreateDirectory(VendorDir);
        Directory.CreateDirectory(NovaToolsBase);
        Directory.CreateDirectory(ToolsDir);
        Directory.CreateDirectory(XrayDir);
        Directory.CreateDirectory(OpenVpnDir);
        Directory.CreateDirectory(SingBoxDir);
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(LogsDir);
        Directory.CreateDirectory(StateDir);
        Directory.CreateDirectory(ProfilesDir);
    }

    private sealed class UserBaseScope(string? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            UserBaseOverride.Value = previous;
            _disposed = true;
        }
    }
}
