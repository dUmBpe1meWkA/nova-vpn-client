namespace MyVpn.Transport.Security;

public static class TransportSecuritySelfTest
{
    public static SecuritySelfTestResult Run()
    {
        const string secret = "novavpn-self-test-secret";
        var protectedValue = DpapiStringProtector.Protect(secret);
        var restoredValue = DpapiStringProtector.Unprotect(protectedValue);

        var protectionAvailable = OperatingSystem.IsWindows();
        var expectedProtected = !protectionAvailable || DpapiStringProtector.IsProtected(protectedValue);
        var roundTripOk = string.Equals(secret, restoredValue, StringComparison.Ordinal);

        return new SecuritySelfTestResult(
            "DPAPI string protector",
            expectedProtected && roundTripOk,
            protectionAvailable,
            protectedValue,
            restoredValue);
    }
}

public sealed record SecuritySelfTestResult(
    string Name,
    bool Passed,
    bool ProtectionAvailable,
    string ProtectedValue,
    string RestoredValue);
