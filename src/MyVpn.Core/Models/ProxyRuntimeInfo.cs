namespace MyVpn.Core.Models;

public sealed class ProxyRuntimeInfo
{
    public string XrayExecutablePath { get; set; } = string.Empty;
    public string LastConfigPath { get; set; } = string.Empty;
    public bool IsSystemProxyEnabled { get; set; }
    public int SocksProxyPort { get; set; } = LocalProxyPorts.DefaultSocksPort;
    public int HttpProxyPort { get; set; } = LocalProxyPorts.DefaultHttpPort;
    public string LastError { get; set; } = string.Empty;
}
