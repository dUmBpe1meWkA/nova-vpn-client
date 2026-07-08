namespace MyVpn.Core.Models;

public sealed class SubscriptionInfo
{
    public string PlanName { get; set; } = "NovaVPN Premium";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset ExpiresAt { get; set; } = DateTimeOffset.Now.AddMonths(1);
    public double TrafficUsedGb { get; set; } = 0;
    public double TrafficLimitGb { get; set; } = 400;
}
