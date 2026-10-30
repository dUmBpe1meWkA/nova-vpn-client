using Avalonia.Threading;
using MyVpn.Core.Abstractions;
using MyVpn.Core.Models;
using MyVpn.Transport.Config;
using MyVpn.Transport.Environment;
using MyVpn.Transport.Logging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace MyVpn.App.ViewModels;

public sealed class MainWindowViewModel : ViewModelBase
{
    private readonly IConnectionImportService _importService;
    private readonly IProfileRepository _repository;
    private readonly IAppSettingsRepository _settingsRepository;
    private readonly IConnectionEngine _engine;
    private readonly IServerGeoLocationService _serverGeoLocation;
    private readonly ICoreToolsService _toolsService;
    private readonly ISystemProxyService _systemProxyService;
    private readonly IBundledRuntimeInstaller _bundledRuntimeInstaller;
    private readonly IProfileReachabilityService _reachabilityService;
    private readonly XrayConfigBuilder _configBuilder;
    private readonly IAppLogService _log;
    private readonly Func<Task<string?>> _pickConnectionFileAsync;
    private readonly Func<string, Task<string?>> _pickRuntimeToolAsync;
    private readonly List<ServerListItemViewModel> _allServers = [];
    private readonly DispatcherTimer _uptimeTimer;
    private readonly string _historyPath = Path.Combine(AppPaths.StateDir, "connection-history.json");

    private AppSettings _settings = new();
    private RuntimeToolsSnapshot _toolsSnapshot = new();
    private string _selectedPage = "Home";
    private string _rawLink = string.Empty;
    private string _manualConnectionName = string.Empty;
    private ProtocolType _manualProtocolType = ProtocolType.Vless;
    private string _manualHost = string.Empty;
    private string _manualPort = "443";
    private string _manualUsername = string.Empty;
    private string _manualPassword = string.Empty;
    private string _manualUuid = string.Empty;
    private string _manualSni = string.Empty;
    private string _manualTransport = "tcp";
    private string _manualSecurity = "none";
    private string _manualCountryCode = string.Empty;
    private string _manualCity = string.Empty;
    private string _searchText = string.Empty;
    private string _statusText = "Loading";
    private string _connectionStateText = "Disconnected";
    private string _generatedConfig = string.Empty;
    private string _logText = string.Empty;
    private string _ipAddressLine = "--";
    private string _filterMode = "All";
    private bool _isFilterPanelOpen;
    private bool _isNotificationsOpen;
    private bool _isRuntimeExpanded;
    private bool _isConfigExpanded;
    private bool _isLogExpanded;
    private bool _isPinging;
    private bool _suppressServerSelectionNavigation;
    private DateTimeOffset? _connectedAt;
    private ConnectionHistoryItem? _activeHistoryItem;
    private ProxyProfile? _currentProfile;
    private ServerListItemViewModel? _selectedServer;

    public MainWindowViewModel(
        IConnectionImportService importService,
        IProfileRepository repository,
        IAppSettingsRepository settingsRepository,
        IConnectionEngine engine,
        IServerGeoLocationService serverGeoLocation,
        ICoreToolsService toolsService,
        ISystemProxyService systemProxyService,
        IBundledRuntimeInstaller bundledRuntimeInstaller,
        IProfileReachabilityService reachabilityService,
        XrayConfigBuilder configBuilder,
        IAppLogService log,
        Func<Task<string?>> pickConnectionFileAsync,
        Func<string, Task<string?>> pickRuntimeToolAsync)
    {
        _importService = importService;
        _repository = repository;
        _settingsRepository = settingsRepository;
        _engine = engine;
        _serverGeoLocation = serverGeoLocation;
        _toolsService = toolsService;
        _systemProxyService = systemProxyService;
        _bundledRuntimeInstaller = bundledRuntimeInstaller;
        _reachabilityService = reachabilityService;
        _configBuilder = configBuilder;
        _log = log;
        _pickConnectionFileAsync = pickConnectionFileAsync;
        _pickRuntimeToolAsync = pickRuntimeToolAsync;

        _engine.StateChanged += OnEngineStateChanged;
        _log.MessageLogged += OnMessageLogged;

        _uptimeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _uptimeTimer.Tick += (_, _) => RaisePropertyChanged(nameof(RuntimeLine));

        SelectPageCommand = new DelegateCommand(p => SelectPage(p?.ToString() ?? "Home"));
        OpenSettingsCommand = new DelegateCommand(() => SelectPage("Settings"));
        ImportCommand = new AsyncDelegateCommand(ImportAsync);
        ImportManualConnectionCommand = new AsyncDelegateCommand(ImportManualConnectionAsync);
        ImportFileCommand = new AsyncDelegateCommand(ImportFileAsync);
        ReloadProfilesCommand = new AsyncDelegateCommand(LoadSavedAsync);
        DeleteSelectedProfileCommand = new AsyncDelegateCommand(DeleteSelectedProfileAsync, CanDeleteSelectedProfile);
        ToggleFavoriteCommand = new DelegateCommand(p => ToggleFavorite(p as ServerListItemViewModel));
        ConnectCommand = new AsyncDelegateCommand(ConnectAsync, CanConnect);
        DisconnectCommand = new AsyncDelegateCommand(DisconnectAsync, CanDisconnect);
        PowerToggleCommand = new AsyncDelegateCommand(PowerToggleAsync, CanPowerToggle);
        RunPingTestCommand = new AsyncDelegateCommand(PingSelectedAsync, CanPingSelected);
        PingAllCommand = new AsyncDelegateCommand(PingVisibleServersAsync, () => !IsBusy);
        ChangeConnectionModeCommand = new DelegateCommand(p => _ = ChangeConnectionModeAsync(p?.ToString() ?? "Proxy"));
        ToggleAdBlockCommand = new DelegateCommand(() => _ = ToggleAdBlockAsync());
        OpenManageSubscriptionCommand = new DelegateCommand(OpenManageSubscription);
        ToggleFilterPanelCommand = new DelegateCommand(() => IsFilterPanelOpen = !IsFilterPanelOpen);
        SetFilterCommand = new DelegateCommand(p => SetFilter(p?.ToString() ?? "All"));
        ToggleNotificationsCommand = new DelegateCommand(() => IsNotificationsOpen = !IsNotificationsOpen);
        ResetSettingsCommand = new AsyncDelegateCommand(ResetSettingsAsync);
        ClearLogCommand = new DelegateCommand(ClearLog);
        ValidateRuntimeToolsCommand = new AsyncDelegateCommand(() => RefreshRuntimeToolsAsync(showStatus: true));
        SelectXrayCommand = new AsyncDelegateCommand(() => SelectRuntimeToolAsync("xray"));
        SelectSingBoxCommand = new AsyncDelegateCommand(() => SelectRuntimeToolAsync("sing-box"));
        SelectOpenVpnCommand = new AsyncDelegateCommand(() => SelectRuntimeToolAsync("openvpn"));
        UseBundledXrayCommand = new AsyncDelegateCommand(() => UseBundledRuntimeAsync("xray"));
        UseBundledSingBoxCommand = new AsyncDelegateCommand(() => UseBundledRuntimeAsync("sing-box"));

        HydrateRuntimeInfo();
        _ = InitializeAsync();
    }

    public ObservableCollection<ServerListItemViewModel> ServerItems { get; } = [];
    public ObservableCollection<ConnectionHistoryItem> HistoryItems { get; } = [];
    public IReadOnlyList<string> Pages { get; } = ["Home", "Servers", "Favorites", "History", "Speed Test", "Add Connection", "Settings"];
    public IReadOnlyList<ProtocolType> ProtocolTypes { get; } =
        [ProtocolType.Vless, ProtocolType.Vmess, ProtocolType.Trojan, ProtocolType.Shadowsocks];

