namespace MyVpn.Core.Models;

public sealed class ProxyProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Default";
    public string DisplayLabel { get; set; } = string.Empty;
    public ProtocolType ProtocolType { get; set; } = ProtocolType.Vless;
    public ConnectionProfileSourceType SourceType { get; set; } = ConnectionProfileSourceType.PastedLink;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? LastUsedAt { get; set; }
    public bool IsFavorite { get; set; }
    public string Country { get; set; } = string.Empty;
    public string CountryCode { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string ServerName { get; set; } = string.Empty;
    public string RawLink { get; set; } = string.Empty;
    public string RawConfig { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Host
    {
        get => Address;
        set => Address = value;
    }
    public int Port { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string Uuid
    {
        get => UserId;
        set => UserId = value;
    }
    public string Security { get; set; } = string.Empty;
    public string Cipher { get; set; } = string.Empty;
    public string Network { get; set; } = string.Empty;
    public string Transport
    {
        get => Network;
        set => Network = value;
    }
    public string Sni { get; set; } = string.Empty;
    public string HostHeader { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public int AlterId { get; set; }
    public string PublicKey { get; set; } = string.Empty;
    public string PrivateKey { get; set; } = string.Empty;
    public string PresharedKey { get; set; } = string.Empty;
    public string InterfaceAddress { get; set; } = string.Empty;
    public string Dns { get; set; } = string.Empty;
    public string AllowedIPs { get; set; } = string.Empty;
    public int PersistentKeepalive { get; set; }
    public string ShortId { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
    public string Flow { get; set; } = string.Empty;

    public string EffectiveName => !string.IsNullOrWhiteSpace(DisplayLabel)
        ? DisplayLabel
        : !string.IsNullOrWhiteSpace(Name)
            ? Name
            : !string.IsNullOrWhiteSpace(ServerName)
                ? ServerName
                : Address;

    public string DisplayName =>
        string.IsNullOrWhiteSpace(Address)
            ? EffectiveName
            : $"{EffectiveName} - {Address}:{Port}";
}
