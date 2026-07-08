using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using MyVpn.App.ViewModels;
using MyVpn.App.Views;

namespace MyVpn.App.Services;

public sealed class AppTrayController : IDisposable
{
    private readonly Application _application;
    private readonly MainWindow _window;
    private readonly TrayIcon _trayIcon;
    private readonly NativeMenuItem _statusItem;
    private readonly NativeMenuItem _profileItem;
    private readonly NativeMenuItem _connectItem;
    private readonly NativeMenuItem _disconnectItem;
    private readonly NativeMenuItem _showHideItem;

    public AppTrayController(Application application, MainWindow window)
    {
        _application = application;
        _window = window;

        _statusItem = new NativeMenuItem { Header = "Status: Disconnected" };
        _profileItem = new NativeMenuItem { Header = "Profile: --" };
        _connectItem = new NativeMenuItem { Header = "Connect" };
        _disconnectItem = new NativeMenuItem { Header = "Disconnect" };
        _showHideItem = new NativeMenuItem { Header = "Open" };
        var exitItem = new NativeMenuItem { Header = "Exit" };

        _showHideItem.Click += (_, _) => ToggleWindowVisibility();
        _connectItem.Click += (_, _) => ExecuteIfPossible(_window.ViewModel.ConnectCommand);
        _disconnectItem.Click += (_, _) => ExecuteIfPossible(_window.ViewModel.DisconnectCommand);
        exitItem.Click += (_, _) => _window.ExitApplication();

        var menu = new NativeMenu();
        menu.Add(_showHideItem);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(_statusItem);
        menu.Add(_profileItem);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(_connectItem);
        menu.Add(_disconnectItem);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(exitItem);

        _trayIcon = new TrayIcon
        {
            Icon = LoadStateIcon("disconnected"),
            ToolTipText = "NovaVPN - Disconnected",
            Menu = menu,
            IsVisible = true
        };
        _trayIcon.Clicked += (_, _) => ToggleWindowVisibility();

        var icons = new TrayIcons();
        icons.Add(_trayIcon);
        TrayIcon.SetIcons(_application, icons);

        _window.AttachTrayBehavior();
        _window.ViewModel.PropertyChanged += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.PropertyName) ||
                e.PropertyName == nameof(MainWindowViewModel.ConnectionStateText) ||
                e.PropertyName == nameof(MainWindowViewModel.ProfileName) ||
                e.PropertyName == nameof(MainWindowViewModel.StatusText))
            {
                UpdateFromViewModel();
            }
        };

        UpdateFromViewModel();
    }

    public void Dispose()
    {
        _trayIcon.Dispose();
        TrayIcon.SetIcons(_application, new TrayIcons());
    }

    private void UpdateFromViewModel()
    {
        var vm = _window.ViewModel;
        var state = vm.ConnectionStateText;
        _trayIcon.ToolTipText = $"NovaVPN - {state}";
        _trayIcon.Icon = state switch
        {
            "Connected" => LoadStateIcon("connected"),
            "Connecting" or "Disconnecting" => LoadStateIcon("connecting"),
            "Error" => LoadStateIcon("error"),
            _ => LoadStateIcon("disconnected")
        };
        _statusItem.Header = $"Status: {state}";
        _profileItem.Header = $"Profile: {vm.ProfileName}";
        _connectItem.IsEnabled = vm.ConnectCommand.CanExecute(null);
        _disconnectItem.IsEnabled = vm.DisconnectCommand.CanExecute(null);
        _showHideItem.Header = _window.IsVisible ? "Hide" : "Open";
    }

    private void ToggleWindowVisibility()
    {
        if (_window.IsVisible)
            _window.HideToTray();
        else
            _window.ShowFromTray();

        UpdateFromViewModel();
    }

    private static void ExecuteIfPossible(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null))
            command.Execute(null);
    }

    private static WindowIcon LoadStateIcon(string state)
    {
        var baseDir = AppContext.BaseDirectory;
        var path = Path.Combine(baseDir, "Assets", "Tray", $"{state}.ico");
        if (File.Exists(path))
        {
            using var fileStream = File.OpenRead(path);
            return new WindowIcon(fileStream);
        }

        using var stream = AssetLoader.Open(new Uri("avares://MyVpn.App/Assets/app.ico"));
        return new WindowIcon(stream);
    }
}
