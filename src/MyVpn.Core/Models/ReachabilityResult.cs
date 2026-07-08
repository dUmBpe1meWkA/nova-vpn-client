namespace MyVpn.Core.Models;

public sealed class ReachabilityResult
{
    public ProtocolType ProtocolType { get; set; }
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; }
    public string Transport { get; set; } = string.Empty;
    public bool IsReachable { get; set; }
    public int? LatencyMs { get; set; }
    public string StatusText { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
}