    public ICommand SelectPageCommand { get; }
    public ICommand OpenSettingsCommand { get; }
    public ICommand ImportCommand { get; }
    public ICommand ImportManualConnectionCommand { get; }
    public ICommand ImportFileCommand { get; }
    public ICommand ReloadProfilesCommand { get; }
    public ICommand DeleteSelectedProfileCommand { get; }
    public ICommand ToggleFavoriteCommand { get; }
    public ICommand ConnectCommand { get; }
    public ICommand DisconnectCommand { get; }
    public ICommand PowerToggleCommand { get; }
    public ICommand RunPingTestCommand { get; }
    public ICommand PingAllCommand { get; }
    public ICommand ChangeConnectionModeCommand { get; }
    public ICommand ToggleAdBlockCommand { get; }
    public ICommand OpenManageSubscriptionCommand { get; }
    public ICommand ToggleFilterPanelCommand { get; }
    public ICommand SetFilterCommand { get; }
    public ICommand ToggleNotificationsCommand { get; }
    public ICommand ResetSettingsCommand { get; }
    public ICommand ClearLogCommand { get; }
    public ICommand ValidateRuntimeToolsCommand { get; }
    public ICommand SelectXrayCommand { get; }
    public ICommand SelectSingBoxCommand { get; }
    public ICommand SelectOpenVpnCommand { get; }
    public ICommand UseBundledXrayCommand { get; }
    public ICommand UseBundledSingBoxCommand { get; }

    public AppSettings RuntimeSettings => _settings;

    public string SelectedPage
    {
        get => _selectedPage;
        set
        {
            if (!SetProperty(ref _selectedPage, value))
                return;

            RaisePageProperties();
            ApplyServerFilter();
        }
    }

    public ServerListItemViewModel? SelectedServer
    {
        get => _selectedServer;
        set
        {
            if (!SetProperty(ref _selectedServer, value))
                return;

            _currentProfile = value?.Profile;
            if (_currentProfile is not null)
            {
                RawLink = _currentProfile.RawLink;
                _ = _repository.SetActiveAsync(_currentProfile.Id);
                if (_currentProfile.ProtocolType == ProtocolType.Custom)
                    RefreshUnsupportedConfigPreview(_currentProfile);
                else
                    BuildConfig();
                StatusText = $"{value!.Title} selected";

                if (!_suppressServerSelectionNavigation && !IsHomePage)
                    SelectedPage = "Home";
            }

            RefreshProfileBindings();
        }
    }

    public string RawLink
    {
        get => _rawLink;
        set => SetProperty(ref _rawLink, value);
    }

    public string ManualConnectionName
    {
        get => _manualConnectionName;
        set => SetProperty(ref _manualConnectionName, value);
    }

    public ProtocolType ManualProtocolType
    {
        get => _manualProtocolType;
        set => SetProperty(ref _manualProtocolType, value);
    }

    public string ManualHost
    {
        get => _manualHost;
        set => SetProperty(ref _manualHost, value);
    }

    public string ManualPort
    {
        get => _manualPort;
        set => SetProperty(ref _manualPort, value);
    }

    public string ManualUsername
    {
        get => _manualUsername;
        set => SetProperty(ref _manualUsername, value);
    }

    public string ManualPassword
    {
        get => _manualPassword;
        set => SetProperty(ref _manualPassword, value);
    }

    public string ManualUuid
    {
        get => _manualUuid;
        set => SetProperty(ref _manualUuid, value);
    }

    public string ManualSni
    {
        get => _manualSni;
        set => SetProperty(ref _manualSni, value);
    }

    public string ManualTransport
    {
        get => _manualTransport;
        set => SetProperty(ref _manualTransport, value);
    }

    public string ManualSecurity
    {
        get => _manualSecurity;
        set => SetProperty(ref _manualSecurity, value);
    }

    public string ManualCountryCode
    {
        get => _manualCountryCode;
        set => SetProperty(ref _manualCountryCode, value);
    }

