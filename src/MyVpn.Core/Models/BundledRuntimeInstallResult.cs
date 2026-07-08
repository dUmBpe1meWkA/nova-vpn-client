namespace MyVpn.Core.Models;

public sealed class BundledRuntimeInstallResult
{
    public bool SettingsChanged { get; set; }
    public List<string> Messages { get; } = [];
}
