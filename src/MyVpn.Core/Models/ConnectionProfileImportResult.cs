namespace MyVpn.Core.Models;

public sealed class ConnectionProfileImportResult
{
    public List<ProxyProfile> Profiles { get; } = [];
    public List<string> Errors { get; } = [];
    public List<string> Diagnostics { get; } = [];
    public string Source { get; set; } = string.Empty;
    public string DetectedFormat { get; set; } = string.Empty;
    public string ParserName { get; set; } = string.Empty;
    public string? ExceptionTrace { get; set; }
    public bool Success => Profiles.Count > 0 && Errors.Count == 0;

    public static ConnectionProfileImportResult FromProfile(ProxyProfile profile)
    {
        var result = new ConnectionProfileImportResult();
        result.Profiles.Add(profile);
        return result;
    }

    public static ConnectionProfileImportResult FromError(string error)
    {
        var result = new ConnectionProfileImportResult();
        result.Errors.Add(error);
        return result;
    }

    public void Merge(ConnectionProfileImportResult other)
    {
        Profiles.AddRange(other.Profiles);
        Errors.AddRange(other.Errors);
        Diagnostics.AddRange(other.Diagnostics);

        if (string.IsNullOrWhiteSpace(ParserName))
            ParserName = other.ParserName;
        if (string.IsNullOrWhiteSpace(DetectedFormat))
            DetectedFormat = other.DetectedFormat;
        if (string.IsNullOrWhiteSpace(Source))
            Source = other.Source;
        if (string.IsNullOrWhiteSpace(ExceptionTrace))
            ExceptionTrace = other.ExceptionTrace;
    }
}