    public string ManualCity
    {
        get => _manualCity;
        set => SetProperty(ref _manualCity, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
                ApplyServerFilter();
        }
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public string ConnectionStateText
    {
        get => _connectionStateText;
        set
        {
            if (!SetProperty(ref _connectionStateText, value))
                return;

            RaisePropertyChanged(nameof(IsBusy));
            RaisePropertyChanged(nameof(CentralStatusTitle));
            RaisePropertyChanged(nameof(CentralStatusSubtitle));
            RaisePropertyChanged(nameof(SystemProtectionTitle));
            RaisePropertyChanged(nameof(SystemProtectionSubtitle));
            RaisePropertyChanged(nameof(StatusChipLine));
            RaiseCommandStates();
        }
    }

    public string GeneratedConfig
    {
        get => _generatedConfig;
        set
        {
            if (SetProperty(ref _generatedConfig, value))
            {
                RaisePropertyChanged(nameof(ConfigLine));
                RaisePropertyChanged(nameof(ConfigValidationLine));
            }
        }
    }

    public string LogText
    {
        get => _logText;
        set
        {
            if (SetProperty(ref _logText, value))
                RaisePropertyChanged(nameof(LogsLine));
        }
    }

    public string IpAddressLine
    {
        get => _ipAddressLine;
        set => SetProperty(ref _ipAddressLine, value);
    }

    public bool IsFilterPanelOpen
    {
        get => _isFilterPanelOpen;
        set => SetProperty(ref _isFilterPanelOpen, value);
    }

    public bool IsNotificationsOpen
    {
        get => _isNotificationsOpen;
        set => SetProperty(ref _isNotificationsOpen, value);
    }

    public bool IsRuntimeExpanded
    {
        get => _isRuntimeExpanded;
        set => SetProperty(ref _isRuntimeExpanded, value);
    }

    public bool IsConfigExpanded
    {
        get => _isConfigExpanded;
        set => SetProperty(ref _isConfigExpanded, value);
    }

    public bool IsLogExpanded
    {
        get => _isLogExpanded;
        set => SetProperty(ref _isLogExpanded, value);
    }

    public bool IsBusy => _engine.State is ConnectionState.Connecting or ConnectionState.Disconnecting || _isPinging;
    public bool IsHomePage => SelectedPage == "Home";
    public bool IsServersPage => SelectedPage == "Servers";
    public bool IsFavoritesPage => SelectedPage == "Favorites";
    public bool IsHistoryPage => SelectedPage == "History";
    public bool IsSpeedTestPage => SelectedPage == "Speed Test";
    public bool IsAddConnectionPage => SelectedPage == "Add Connection";
    public bool IsSettingsPage => SelectedPage == "Settings";
    public bool IsNotHomePage => !IsHomePage;
    public bool HasHistoryItems => HistoryItems.Count > 0;
    public bool IsHistoryEmpty => HistoryItems.Count == 0;
    public bool HasServerItems => ServerItems.Count > 0;
    public bool IsServerListEmpty => ServerItems.Count == 0;

    public bool IsProxyMode => _settings.ConnectionMode == ConnectionMode.Proxy;
    public bool IsTunMode => _settings.ConnectionMode == ConnectionMode.Tun;
    public ConnectionMode SelectedConnectionMode => _settings.ConnectionMode;
    public bool IsAdBlockEnabled => _settings.AdBlockMode != AdBlockMode.Off;
    public bool AutoStart => _settings.AutoStart;
    public bool AutoConnect => _settings.AutoConnect;

    public string SubscriptionName => _settings.Subscription.PlanName;
    public string SubscriptionStatus => _settings.Subscription.IsActive && _settings.Subscription.ExpiresAt >= DateTimeOffset.Now ? "Active" : "Expired";
    public string SubscriptionExpiry => $"Expires on {_settings.Subscription.ExpiresAt:dd MMM yyyy}";
    public string TrafficText => $"{_settings.Subscription.TrafficUsedGb:0.0} GB / {_settings.Subscription.TrafficLimitGb:0.##} GB";
    public double TrafficProgress => _settings.Subscription.TrafficLimitGb <= 0 ? 0 : Math.Clamp(_settings.Subscription.TrafficUsedGb / _settings.Subscription.TrafficLimitGb, 0, 1);
    public string TrafficPercentText => $"{TrafficProgress:P0}";
    public string SubscriptionHelp => string.IsNullOrWhiteSpace(_settings.ManageSubscriptionUrl)
        ? "Subscription management link is not configured."
        : $"Manage subscription: {DisplaySubscriptionUrl(_settings.ManageSubscriptionUrl)}";

    public string SelectedServerTitle => SelectedServer?.Title ?? "No server selected";
    public string ProfileName => _currentProfile?.Name ?? "No profile";
    public string SelectedServerSubtitle => SelectedServer?.ProtocolText ?? "No protocol selected";
    public string SelectedServerFlag => SelectedServer?.Flag ?? string.Empty;
    public string SelectedServerLatency => SelectedServer?.LatencyText ?? "n/a";
    public int SelectedServerLatencyMs => SelectedServer?.LatencyMs ?? 0;
    public string SelectedServerSignalBars => SelectedServerLatencyMs switch
    {
        <= 0 => "no signal",
        < 80 => "excellent",
        < 150 => "good",
        < 260 => "fair",
        _ => "weak"
    };

    public string ConfigPath => !string.IsNullOrWhiteSpace(_settings.ConfigPath)
        ? _settings.ConfigPath
        : string.IsNullOrWhiteSpace(_engine.RuntimeInfo.LastConfigPath)
            ? AppPaths.LastConfigPath
            : _engine.RuntimeInfo.LastConfigPath;

    public string ConfigLine
    {
        get
        {
            if (_currentProfile?.ProtocolType == ProtocolType.WireGuard)
                return string.IsNullOrWhiteSpace(_currentProfile.RawConfig) ? "Missing" : "Loaded";

            if (!File.Exists(ConfigPath))
                return "Missing";

            if (string.IsNullOrWhiteSpace(GeneratedConfig))
                return "Loaded";

            try
            {
                JsonDocument.Parse(GeneratedConfig);
                return "Loaded";
            }
            catch
            {
                return "Invalid";
            }
        }
    }

    public string ConfigValidationLine => _currentProfile?.ProtocolType == ProtocolType.WireGuard
        ? $"{ConfigLine}: imported WireGuard config"
        : File.Exists(ConfigPath) ? $"{ConfigLine}: {ConfigPath}" : $"Missing: {ConfigPath}";
    public string RuntimeLine => _connectedAt is null || _engine.State != ConnectionState.Connected
        ? "00:00:00"
        : $"{(int)(DateTimeOffset.Now - _connectedAt.Value).TotalHours:00}:{(DateTimeOffset.Now - _connectedAt.Value).Minutes:00}:{(DateTimeOffset.Now - _connectedAt.Value).Seconds:00}";

    public string ProxyModeLine => _engine.RuntimeInfo.IsSystemProxyEnabled
        ? $"Windows proxy 127.0.0.1:{_engine.RuntimeInfo.HttpProxyPort}"
        : "Windows proxy off";

    public string RuntimeEndpointsLine => $"HTTP 127.0.0.1:{_engine.RuntimeInfo.HttpProxyPort} / SOCKS 127.0.0.1:{_engine.RuntimeInfo.SocksProxyPort}";
    public string RuntimeError => string.IsNullOrWhiteSpace(_engine.RuntimeInfo.LastError) ? "--" : _engine.RuntimeInfo.LastError;
    public string LogsLine => string.IsNullOrWhiteSpace(LogText) ? "No recent logs" : $"{_log.GetRecent(800).Count} entries";
    public string AdBlockLine => IsAdBlockEnabled ? _settings.AdBlockMode.ToString() : "Disabled";
    public string ProtocolLine => _currentProfile is null ? "--" : ProtocolDisplayName(_currentProfile.ProtocolType);
    public string StatusChipLine => ConnectionStateText;
    public string ModeLabel => _settings.ConnectionMode.ToString();
    public string FilterMode => _filterMode;
    public string ManageSubscriptionUrl => _settings.ManageSubscriptionUrl;
    public string ThemeLine => $"{_settings.Theme} / {_settings.AccentColor}";
    public string NotificationSummary => _log.GetRecent(3).Count == 0 ? "No notifications" : string.Join(Environment.NewLine, _log.GetRecent(3));
    public string XrayPath => DisplayToolPath(_toolsSnapshot.Xray.Path, _settings.XrayPath);
    public string XrayStatus => _toolsSnapshot.Xray.DisplayStatus;
    public string XrayVersion => ToolVersionLine(_toolsSnapshot.Xray);
    public string XrayError => _toolsSnapshot.Xray.ErrorMessage;
    public string XrayTrustWarning => ToolTrustWarning(_toolsSnapshot.Xray);
    public string OpenVpnPath => DisplayToolPath(_toolsSnapshot.OpenVpn.Path, _settings.OpenVpnPath);
    public string OpenVpnStatus => _toolsSnapshot.OpenVpn.DisplayStatus;
    public string OpenVpnVersion => ToolVersionLine(_toolsSnapshot.OpenVpn);
    public string OpenVpnError => _toolsSnapshot.OpenVpn.ErrorMessage;
    public string OpenVpnTrustWarning => ToolTrustWarning(_toolsSnapshot.OpenVpn);
    public string SingBoxPath => DisplayToolPath(_toolsSnapshot.SingBox.Path, _settings.SingBoxPath);
    public string SingBoxStatus => _toolsSnapshot.SingBox.DisplayStatus;
    public string SingBoxVersion => ToolVersionLine(_toolsSnapshot.SingBox);
    public string SingBoxError => _toolsSnapshot.SingBox.ErrorMessage;
    public string SingBoxTrustWarning => ToolTrustWarning(_toolsSnapshot.SingBox);
    public string RuntimeTrustWarningSummary => RuntimeTrustWarnings().FirstOrDefault() ?? string.Empty;
    public string TunStatus => _toolsSnapshot.Tun.DisplayStatus;
    public string TunAdminLine => _toolsSnapshot.Tun.AdminLine;
    public string TunRuntimeLine => string.IsNullOrWhiteSpace(_toolsSnapshot.Tun.RuntimePath) ? "Missing" : _toolsSnapshot.Tun.RuntimePath;
    public string TunError => _toolsSnapshot.Tun.ErrorMessage;
    public string RuntimePath => AppPaths.StateDir;
    public string LogsPath => AppPaths.LogsDir;

    public string SystemProtectionTitle => _engine.State == ConnectionState.Connected ? "System Protected" : "Protection Off";
    public string SystemProtectionSubtitle => _engine.State == ConnectionState.Connected ? "Your connection is safe" : "Connect to protect traffic";
    public string CentralStatusTitle => _engine.State switch
    {
        ConnectionState.Connected => "Connected",
        ConnectionState.Connecting => "Connecting",
        ConnectionState.Disconnecting => "Disconnecting",
        ConnectionState.Error => "Connection error",
        _ => "Disconnected"
    };

    public string CentralStatusSubtitle => _engine.State switch
    {
        ConnectionState.Connected => $"Connected through {SelectedServerTitle}",
        ConnectionState.Connecting => "Starting secure proxy",
        ConnectionState.Disconnecting => "Stopping connection",
        ConnectionState.Error => RuntimeError,
        _ => "Click the button to connect"
    };

    private async Task InitializeAsync()
    {
        await RestoreProxySnapshotIfNeededAsync();
        _settings = await _settingsRepository.LoadAsync();
        if (_settings.Subscription.ExpiresAt == default)
            _settings.Subscription.ExpiresAt = DateTimeOffset.Now.AddMonths(1);

        var brandingUpdated = NormalizeLegacyBranding();
        var installResult = await _bundledRuntimeInstaller.EnsureBundledRuntimesInstalledAsync(_settings);
        foreach (var message in installResult.Messages)
            WriteLog("tools", message);

        if (installResult.SettingsChanged)
            brandingUpdated = true;

        if (_settings.ConnectionMode == ConnectionMode.Tun && !CanUseTunMode())
        {
            _settings.ConnectionMode = ConnectionMode.Proxy;
            brandingUpdated = true;
            WriteLog("tun.warn", $"{TunUnavailableMessage()} Stored mode reverted to Proxy.");
        }

        if (brandingUpdated)
            await SaveSettingsAsync();

        await RefreshRuntimeToolsAsync(showStatus: false);
        LoadHistory();
        await LoadSavedAsync();
        ApplySettingsBindings();
        StatusText = "Ready";
    }

    public bool HandleEscapeNavigation()
    {
        if (IsNotificationsOpen)
        {
            IsNotificationsOpen = false;
            return true;
        }

        if (IsFilterPanelOpen)
        {
            IsFilterPanelOpen = false;
            return true;
        }

        if (IsRuntimeExpanded)
        {
            IsRuntimeExpanded = false;
            return true;
        }

        if (IsConfigExpanded)
        {
            IsConfigExpanded = false;
            return true;
        }

        if (IsLogExpanded)
        {
            IsLogExpanded = false;
            return true;
        }

        if (!IsHomePage)
        {
            SelectedPage = "Home";
            StatusText = "Home opened";
            return true;
        }

        return false;
    }

    private void SelectPage(string page)
    {
        if (!Pages.Contains(page))
            page = "Home";

        SelectedPage = page;
        StatusText = $"{page} opened";
    }

    private async Task RestoreProxySnapshotIfNeededAsync()
    {
        try
        {
            if (await _systemProxyService.RestoreSavedProxyAsync())
            {
                StatusText = "Windows proxy restored";
                WriteLog("proxy", "restored proxy settings left by a previous NovaVPN session");
            }
        }
        catch (Exception ex)
        {
            WriteLog("proxy.err", $"startup restore failed: {ex.Message}");
        }
    }

    private async Task ImportAsync()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(RawLink))
            {
                WriteLog("import", "empty input");
                StatusText = "Paste a connection link, key, or config first";
                return;
            }

