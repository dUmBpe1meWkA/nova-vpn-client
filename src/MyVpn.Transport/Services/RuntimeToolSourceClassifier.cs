using MyVpn.Transport.Environment;

namespace MyVpn.Transport.Services;

public static class RuntimeToolSourceClassifier
{
    public static RuntimeToolSourceInfo Classify(string path, string source)
    {
        if (string.IsNullOrWhiteSpace(path))
            return new RuntimeToolSourceInfo("Missing", false);

        if (source.Equals("Custom", StringComparison.OrdinalIgnoreCase))
            return new RuntimeToolSourceInfo("Custom", false);

        if (source.Equals("PATH", StringComparison.OrdinalIgnoreCase))
            return new RuntimeToolSourceInfo("PATH", false);

        var fullPath = Path.GetFullPath(path);
        if (IsUnder(fullPath, AppPaths.NovaToolsBase) || IsUnder(fullPath, AppPaths.ToolsDir))
            return new RuntimeToolSourceInfo("Bundled", true);

        if (IsUnder(fullPath, AppContext.BaseDirectory))
            return new RuntimeToolSourceInfo("App", true);

        var programFiles = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFilesX86);
        if ((!string.IsNullOrWhiteSpace(programFiles) && IsUnder(fullPath, programFiles)) ||
            (!string.IsNullOrWhiteSpace(programFilesX86) && IsUnder(fullPath, programFilesX86)))
        {
            return new RuntimeToolSourceInfo("System", true);
        }

        return new RuntimeToolSourceInfo("External", false);
    }

    public static bool IsUnder(string path, string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return false;

        var fullDirectory = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(path);
        return fullPath.StartsWith(fullDirectory, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed record RuntimeToolSourceInfo(string Label, bool IsTrusted);

