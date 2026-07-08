namespace MyVpn.Core.Models;

public sealed class ServerInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
    public string CountryCode { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Protocol { get; set; } = "VLESS";
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; }
}
