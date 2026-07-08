namespace MyVpn.Core.Models;

public sealed class ManualConnectionInput
{
    public string DisplayName { get; set; } = string.Empty;
    public ProtocolType ProtocolType { get; set; } = ProtocolType.Custom;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string Uuid { get; set; } = string.Empty;
    public string Sni { get; set; } = string.Empty;
    public string Security { get; set; } = string.Empty;
    public string Transport { get; set; } = string.Empty;
    public string CountryCode { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
}