            var result = await _importService.ImportFromTextAsync(RawLink.Trim());
            await SaveImportedProfilesAsync(result, "paste");
        }
        catch (Exception ex)
        {
            StatusText = $"Import failed: {ex.Message}";
            WriteLog("import.err", ex.Message);
            WriteLog("import.trace", ex.ToString());
        }
    }

    private async Task ImportManualConnectionAsync()
    {
        if (!int.TryParse(ManualPort, out var port))
        {
            StatusText = "Manual import failed";
            WriteLog("import.err", "Port must be a number.");
            return;
        }

        var input = new ManualConnectionInput
        {
            DisplayName = ManualConnectionName,
            ProtocolType = ManualProtocolType,
            Host = ManualHost,
            Port = port,
            Username = ManualUsername,
            Password = ManualPassword,
            Uuid = ManualUuid,
            Sni = ManualSni,
            Transport = ManualTransport,
            Security = ManualSecurity,
            CountryCode = ManualCountryCode,
            City = ManualCity
        };

        try
        {
            var result = await _importService.ImportFromManualInputAsync(input);
            var saved = await SaveImportedProfilesAsync(result, "manual");
            if (saved > 0)
                ClearManualConnectionForm();
        }
        catch (Exception ex)
        {
            StatusText = $"Manual import failed: {ex.Message}";
            WriteLog("import.err", ex.Message);
            WriteLog("import.trace", ex.ToString());
        }
    }

    private async Task ImportFileAsync()
    {
        var filePath = await _pickConnectionFileAsync();
        if (string.IsNullOrWhiteSpace(filePath))
        {
            StatusText = "File import cancelled";
            return;
        }

        try
        {
            var result = await _importService.ImportFromFileAsync(filePath);
            await SaveImportedProfilesAsync(result, $"file {Path.GetFileName(filePath)}");
        }
        catch (Exception ex)
        {
            StatusText = $"File import failed: {ex.Message}";
            WriteLog("import.err", ex.Message);
            WriteLog("import.trace", ex.ToString());
        }
    }

    private async Task<int> SaveImportedProfilesAsync(ConnectionProfileImportResult result, string source)
    {
        foreach (var diagnostic in result.Diagnostics)
            WriteLog("import.diag", diagnostic);

        if (!string.IsNullOrWhiteSpace(result.ExceptionTrace))
            WriteLog("import.trace", result.ExceptionTrace);

        foreach (var error in result.Errors)
            WriteLog("import.err", error);

        if (result.Profiles.Count == 0)
        {
            StatusText = result.Errors.Count == 0 ? "Import failed" : result.Errors[0];
            return 0;
        }

        WriteLog("import.diag", $"repository profilesDir={AppPaths.ProfilesDir}");

        ProxyProfile? lastProfile = null;
        foreach (var profile in result.Profiles)
        {
            try
            {
                var enriched = await EnrichProfileLocationAsync(profile);
                await _repository.SaveAsync(enriched);
                lastProfile = enriched;
                WriteLog("import", $"{ProtocolDisplayName(enriched.ProtocolType)} profile saved from {source}: {enriched.EffectiveName} ({enriched.Address}:{enriched.Port})");
                WriteLog("import.diag", BuildProfileDiagnostic(enriched));
            }
            catch (Exception ex)
            {
                StatusText = $"Profile save failed: {ex.Message}";
                WriteLog("import.err", $"save failed for {ProtocolDisplayName(profile.ProtocolType)} profile {profile.EffectiveName}: {ex.Message}");
                WriteLog("import.trace", ex.ToString());
                return 0;
            }
        }

        _currentProfile = lastProfile;
        await ReloadServerCollectionAsync(lastProfile?.Id);
        if (_currentProfile?.ProtocolType == ProtocolType.Custom)
            RefreshUnsupportedConfigPreview(_currentProfile);
        else
            BuildConfig();

        StatusText = result.Profiles.Count == 1
            ? $"{lastProfile?.EffectiveName ?? "Profile"} saved"
            : $"{result.Profiles.Count} profiles imported";
        return result.Profiles.Count;
    }

    private void ClearManualConnectionForm()
    {
        ManualConnectionName = string.Empty;
        ManualHost = string.Empty;
        ManualPort = "443";
        ManualUsername = string.Empty;
        ManualPassword = string.Empty;
        ManualUuid = string.Empty;
        ManualSni = string.Empty;
        ManualTransport = "tcp";
        ManualSecurity = "none";
        ManualCountryCode = string.Empty;
        ManualCity = string.Empty;
    }

    private async Task LoadSavedAsync()
    {
        try
        {
            _currentProfile = await _repository.GetActiveAsync();
            await ReloadServerCollectionAsync(_currentProfile?.Id);

            if (_currentProfile is null)
            {
                RawLink = string.Empty;
                GeneratedConfig = string.Empty;
                StatusText = "No profiles saved";
                RefreshProfileBindings();
                return;
            }

            RawLink = _currentProfile.RawLink;
            if (_currentProfile.ProtocolType == ProtocolType.Custom)
                RefreshUnsupportedConfigPreview(_currentProfile);
            else
                BuildConfig();
            RefreshProfileBindings();
            _ = RefreshLatenciesInBackgroundAsync();
        }
        catch (Exception ex)
        {
            StatusText = "Profile load failed";
            WriteLog("load.err", ex.Message);
        }
    }

    private async Task DeleteSelectedProfileAsync()
    {
        var profile = SelectedServer?.Profile ?? _currentProfile;
        if (profile is null)
            return;

        if (_engine.State is ConnectionState.Connected or ConnectionState.Connecting)
        {
            StatusText = "Disconnect before deleting";
            WriteLog("profiles", "delete blocked while connected");
            return;
        }

        await _repository.DeleteAsync(profile.Id);
        _settings.FavoriteProfileIds.Remove(profile.Id);
        await SaveSettingsAsync();
        await LoadSavedAsync();
        StatusText = "Profile deleted";
    }

    private async Task PowerToggleAsync()
    {
        if (_engine.State == ConnectionState.Connected)
            await DisconnectAsync();
        else
            await ConnectAsync();
    }

    private async Task ConnectAsync()
    {
        if (_currentProfile is null)
        {
            StatusText = "Select or import a server first";
            return;
        }

        await RefreshRuntimeToolsAsync(showStatus: false);
        if (_settings.ConnectionMode == ConnectionMode.Tun && !CanUseTunMode())
        {
            var warning = TunUnavailableMessage();
            StatusText = warning;
            _engine.RuntimeInfo.LastError = warning;
            WriteLog("tun.err", warning);
            RaiseRuntimeBindings();
            return;
        }

        _activeHistoryItem = new ConnectionHistoryItem
        {
            StartedAt = DateTimeOffset.Now,
            ProfileId = _currentProfile.Id,
            ServerName = SelectedServerTitle,
            CountryCode = SelectedServer?.CountryCode ?? string.Empty,
            CountryName = SelectedServer?.CountryName ?? string.Empty,
            City = SelectedServer?.City ?? string.Empty,
            Endpoint = $"{_currentProfile.Address}:{_currentProfile.Port}",
            Mode = _settings.ConnectionMode.ToString(),
            Result = "Connecting"
        };

        try
        {
            BuildConfig();
            var result = await _engine.StartAsync(_currentProfile, _settings.ConnectionMode);
            if (!result.Success)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? "Connection failed."
                    : result.ErrorMessage);
            }

            if (_currentProfile.ProtocolType == ProtocolType.WireGuard)
            {
                GeneratedConfig = string.IsNullOrWhiteSpace(_engine.RuntimeInfo.LastConfigPath)
                    ? "WireGuard runtime config generated by sing-box engine."
                    : $"WireGuard runtime config generated at {_engine.RuntimeInfo.LastConfigPath}. Secrets are redacted in logs.";
            }
            else if (File.Exists(ConfigPath))
            {
                GeneratedConfig = ConfigPreviewRedactor.Redact(await File.ReadAllTextAsync(ConfigPath));
            }

            _connectedAt = DateTimeOffset.Now;
            _uptimeTimer.Start();
            _activeHistoryItem.Result = "Connected";
            StatusText = "Connected";
            WriteLog("connect", $"{SelectedServerTitle} via {_settings.ConnectionMode}");
            RaiseRuntimeBindings();
            _ = UpdateExternalIpAsync();
        }
        catch (Exception ex)
        {
            if (_activeHistoryItem is not null)
            {
                _activeHistoryItem.EndedAt = DateTimeOffset.Now;
                _activeHistoryItem.Result = "Failed";
                _activeHistoryItem.Error = ex.Message;
                AddHistory(_activeHistoryItem);
                _activeHistoryItem = null;
            }

            StatusText = $"Connection failed: {ex.Message}";
            WriteLog("connect.err", ex.Message);
            RaiseRuntimeBindings();
        }
    }

    private async Task DisconnectAsync()
    {
        try
        {
            await _engine.DisconnectAsync();
            CompleteActiveHistory("Disconnected", string.Empty);
            _connectedAt = null;
            _uptimeTimer.Stop();
            IpAddressLine = "--";
            StatusText = "Disconnected";
            RaiseRuntimeBindings();
        }
        catch (Exception ex)
        {
            StatusText = "Disconnect failed";
            WriteLog("disconnect.err", ex.Message);
        }
    }

    private async Task PingSelectedAsync()
    {
        if (SelectedServer is null || _isPinging)
            return;

        await PingItemAsync(SelectedServer);
    }

    private async Task PingVisibleServersAsync()
    {
        if (_isPinging)
            return;

        foreach (var item in ServerItems.ToList())
            await PingItemAsync(item);
    }

    private async Task PingItemAsync(ServerListItemViewModel item)
    {
        try
        {
            _isPinging = true;
            RaisePropertyChanged(nameof(IsBusy));
            RaiseCommandStates();
            StatusText = $"Testing {item.Title}";

            var reachability = await _reachabilityService.CheckAsync(item.Profile);
            if (reachability.LatencyMs.HasValue)
            {
                item.LatencyMs = reachability.LatencyMs.Value;
                item.ReachabilityText = reachability.StatusText;
                StatusText = $"{item.Title}: {item.LatencyText}";
                WriteLog("ping", $"{item.Title} -> {item.LatencyText}");
            }
            else
            {
                item.LatencyMs = -1;
                item.ReachabilityText = reachability.StatusText;
                StatusText = $"{item.Title}: {reachability.StatusText}";
                var detail = string.IsNullOrWhiteSpace(reachability.ErrorMessage)
                    ? reachability.Details
                    : reachability.ErrorMessage;
                WriteLog("ping", $"{item.Title} -> {reachability.StatusText}. {detail}");
            }

            RefreshProfileBindings();
        }
        finally
        {
            _isPinging = false;
            RaisePropertyChanged(nameof(IsBusy));
            RaiseCommandStates();
        }
    }

    private async Task ChangeConnectionModeAsync(string mode)
    {
        var requestedMode = string.Equals(mode, "Tun", StringComparison.OrdinalIgnoreCase)
            ? ConnectionMode.Tun
            : ConnectionMode.Proxy;

        if (requestedMode == _settings.ConnectionMode)
        {
            ApplySettingsBindings();
            return;
        }

        if (_engine.State is ConnectionState.Connected or ConnectionState.Connecting or ConnectionState.Disconnecting)
        {
            StatusText = "Disconnect before changing mode";
            WriteLog("settings.warn", $"mode change blocked while {_engine.State}");
            ApplySettingsBindings();
            return;
        }

        if (requestedMode == ConnectionMode.Tun)
            await RefreshRuntimeToolsAsync(showStatus: false);

        if (requestedMode == ConnectionMode.Tun && !CanUseTunMode())
        {
            var warning = TunUnavailableMessage();
            StatusText = warning;
            WriteLog("tun.warn", warning);
            ApplySettingsBindings();
            return;
        }

        _settings.ConnectionMode = requestedMode;
        await SaveSettingsAsync();
        StatusText = $"{_settings.ConnectionMode} mode selected";
        WriteLog("settings", $"connection mode -> {_settings.ConnectionMode}");
        ApplySettingsBindings();
    }

    private async Task ToggleAdBlockAsync()
    {
        _settings.AdBlockMode = _settings.AdBlockMode == AdBlockMode.Off ? AdBlockMode.Balanced : AdBlockMode.Off;
        await SaveSettingsAsync();
        StatusText = $"AdBlock {AdBlockLine}";
        WriteLog("settings", $"adblock -> {_settings.AdBlockMode}");
        ApplySettingsBindings();
    }

    private void OpenManageSubscription()
    {
        if (string.IsNullOrWhiteSpace(_settings.ManageSubscriptionUrl))
        {
            StatusText = "Subscription management link is not configured";
            WriteLog("subscription.warn", "subscription management link is not configured");
            return;
        }

        if (!TryGetHttpUrl(_settings.ManageSubscriptionUrl, out var uri))
        {
            StatusText = "Subscription link must be http or https";
            WriteLog("subscription.warn", "blocked non-http subscription link");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
            StatusText = "Subscription link opened";
            WriteLog("subscription", $"opened {DisplaySubscriptionUrl(uri.AbsoluteUri)}");
        }
        catch (Exception ex)
        {
            StatusText = "Unable to open subscription link";
            WriteLog("subscription.err", ex.Message);
        }
    }

    private static bool TryGetHttpUrl(string value, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var parsed))
            return false;

        if (parsed.Scheme is not ("https" or "http"))
            return false;

        uri = parsed;
        return true;
    }

    private static string DisplaySubscriptionUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host)
            ? $"{uri.Scheme}://{uri.Host}"
            : "configured";

    private bool NormalizeLegacyBranding()
    {
        var changed = false;

        if (ContainsLegacyBrand(_settings.ManageSubscriptionUrl))
        {
            _settings.ManageSubscriptionUrl = string.Empty;
            changed = true;
        }

        if (ContainsLegacyBrand(_settings.Subscription.PlanName) ||
            _settings.Subscription.PlanName.Contains("MyVpnClient", StringComparison.OrdinalIgnoreCase))
        {
            _settings.Subscription.PlanName = "NovaVPN Premium";
            changed = true;
        }

        return changed;
    }

    private static bool ContainsLegacyBrand(string value)
    {
        var legacyBrand = new string(['l', 'u', '3', 'x']);
        return value.Contains(legacyBrand, StringComparison.OrdinalIgnoreCase);
    }

    private async Task ResetSettingsAsync()
    {
        _settings = new AppSettings();
        await SaveSettingsAsync();
        ApplySettingsBindings();
        ApplyServerFilter();
        StatusText = "Settings reset";
        WriteLog("settings", "settings reset");
    }

    private void SetFilter(string filter)
    {
        _filterMode = filter;
        RaisePropertyChanged(nameof(FilterMode));
        ApplyServerFilter();
        IsFilterPanelOpen = false;
    }

    private void ToggleFavorite(ServerListItemViewModel? item)
    {
        item ??= SelectedServer;
        if (item is null)
            return;

        item.IsFavorite = !item.IsFavorite;
        item.Profile.IsFavorite = item.IsFavorite;
        if (item.IsFavorite)
            _settings.FavoriteProfileIds.Add(item.Profile.Id);
        else
            _settings.FavoriteProfileIds.Remove(item.Profile.Id);

        if (_repository is IConnectionProfileRepository profileRepository)
            _ = profileRepository.SetFavoriteAsync(item.Profile.Id, item.IsFavorite);

        _ = SaveSettingsAsync();
        WriteLog("favorites", $"{(item.IsFavorite ? "added" : "removed")} {item.Title}");
        ApplyServerFilter();
    }

    private void BuildConfig()
    {
        if (_currentProfile is null)
            return;

        try
        {
            if (_currentProfile.ProtocolType == ProtocolType.OpenVpn)
            {
                GeneratedConfig = ConfigPreviewRedactor.Redact(_currentProfile.RawConfig);
                _engine.RuntimeInfo.LastConfigPath = string.IsNullOrWhiteSpace(_settings.ConfigPath)
                    ? ConfigPath
                    : _settings.ConfigPath;
                WriteLog("config", "OpenVPN profile uses its imported .ovpn config.");
                RaiseRuntimeBindings();
                return;
            }

            if (_currentProfile.ProtocolType == ProtocolType.WireGuard)
            {
                GeneratedConfig = "WireGuard profile imported. Runtime config is generated during connection and secrets are not displayed.";
                _engine.RuntimeInfo.LastConfigPath = string.Empty;
                WriteLog("config", "WireGuard profile uses imported .conf data; runtime config is generated by the WireGuard/sing-box engine.");
                RaiseRuntimeBindings();
                return;
            }

            var fullConfig = _configBuilder.Build(_currentProfile, _engine.RuntimeInfo.SocksProxyPort, _engine.RuntimeInfo.HttpProxyPort);
            var savedPath = _configBuilder.SaveLastConfig(fullConfig);
            GeneratedConfig = ConfigPreviewRedactor.Redact(fullConfig);
            _engine.RuntimeInfo.LastConfigPath = savedPath;
            _settings.ConfigPath = savedPath;
            _ = SaveSettingsAsync();
            WriteLog("config", $"config generated -> {savedPath}");
            RaiseRuntimeBindings();
        }
        catch (Exception ex)
        {
            StatusText = "Config error";
            WriteLog("config.err", ex.Message);
        }
    }

    private void RefreshUnsupportedConfigPreview(ProxyProfile? profile)
    {
        if (profile is null)
            return;

        GeneratedConfig = ConfigPreviewRedactor.Redact(string.IsNullOrWhiteSpace(profile.RawConfig)
            ? profile.RawLink
            : profile.RawConfig);
        _engine.RuntimeInfo.LastError = $"{ProtocolDisplayName(profile.ProtocolType)} is not supported by any configured connection engine.";
        RaiseRuntimeBindings();
    }

    private async Task ReloadServerCollectionAsync(string? selectedId = null)
    {
        var profiles = await _repository.GetAllAsync();
        _allServers.Clear();
        foreach (var profile in profiles)
        {
            var item = await CreateServerCardAsync(profile);
            item.IsFavorite = profile.IsFavorite || _settings.FavoriteProfileIds.Contains(profile.Id);
            _allServers.Add(item);
        }

        ApplyServerFilter();
        SelectedServer = ServerItems.FirstOrDefault(x => x.Profile.Id == selectedId)
            ?? ServerItems.FirstOrDefault(x => x.Profile.Id == _currentProfile?.Id)
            ?? ServerItems.FirstOrDefault();
    }

    private void RaiseServerListState()
    {
        RaisePropertyChanged(nameof(HasServerItems));
        RaisePropertyChanged(nameof(IsServerListEmpty));
    }

    private void ApplyServerFilter()
    {
        var query = (SearchText ?? string.Empty).Trim().ToLowerInvariant();
        IEnumerable<ServerListItemViewModel> filtered = _allServers;

        if (SelectedPage == "Favorites" || _filterMode == "Favorites")
            filtered = filtered.Where(x => x.IsFavorite);

        if (_filterMode == "Low latency")
            filtered = filtered.Where(x => x.LatencyMs > 0 && x.LatencyMs <= 100);

        if (!string.IsNullOrWhiteSpace(query))
            filtered = filtered.Where(x => x.SearchBlob.Contains(query));

        ServerItems.Clear();
        foreach (var item in filtered)
            ServerItems.Add(item);

        RaiseServerListState();

        if (SelectedServer is not null && ServerItems.All(x => x.Profile.Id != SelectedServer.Profile.Id))
        {
            _suppressServerSelectionNavigation = true;
            try
            {
                SelectedServer = ServerItems.FirstOrDefault();
            }
            finally
            {
                _suppressServerSelectionNavigation = false;
            }
        }
    }

    private async Task RefreshLatenciesInBackgroundAsync()
    {
        foreach (var item in _allServers.ToList())
        {
            try
            {
                var reachability = await _reachabilityService.CheckAsync(item.Profile);
                item.LatencyMs = reachability.LatencyMs ?? -1;
                item.ReachabilityText = reachability.StatusText;
                if (item.Profile.ProtocolType == ProtocolType.WireGuard)
                    WriteLog("reachability", $"{item.Title} -> {reachability.StatusText}. {reachability.Details}{reachability.ErrorMessage}");
            }
            catch
            {
                // Keep the existing value.
            }
        }

        RefreshProfileBindings();
    }

    private async Task UpdateExternalIpAsync()
    {
        try
        {
            var handler = new HttpClientHandler();
            if (_engine.RuntimeInfo.HttpProxyPort > 0)
            {
                handler.Proxy = new WebProxy($"http://127.0.0.1:{_engine.RuntimeInfo.HttpProxyPort}");
                handler.UseProxy = true;
            }

            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
            var ip = (await client.GetStringAsync("https://api.ipify.org")).Trim();
            IpAddressLine = string.IsNullOrWhiteSpace(ip) ? "Unavailable" : ip;
        }
        catch
        {
            if (_engine.State == ConnectionState.Connected)
                IpAddressLine = "Unavailable";
        }
    }

    private void OnEngineStateChanged(object? sender, ConnectionState state)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnEngineStateChanged(sender, state));
            return;
        }

        if (state == ConnectionState.Connected && _connectedAt is null)
        {
            _connectedAt = DateTimeOffset.Now;
            _uptimeTimer.Start();
        }
        else if (state is ConnectionState.Disconnected or ConnectionState.Error)
        {
            _connectedAt = null;
            _uptimeTimer.Stop();
            if (state == ConnectionState.Disconnected)
                IpAddressLine = "--";
        }

        ConnectionStateText = state.ToString();
        RaiseRuntimeBindings();
    }

    private void OnMessageLogged(object? sender, string line)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnMessageLogged(sender, line));
            return;
        }

        LogText = string.Join(Environment.NewLine, _log.GetRecent(800));
        RaisePropertyChanged(nameof(NotificationSummary));
    }

    private void HydrateRuntimeInfo()
    {
        AppPaths.EnsureCreated();
        if (File.Exists(AppPaths.LastConfigPath))
        {
            _engine.RuntimeInfo.LastConfigPath = AppPaths.LastConfigPath;
            GeneratedConfig = ConfigPreviewRedactor.Redact(File.ReadAllText(AppPaths.LastConfigPath));
        }

        LogText = string.Join(Environment.NewLine, _log.GetRecent(800));
        WriteLog("system", $"data: {AppPaths.UserBase}");
    }

    private void ClearLog()
    {
        _log.Clear();
        LogText = string.Empty;
        StatusText = "Logs cleared";
    }

    private async Task RefreshRuntimeToolsAsync(bool showStatus)
    {
        AppPaths.EnsureCreated();
        _toolsSnapshot = await _toolsService.ValidateAllAsync(_settings);
        WriteToolStatus(_toolsSnapshot.Xray);
        WriteToolStatus(_toolsSnapshot.SingBox);
        WriteToolStatus(_toolsSnapshot.OpenVpn);
        WriteLog("tools", $"TUN: {_toolsSnapshot.Tun.DisplayStatus}. {_toolsSnapshot.Tun.ErrorMessage}");
        if (showStatus)
        {
            var warning = RuntimeTrustWarningSummary;
            StatusText = string.IsNullOrWhiteSpace(warning)
                ? $"Tools checked: Xray {XrayStatus}, sing-box {SingBoxStatus}, OpenVPN {OpenVpnStatus}, TUN {TunStatus}"
                : warning;
        }

        RaiseRuntimeToolProperties();
    }

    private async Task SelectRuntimeToolAsync(string tool)
    {
        var selectedPath = await _pickRuntimeToolAsync(tool);
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            StatusText = "Runtime selection cancelled";
            return;
        }

        switch (tool.ToLowerInvariant())
        {
            case "xray":
                _toolsService.SetXrayPath(_settings, selectedPath);
                break;
            case "sing-box":
                _toolsService.SetSingBoxPath(_settings, selectedPath);
                break;
            case "openvpn":
                _toolsService.SetOpenVpnPath(_settings, selectedPath);
                break;
        }

        await SaveSettingsAsync();
        await RefreshRuntimeToolsAsync(showStatus: false);
        StatusText = $"{tool} path saved";
        WriteLog("tools", $"{tool} path selected: {selectedPath}");
    }

    private async Task UseBundledRuntimeAsync(string tool)
    {
        try
        {
            var path = tool.Equals("xray", StringComparison.OrdinalIgnoreCase)
                ? await _bundledRuntimeInstaller.UseBundledXrayAsync(_settings)
                : await _bundledRuntimeInstaller.UseBundledSingBoxAsync(_settings);

            await SaveSettingsAsync();
            await RefreshRuntimeToolsAsync(showStatus: false);
            StatusText = $"Using bundled {tool}";
            WriteLog("tools", $"using bundled {tool}: {path}");
        }
        catch (Exception ex)
        {
            StatusText = $"Bundled {tool} missing";
            WriteLog("tools.err", ex.Message);
        }
    }

    private void WriteToolStatus(RuntimeToolStatus status)
    {
        WriteLog("tools", $"{status.ToolName}: {status.DisplayStatus} source={status.SourceLabel} trusted={status.IsTrustedSource} ({status.Path}) version={ToolVersionLine(status)} error={status.ErrorMessage}");
    }

    private void CompleteActiveHistory(string result, string error)
    {
        if (_activeHistoryItem is null)
            return;

        _activeHistoryItem.EndedAt = DateTimeOffset.Now;
        _activeHistoryItem.Result = result;
        _activeHistoryItem.Error = error;
        AddHistory(_activeHistoryItem);
        _activeHistoryItem = null;
    }

    private void AddHistory(ConnectionHistoryItem item)
    {
        HistoryItems.Insert(0, item);
        while (HistoryItems.Count > 200)
            HistoryItems.RemoveAt(HistoryItems.Count - 1);

        RaiseHistoryState();
        SaveHistory();
    }

    private void LoadHistory()
    {
        try
        {
            if (!File.Exists(_historyPath))
                return;

            var items = JsonSerializer.Deserialize<List<ConnectionHistoryItem>>(File.ReadAllText(_historyPath)) ?? [];
            HistoryItems.Clear();
            foreach (var item in items.OrderByDescending(x => x.StartedAt).Take(200))
                HistoryItems.Add(item);

            RaiseHistoryState();
        }
        catch (Exception ex)
        {
            WriteLog("history.err", ex.Message);
        }
    }

    private void RaiseHistoryState()
    {
        RaisePropertyChanged(nameof(HasHistoryItems));
        RaisePropertyChanged(nameof(IsHistoryEmpty));
    }

    private void SaveHistory()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_historyPath)!);
            File.WriteAllText(_historyPath, JsonSerializer.Serialize(HistoryItems.ToList(), new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            WriteLog("history.err", ex.Message);
        }
    }

    private async Task SaveSettingsAsync()
    {
        try
        {
            await _settingsRepository.SaveAsync(_settings);
        }
        catch (Exception ex)
        {
            WriteLog("settings.err", ex.Message);
        }
    }

    private bool CanConnect() => _currentProfile is not null && _engine.State is not ConnectionState.Connected and not ConnectionState.Connecting and not ConnectionState.Disconnecting;
    private bool CanDisconnect() => _engine.State is ConnectionState.Connected or ConnectionState.Error;
    private bool CanPowerToggle() => _currentProfile is not null || _engine.State == ConnectionState.Connected;
    private bool CanDeleteSelectedProfile() => SelectedServer is not null || _currentProfile is not null;
    private bool CanPingSelected() => SelectedServer is not null && !_isPinging;

    private bool CanUseTunMode() => _toolsSnapshot.Tun.IsAvailable;

    private string TunUnavailableMessage()
    {
        return string.IsNullOrWhiteSpace(_toolsSnapshot.Tun.ErrorMessage)
            ? "TUN mode requires administrator privileges and a TUN-capable runtime."
            : _toolsSnapshot.Tun.ErrorMessage;
    }

    private void RaiseCommandStates()
    {
        (ConnectCommand as AsyncDelegateCommand)?.RaiseCanExecuteChanged();
        (DisconnectCommand as AsyncDelegateCommand)?.RaiseCanExecuteChanged();
        (PowerToggleCommand as AsyncDelegateCommand)?.RaiseCanExecuteChanged();
        (RunPingTestCommand as AsyncDelegateCommand)?.RaiseCanExecuteChanged();
        (PingAllCommand as AsyncDelegateCommand)?.RaiseCanExecuteChanged();
        (DeleteSelectedProfileCommand as AsyncDelegateCommand)?.RaiseCanExecuteChanged();
    }

    private void RaisePageProperties()
    {
        RaisePropertyChanged(nameof(IsHomePage));
        RaisePropertyChanged(nameof(IsServersPage));
        RaisePropertyChanged(nameof(IsFavoritesPage));
        RaisePropertyChanged(nameof(IsHistoryPage));
        RaisePropertyChanged(nameof(IsSpeedTestPage));
        RaisePropertyChanged(nameof(IsAddConnectionPage));
        RaisePropertyChanged(nameof(IsSettingsPage));
        RaisePropertyChanged(nameof(IsNotHomePage));
    }

    private void ApplySettingsBindings()
    {
        RaisePropertyChanged(nameof(IsProxyMode));
        RaisePropertyChanged(nameof(IsTunMode));
        RaisePropertyChanged(nameof(SelectedConnectionMode));
        RaisePropertyChanged(nameof(IsAdBlockEnabled));
        RaisePropertyChanged(nameof(AdBlockLine));
        RaisePropertyChanged(nameof(ModeLabel));
        RaisePropertyChanged(nameof(ManageSubscriptionUrl));
        RaisePropertyChanged(nameof(ThemeLine));
        RaisePropertyChanged(nameof(AutoStart));
        RaisePropertyChanged(nameof(AutoConnect));
        RaisePropertyChanged(nameof(SubscriptionName));
        RaisePropertyChanged(nameof(SubscriptionStatus));
        RaisePropertyChanged(nameof(SubscriptionExpiry));
        RaisePropertyChanged(nameof(TrafficText));
        RaisePropertyChanged(nameof(TrafficProgress));
        RaisePropertyChanged(nameof(TrafficPercentText));
        RaisePropertyChanged(nameof(SubscriptionHelp));
        RaiseRuntimeToolProperties();
    }

    private void RefreshProfileBindings()
    {
        RaisePropertyChanged(nameof(SelectedServerTitle));
        RaisePropertyChanged(nameof(ProfileName));
        RaisePropertyChanged(nameof(SelectedServerSubtitle));
        RaisePropertyChanged(nameof(SelectedServerFlag));
        RaisePropertyChanged(nameof(SelectedServerLatency));
        RaisePropertyChanged(nameof(SelectedServerLatencyMs));
        RaisePropertyChanged(nameof(SelectedServerSignalBars));
        RaisePropertyChanged(nameof(ProtocolLine));
        RaiseCommandStates();
    }

    private void RaiseRuntimeBindings()
    {
        RaisePropertyChanged(nameof(ConfigPath));
        RaisePropertyChanged(nameof(ConfigLine));
        RaisePropertyChanged(nameof(ConfigValidationLine));
        RaisePropertyChanged(nameof(ProxyModeLine));
        RaisePropertyChanged(nameof(RuntimeEndpointsLine));
        RaisePropertyChanged(nameof(RuntimeError));
        RaisePropertyChanged(nameof(RuntimeLine));
        RaisePropertyChanged(nameof(LogsLine));
        RaisePropertyChanged(nameof(StatusChipLine));
        RaisePropertyChanged(nameof(CentralStatusTitle));
        RaisePropertyChanged(nameof(CentralStatusSubtitle));
        RaisePropertyChanged(nameof(SystemProtectionTitle));
        RaisePropertyChanged(nameof(SystemProtectionSubtitle));
        RaiseCommandStates();
    }

    private void RaiseRuntimeToolProperties()
    {
        RaisePropertyChanged(nameof(XrayPath));
        RaisePropertyChanged(nameof(XrayStatus));
        RaisePropertyChanged(nameof(XrayVersion));
        RaisePropertyChanged(nameof(XrayError));
        RaisePropertyChanged(nameof(XrayTrustWarning));
        RaisePropertyChanged(nameof(SingBoxPath));
        RaisePropertyChanged(nameof(SingBoxStatus));
        RaisePropertyChanged(nameof(SingBoxVersion));
        RaisePropertyChanged(nameof(SingBoxError));
        RaisePropertyChanged(nameof(SingBoxTrustWarning));
        RaisePropertyChanged(nameof(OpenVpnPath));
        RaisePropertyChanged(nameof(OpenVpnStatus));
        RaisePropertyChanged(nameof(OpenVpnVersion));
        RaisePropertyChanged(nameof(OpenVpnError));
        RaisePropertyChanged(nameof(OpenVpnTrustWarning));
        RaisePropertyChanged(nameof(RuntimeTrustWarningSummary));
        RaisePropertyChanged(nameof(TunStatus));
        RaisePropertyChanged(nameof(TunAdminLine));
        RaisePropertyChanged(nameof(TunRuntimeLine));
        RaisePropertyChanged(nameof(TunError));
    }

    private void WriteLog(string category, string message) => _log.Write(category, message);

    private static string DisplayToolPath(string detectedPath, string configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
            return configuredPath;

        return string.IsNullOrWhiteSpace(detectedPath) ? "Not configured" : detectedPath;
    }

    private static string ToolVersionLine(RuntimeToolStatus status) =>
        string.IsNullOrWhiteSpace(status.Version) ? "--" : status.Version;

    private static string ToolTrustWarning(RuntimeToolStatus status)
    {
        if (!status.IsFound || status.IsTrustedSource)
            return string.Empty;

        return $"Warning: {status.ToolName} uses an untrusted {status.SourceLabel} source. Prefer bundled runtime or Program Files.";
    }

    private IEnumerable<string> RuntimeTrustWarnings()
    {
        var statuses = new[] { _toolsSnapshot.Xray, _toolsSnapshot.SingBox, _toolsSnapshot.OpenVpn };
        foreach (var status in statuses)
        {
            var warning = ToolTrustWarning(status);
            if (!string.IsNullOrWhiteSpace(warning))
                yield return warning;
        }
    }

    private async Task<ProxyProfile> EnrichProfileLocationAsync(ProxyProfile profile)
    {
        var location = await _serverGeoLocation.ResolveAsync(profile);
        if (location is null)
            return profile;

        if (string.IsNullOrWhiteSpace(profile.CountryCode))
            profile.CountryCode = location.CountryCode;

        if (string.IsNullOrWhiteSpace(profile.Country))
            profile.Country = location.Country;

        if (string.IsNullOrWhiteSpace(profile.City))
            profile.City = location.City;

        return profile;
    }

    private async Task<ServerListItemViewModel> CreateServerCardAsync(ProxyProfile profile)
    {
        var location = await _serverGeoLocation.ResolveAsync(profile);
        var countryCode = NormalizeCountryCode(location?.CountryCode ?? profile.CountryCode) ?? string.Empty;
        var country = !string.IsNullOrWhiteSpace(location?.Country) ? location.Country : profile.Country;
        var city = !string.IsNullOrWhiteSpace(location?.City) ? location.City : profile.City;
        var title = NormalizeTitle(profile, country, city);
        var item = new ServerListItemViewModel(profile, countryCode, country, city, title, profile.DisplayName, -1);
        item.ReachabilityText = profile.ProtocolType == ProtocolType.WireGuard ? "UDP" : "Check";
        return item;
    }

    private static string NormalizeTitle(ProxyProfile profile, string country, string city)
    {
        if (!string.IsNullOrWhiteSpace(country) || !string.IsNullOrWhiteSpace(city))
        {
            var countryText = string.IsNullOrWhiteSpace(country) ? profile.Name : country;
            var cityText = string.IsNullOrWhiteSpace(city) ? profile.Address : city;
            return $"{countryText} • {cityText}";
        }

        if (!string.IsNullOrWhiteSpace(profile.Name) && profile.Name.Contains('.'))
        {
            var parts = profile.Name.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length >= 2)
                return $"{Beautify(parts[0])} • {Beautify(parts[1])}";
        }

        return string.IsNullOrWhiteSpace(profile.Name) ? profile.Address : Beautify(profile.Name.Replace('_', ' '));
    }

    private static string Beautify(string value)
    {
        return string.Join(' ', value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Length == 0 ? x : char.ToUpperInvariant(x[0]) + x[1..]));
    }

    private static string? NormalizeCountryCode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var normalized = value.Trim().ToUpperInvariant();
        if (normalized == "UK")
            normalized = "GB";

        return Regex.IsMatch(normalized, "^[A-Z]{2}$") ? normalized : null;
    }

    private static string ProtocolDisplayName(ProtocolType protocolType) => protocolType switch
    {
        ProtocolType.Vless => "VLESS",
        ProtocolType.Vmess => "VMess",
        ProtocolType.Shadowsocks => "Shadowsocks",
        ProtocolType.WireGuard => "WireGuard",
        ProtocolType.OpenVpn => "OpenVPN",
        _ => protocolType.ToString()
    };

    private static string BuildProfileDiagnostic(ProxyProfile profile)
    {
        var parts = new[]
        {
            $"id={profile.Id}",
            $"protocol={ProtocolDisplayName(profile.ProtocolType)}",
            $"source={profile.SourceType}",
            $"hostPresent={!string.IsNullOrWhiteSpace(profile.Address)}",
            $"port={profile.Port}",
            $"uuid={Present(profile.UserId)}",
            $"password={Present(profile.Password)}",
            $"cipher={Present(profile.Cipher)}",
            $"security={Safe(profile.Security)}",
            $"transport={Safe(profile.Network)}",
            $"rawConfig={Present(profile.RawConfig)}"
        };

        return string.Join(" ", parts);
    }

    private static string Present(string value) => string.IsNullOrWhiteSpace(value) ? "missing" : "present";
    private static string Safe(string value) => string.IsNullOrWhiteSpace(value) ? "missing" : value;

}
















