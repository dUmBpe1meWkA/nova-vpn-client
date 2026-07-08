namespace MyVpn.Core.Models;

public sealed class TunAvailabilityStatus
{
    public bool IsWindows { get; set; }
    public bool IsAdministrator { get; set; }
    public bool HasTunRuntime { get; set; }
    public string RuntimePath { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public bool IsAvailable => IsWindows && IsAdministrator && HasTunRuntime && string.IsNullOrWhiteSpace(ErrorMessage);
    public string DisplayStatus => IsAvailable ? "Available" : "Unavailable";
    public string AdminLine => IsAdministrator ? "Yes" : "No";
}
