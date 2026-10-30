using System;
using System.IO;
using Avalonia;
using MyVpn.App.ViewModels;

namespace MyVpn.App;

sealed class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        InstallGlobalExceptionLogging();
        if (args.Any(x => x.Equals("--import-self-test", StringComparison.OrdinalIgnoreCase) || x.Equals("--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            Environment.ExitCode = Diagnostics.ImportSelfTest.RunAsync().GetAwaiter().GetResult() ? 0 : 1;
            return;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    private static void InstallGlobalExceptionLogging()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
        {
            if (eventArgs.ExceptionObject is Exception ex)
                WriteFatalLog("unhandled", ex);
        };

        TaskScheduler.UnobservedTaskException += (_, eventArgs) =>
        {
            WriteFatalLog("unobserved-task", eventArgs.Exception);
            eventArgs.SetObserved();
        };

        AsyncDelegateCommand.UnhandledCommandException += (_, ex) =>
        {
            WriteFatalLog("command", ex);
        };

    }

    private static void WriteFatalLog(string category, Exception ex)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MyVpnClient",
                "data",
                "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "fatal.log"),
                $"[{DateTimeOffset.Now:O}] {category}{Environment.NewLine}{ex}{Environment.NewLine}");
        }
        catch
        {
        }
    }
}

