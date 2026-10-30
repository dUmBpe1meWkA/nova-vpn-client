using MyVpn.Core.Abstractions;
using MyVpn.Transport.Environment;

namespace MyVpn.Transport.Logging;

public sealed class InMemoryAppLogService : IAppLogService
{
    private readonly object _sync = new();
    private readonly List<string> _messages = new();
    private readonly string _logFilePath;

    public InMemoryAppLogService()
    {
        AppPaths.EnsureCreated();
        _logFilePath = AppPaths.AppLogPath;
        Directory.CreateDirectory(Path.GetDirectoryName(_logFilePath)!);
    }

    public event EventHandler<string>? MessageLogged;

    public void Write(string category, string message)
    {
        var safeMessage = SensitiveLogRedactor.Redact(message);
        var line = $"[{DateTime.Now:HH:mm:ss}] [{category}] {safeMessage}";
        lock (_sync)
        {
            _messages.Add(line);
            if (_messages.Count > 1000)
                _messages.RemoveRange(0, _messages.Count - 1000);
        }

        File.AppendAllText(_logFilePath, line + System.Environment.NewLine);
        MessageLogged?.Invoke(this, line);
    }

    public IReadOnlyList<string> GetRecent(int maxCount = 500)
    {
        lock (_sync)
        {
            return _messages.TakeLast(maxCount).ToArray();
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _messages.Clear();
        }

        File.WriteAllText(_logFilePath, string.Empty);
        MessageLogged?.Invoke(this, string.Empty);
    }
}

