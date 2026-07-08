using MyVpn.Core.Models;

namespace MyVpn.App.ViewModels;

public sealed class ServerListItemViewModel : ViewModelBase
{
    private int _latencyMs;
    private string _reachabilityText = "Check";
    private bool _isFavorite;

    public ServerListItemViewModel(
        ProxyProfile profile,
        string countryCode,
        string countryName,
        string city,
        string title,
        string subtitle,
        int latencyMs)
    {
        Profile = profile;
        CountryCode = countryCode;
        CountryName = countryName;
        City = city;
        Title = title;
        Subtitle = subtitle;
        _latencyMs = latencyMs;
    }

    public ProxyProfile Profile { get; }
    public string CountryCode { get; }
    public string CountryName { get; }
    public string City { get; }
    public string Flag => CountryCode;
    public string Title { get; }
    public string Subtitle { get; }
    public string ProtocolText => Profile.ProtocolType switch
    {
        ProtocolType.Vless => FormatProtocol("VLESS"),
        ProtocolType.Vmess => FormatProtocol("VMess"),
        ProtocolType.Trojan => FormatProtocol("Trojan"),
        ProtocolType.Shadowsocks => FormatProtocol("Shadowsocks"),
        ProtocolType.WireGuard => FormatProtocol("WireGuard"),
        ProtocolType.OpenVpn => FormatProtocol("OpenVPN"),
        _ => FormatProtocol("Custom")
    };

    public int LatencyMs
    {
        get => _latencyMs;
        set
        {
            if (SetProperty(ref _latencyMs, value))
                RaisePropertyChanged(nameof(LatencyText));
        }
    }

    public string ReachabilityText
    {
        get => _reachabilityText;
        set
        {
            if (SetProperty(ref _reachabilityText, string.IsNullOrWhiteSpace(value) ? "Check" : value))
                RaisePropertyChanged(nameof(LatencyText));
        }
    }

    public string LatencyText => LatencyMs > 0 ? $"{LatencyMs} ms" : ReachabilityText;

    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (SetProperty(ref _isFavorite, value))
                RaisePropertyChanged(nameof(FavoriteGlyph));
        }
    }

    public string FavoriteGlyph => IsFavorite ? "★" : "☆";

    public string SearchBlob =>
        $"{Title} {Subtitle} {ProtocolText} {CountryCode} {CountryName} {City} {Profile.Name} {Profile.Address}".ToLowerInvariant();

    private string FormatProtocol(string protocol)
    {
        var transport = string.IsNullOrWhiteSpace(Profile.Transport) ? Profile.Network : Profile.Transport;
        return string.IsNullOrWhiteSpace(transport) ? protocol : $"{protocol} | {transport.ToUpperInvariant()}";
    }
}
