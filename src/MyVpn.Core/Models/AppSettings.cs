namespace MyVpn.Core.Models;

public sealed class AppSettings
{
    public AdBlockMode AdBlockMode { get; set; } = AdBlockMode.Off;
    public ConnectionMode ConnectionMode { get; set; } = ConnectionMode.Proxy;
    public bool AutoStart { get; set; }
    public bool AutoConnect { get; set; }
    public string Theme { get; set; } = "Dark";
    public string AccentColor { get; set; } = "#7467FF";
    public string ManageSubscriptionUrl { get; set; } = string.Empty;
    public string ConfigPath { get; set; } = string.Empty;
    public string XrayPath { get; set; } = string.Empty;
    public string SingBoxPath { get; set; } = string.Empty;
    public string OpenVpnPath { get; set; } = string.Empty;
    public string PreferredEngine { get; set; } = "Auto";
    public SubscriptionInfo Subscription { get; set; } = new();
    public HashSet<string> FavoriteProfileIds { get; set; } = [];
}
