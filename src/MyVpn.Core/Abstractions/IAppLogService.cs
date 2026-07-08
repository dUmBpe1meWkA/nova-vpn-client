namespace MyVpn.Core.Abstractions;

public interface IAppLogService
{
    event EventHandler<string>? MessageLogged;
    void Write(string category, string message);
    IReadOnlyList<string> GetRecent(int maxCount = 500);
    void Clear();
}
