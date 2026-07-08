namespace MyVpn.Core.Models;

public sealed class ConnectionStartResult
{
    public bool Success { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public string ExceptionText { get; init; } = string.Empty;
    public IReadOnlyList<string> Logs { get; init; } = [];

    public static ConnectionStartResult Ok(IReadOnlyList<string>? logs = null) => new()
    {
        Success = true,
        Logs = logs ?? []
    };

    public static ConnectionStartResult Fail(string errorMessage, Exception? exception = null, IReadOnlyList<string>? logs = null) => new()
    {
        Success = false,
        ErrorMessage = errorMessage,
        ExceptionText = exception?.ToString() ?? string.Empty,
        Logs = logs ?? []
    };
}
