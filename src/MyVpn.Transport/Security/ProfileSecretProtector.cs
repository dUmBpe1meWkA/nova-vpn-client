using MyVpn.Core.Models;

namespace MyVpn.Transport.Security;

public static class ProfileSecretProtector
{
    public static ProxyProfile ProtectForStorage(ProxyProfile profile) => new()
    {
        Id = profile.Id,
        Name = profile.Name,
        DisplayLabel = profile.DisplayLabel,
        ProtocolType = profile.ProtocolType,
        SourceType = profile.SourceType,
        CreatedAt = profile.CreatedAt,
        UpdatedAt = profile.UpdatedAt,
        LastUsedAt = profile.LastUsedAt,
        IsFavorite = profile.IsFavorite,
        Country = profile.Country,
        CountryCode = profile.CountryCode,
        City = profile.City,
        ServerName = profile.ServerName,
        RawLink = DpapiStringProtector.Protect(profile.RawLink),
        RawConfig = DpapiStringProtector.Protect(profile.RawConfig),
        Address = profile.Address,
        Port = profile.Port,
        Username = DpapiStringProtector.Protect(profile.Username),
        Password = DpapiStringProtector.Protect(profile.Password),
        UserId = DpapiStringProtector.Protect(profile.UserId),
        Security = profile.Security,
        Cipher = profile.Cipher,
        Network = profile.Network,
        Sni = profile.Sni,
        HostHeader = profile.HostHeader,
        Path = profile.Path,
        AlterId = profile.AlterId,
        PublicKey = profile.PublicKey,
        PrivateKey = DpapiStringProtector.Protect(profile.PrivateKey),
        PresharedKey = DpapiStringProtector.Protect(profile.PresharedKey),
        InterfaceAddress = profile.InterfaceAddress,
        Dns = profile.Dns,
        AllowedIPs = profile.AllowedIPs,
        PersistentKeepalive = profile.PersistentKeepalive,
        ShortId = profile.ShortId,
        Fingerprint = profile.Fingerprint,
        Flow = profile.Flow
    };

    public static bool UnprotectInPlace(ProxyProfile profile)
    {
        var changed = false;
        changed |= UnprotectField(profile.RawLink, value => profile.RawLink = value);
        changed |= UnprotectField(profile.RawConfig, value => profile.RawConfig = value);
        changed |= UnprotectField(profile.Username, value => profile.Username = value);
        changed |= UnprotectField(profile.Password, value => profile.Password = value);
        changed |= UnprotectField(profile.UserId, value => profile.UserId = value);
        changed |= UnprotectField(profile.PrivateKey, value => profile.PrivateKey = value);
        changed |= UnprotectField(profile.PresharedKey, value => profile.PresharedKey = value);
        return changed;
    }

    private static bool UnprotectField(string value, Action<string> assign)
    {
        if (!DpapiStringProtector.IsProtected(value))
            return false;

        try
        {
            assign(DpapiStringProtector.Unprotect(value));
            return true;
        }
        catch
        {
            return false;
        }
    }
}
