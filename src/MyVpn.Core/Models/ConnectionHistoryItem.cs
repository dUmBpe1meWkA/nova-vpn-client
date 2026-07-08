namespace MyVpn.Core.Models;

public sealed class ConnectionHistoryItem
{
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? EndedAt { get; set; }
    public string ProfileId { get; set; } = string.Empty;
    public string ServerName { get; set; } = string.Empty;
    public string CountryCode { get; set; } = string.Empty;
    public string CountryName { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public string Mode { get; set; } = string.Empty;
    public string Result { get; set; } = string.Empty;
    public string Error { get; set; } = string.Empty;

    public string Flag => CountryCode;

    public string DurationText
    {
        get
        {
            if (EndedAt is null)
                return "active";

            var elapsed = EndedAt.Value - StartedAt;
            return $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        }
    }
}
