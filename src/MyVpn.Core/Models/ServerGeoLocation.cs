namespace MyVpn.Core.Models;

public sealed class ServerGeoLocation
{
    public string CountryCode { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
}
