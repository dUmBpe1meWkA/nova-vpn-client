using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using MyVpn.App.Services;
using MyVpn.App.Views;

namespace MyVpn.App;

public partial class App : Application
{
    private AppTrayController? _trayController;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try
            {
                var mainWindow = new MainWindow();
                desktop.MainWindow = mainWindow;
                _trayController = new AppTrayController(this, mainWindow);
                desktop.Exit += (_, _) =>
                {
                    _trayController?.Dispose();
                    _trayController = null;
                };
            }
            catch (Exception ex)
            {
                var logPath = Path.Combine(Path.GetTempPath(), "MyVpnClient-startup-error.log");
                File.WriteAllText(logPath, ex.ToString());

                desktop.MainWindow = new Window
                {
                    Title = "NovaVPN startup error",
                    Width = 1100,
                    Height = 700,
                    Content = new Grid
                    {
                        Margin = new Thickness(16),
                        Children =
                        {
                            new TextBox
                            {
                                Text = ex.ToString(),
                                IsReadOnly = true,
                                TextWrapping = TextWrapping.Wrap,
                                AcceptsReturn = true,
                                HorizontalAlignment = HorizontalAlignment.Stretch,
                                VerticalAlignment = VerticalAlignment.Stretch
                            }
                        }
                    }
                };
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
