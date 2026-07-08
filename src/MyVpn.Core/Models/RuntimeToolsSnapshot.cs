namespace MyVpn.Core.Models;

public sealed class RuntimeToolsSnapshot
{
    public RuntimeToolStatus Xray { get; set; } = new() { ToolName = "Xray" };
    public RuntimeToolStatus SingBox { get; set; } = new() { ToolName = "sing-box" };
    public RuntimeToolStatus OpenVpn { get; set; } = new() { ToolName = "OpenVPN" };
    public TunAvailabilityStatus Tun { get; set; } = new();
}
