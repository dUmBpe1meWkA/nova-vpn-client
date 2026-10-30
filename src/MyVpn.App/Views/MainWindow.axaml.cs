using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using MyVpn.Core.Abstractions;
using MyVpn.App.ViewModels;
using MyVpn.Transport.Config;
using MyVpn.Transport.Logging;
using MyVpn.Transport.Parsers;
using MyVpn.Transport.Platform;
using MyVpn.Transport.Repositories;
using MyVpn.Transport.Runtime;
using MyVpn.Transport.Services;

namespace MyVpn.App.Views;

public partial class MainWindow : Window
{
    private bool _allowClose;
    private bool _hideToTrayEnabled;

    public MainWindowViewModel ViewModel { get; }

    public MainWindow()
    {
        InitializeComponent();

        var log = new InMemoryAppLogService();
        var configBuilder = new XrayConfigBuilder();
        var importService = new ConnectionImportService(new IConnectionProfileParser[]
        {
            new VlessUriParser(),
            new VmessUriParser(),
            new TrojanUriParser(),
            new ShadowsocksUriParser(),
            new WireGuardConfigParser(),
            new OpenVpnConfigParser(),
            new JsonConnectionProfileParser()
        });
        var repository = new JsonFileProfileRepository();
        var settingsRepository = new JsonAppSettingsRepository();
        var systemProxy = new WindowsSystemProxyService();
        var toolsService = new RuntimeToolsService();
        var bundledRuntimeInstaller = new BundledRuntimeInstaller();
        var reachabilityService = new ProfileReachabilityService();
        MainWindowViewModel? viewModel = null;
        var engine = new XrayProcessConnectionEngine(configBuilder, systemProxy, toolsService, () => viewModel?.RuntimeSettings ?? new MyVpn.Core.Models.AppSettings(), log);
        var serverGeoLocation = new LocalServerGeoLocationService();

        ViewModel = viewModel = new MainWindowViewModel(importService, repository, settingsRepository, engine, serverGeoLocation, toolsService, systemProxy, bundledRuntimeInstaller, reachabilityService, configBuilder, log, PickConnectionFileAsync, PickRuntimeToolAsync);
        DataContext = ViewModel;

        Closing += OnClosing;
        KeyDown += OnKeyDown;
        PropertyChanged += OnWindowPropertyChanged;
    }

    private async Task<string?> PickRuntimeToolAsync(string tool)
    {
        var expected = tool.ToLowerInvariant() switch
        {
            "xray" => "xray.exe",
            "sing-box" => "sing-box.exe",
            "openvpn" => "openvpn.exe",
            _ => "*.exe"
        };

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = $"Select {expected}",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Runtime executable")
                {
                    Patterns = [expected]
                },
                new FilePickerFileType("Executables")
                {
                    Patterns = ["*.exe"]
                },
                FilePickerFileTypes.All
            ]
        });

        return files.FirstOrDefault()?.Path.LocalPath;
    }

    private async Task<string?> PickConnectionFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import connection config",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Connection configs")
                {
                    Patterns = ["*.json", "*.conf", "*.ovpn", "*.txt"]
                },
                FilePickerFileTypes.All
            ]
        });

        return files.FirstOrDefault()?.Path.LocalPath;
    }

    public void AttachTrayBehavior()
    {
        _hideToTrayEnabled = true;
    }

    public void ShowFromTray()
    {
        ShowInTaskbar = true;

        if (!IsVisible)
            Show();

        WindowState = WindowState.Normal;
        Activate();
    }

    public void HideToTray()
    {
        ShowInTaskbar = false;

        if (IsVisible)
            Hide();
    }

    public void ExitApplication()
    {
        _allowClose = true;

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
            return;
        }

        Close();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;

        e.Handled = ViewModel.HandleEscapeNavigation();
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowClose || !_hideToTrayEnabled)
            return;

        e.Cancel = true;
        HideToTray();
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty &&
            _hideToTrayEnabled &&
            WindowState == WindowState.Minimized)
        {
            HideToTray();
        }
    }

}



