namespace MyVpn.Core.Models;

public sealed class RuntimeToolStatus
{
    public string ToolName { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public bool IsFound { get; set; }
    public bool IsExecutable { get; set; }
    public string Version { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public bool RequiresAdmin { get; set; }
    public string SourceLabel { get; set; } = "Unknown";
    public bool IsTrustedSource { get; set; }
    public bool IsAvailable => IsFound && IsExecutable && string.IsNullOrWhiteSpace(ErrorMessage);
    public string DisplayStatus => IsAvailable
        ? $"Found ({SourceLabel})"
        : IsFound
            ? $"Invalid ({SourceLabel})"
            : "Missing";
}
