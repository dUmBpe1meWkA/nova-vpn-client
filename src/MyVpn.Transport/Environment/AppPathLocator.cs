using System.IO;

namespace MyVpn.Transport.Environment;

public static class AppPathLocator
{
    public static string ResolveWorkspaceRoot() => AppPaths.UserBase;

    public static string ResolveDataPath(params string[] segments)
        => Combine(AppPaths.DataDir, segments);

    public static string ResolveVendorPath(params string[] segments)
        => Combine(AppPaths.VendorDir, segments);

    private static string Combine(string basePath, params string[] segments)
    {
        var all = new string[segments.Length + 1];
        all[0] = basePath;
        for (var i = 0; i < segments.Length; i++)
            all[i + 1] = segments[i];
        return Path.Combine(all);
    }
}
