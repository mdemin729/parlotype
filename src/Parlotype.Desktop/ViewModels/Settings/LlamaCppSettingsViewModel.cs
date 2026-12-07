using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Parlotype.Core.Settings;
using Parlotype.Core.Speech;
using Parlotype.Core.LlamaServer;
using Parlotype.Platform.LlamaServer;
using Parlotype.Platform.Speech;
using Parlotype.Desktop.Resources;

namespace Parlotype.Desktop.ViewModels.Settings;

public partial class LlamaCppSettingsViewModel : SettingsSectionViewModelBase
{
    private const int DefaultPort = 8321;
    private const string DefaultHost = "127.0.0.1";

    private readonly ISettingsService _settings;
    private readonly ISpeechRecognizer? _recognizer;
    private readonly ILlamaServerRegistry? _registry;
    private readonly ILlamaServerCatalog? _catalog;
    private readonly ILlamaServerInstaller? _installer;
    private readonly ILogger<LlamaCppSettingsViewModel> _logger;

    public override string Title => Strings.Settings_LlamaCppServer_Title;
    public override SettingsCategory Category => SettingsCategory.SpeechEngine;
    public override SpeechEngine? RestrictToEngine => SpeechEngine.Gemma4;

    // --- Server status (probe results) ---

    [ObservableProperty]
    private string _statusText = Strings.Settings_LlamaCpp_Status_NotProbed;

    /// <summary>
    /// Which status line is showing, retained so it can be re-rendered in a new
    /// language without re-probing the server. Storing only the finished string
    /// is what froze this page in whatever language the app started in.
    /// </summary>
    private ServerStatusLabel _statusLabel = ServerStatusLabel.NotProbed;

    private enum ServerStatusLabel
    {
        NotProbed,
        InvalidPort,
        Connected,
        Disconnected,
        PortConflict,
        LoadingModel,
        Error,
    }

    /// <summary>
    /// Which app-owned error is showing, if any.
    /// </summary>
    /// <remarks>
    /// <see cref="ErrorMessage"/> is not purely external probe text, which is
    /// what this class was documented as assuming and what a reviewer caught:
    /// two of its writers are our own copy (`Settings_LlamaCpp_PortRangeError`,
    /// `Settings_LlamaCpp_ManualFolderRequiredError`). Enter an invalid port
    /// under English, probe, then switch to Russian — the status line beside it
    /// changed and the error did not. Text that arrives from the probe or an
    /// exception is left exactly as it came: that is someone else's wording.
    /// </remarks>
    private AppErrorLabel _appErrorLabel = AppErrorLabel.None;

    private enum AppErrorLabel
    {
        None,
        PortRange,
        ManualFolderRequired,
    }

    private void SetAppError(AppErrorLabel label)
    {
        _appErrorLabel = label;
        ErrorMessage = DescribeAppError(label);
    }

    private static string? DescribeAppError(AppErrorLabel label) => label switch
    {
        AppErrorLabel.PortRange => Strings.Settings_LlamaCpp_PortRangeError,
        AppErrorLabel.ManualFolderRequired => Strings.Settings_LlamaCpp_ManualFolderRequiredError,
        _ => null,
    };

    private void SetStatus(ServerStatusLabel label)
    {
        _statusLabel = label;
        StatusText = Describe(label);
    }

    private static string Describe(ServerStatusLabel label) => label switch
    {
        ServerStatusLabel.InvalidPort => Strings.Settings_LlamaCpp_Status_InvalidPort,
        ServerStatusLabel.Connected => Strings.Settings_LlamaCpp_Status_Connected,
        ServerStatusLabel.Disconnected => Strings.Settings_LlamaCpp_Status_Disconnected,
        ServerStatusLabel.PortConflict => Strings.Settings_LlamaCpp_Status_PortConflict,
        ServerStatusLabel.LoadingModel => Strings.Settings_LlamaCpp_Status_LoadingModel,
        ServerStatusLabel.Error => Strings.Settings_LlamaCpp_Status_Error,
        _ => Strings.Settings_LlamaCpp_Status_NotProbed,
    };

    /// <summary>
    /// Re-renders the retained status label (ADR-064's live-switch rule).
    /// Deliberately does not re-probe: a language change is not a reason to make
    /// a network call.
    /// </summary>
    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        StatusText = Describe(_statusLabel);

        if (_appErrorLabel != AppErrorLabel.None)
            ErrorMessage = DescribeAppError(_appErrorLabel);
    }

    [ObservableProperty]
    private string _statusColor = "Gray";

    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    private bool _hasPortConflict;

    [ObservableProperty]
    private string? _errorMessage;

    // --- Server properties (from /props) ---

    [ObservableProperty]
    private string? _modelAlias;

    [ObservableProperty]
    private string? _modelPath;

    [ObservableProperty]
    private bool _audioSupported;

    [ObservableProperty]
    private string? _buildInfo;

    // --- User-editable settings (legacy manual mode + port) ---

    [ObservableProperty]
    private string _portText = DefaultPort.ToString();

    [ObservableProperty]
    private string _serverFolder = "";

    /// <summary>
    /// True when <see cref="ServerFolder"/> points inside the Velopack pack folder,
    /// which Velopack deletes on uninstall and on a re-run of Setup.exe (ADR-053).
    /// Surfaces a warning; the value is never rewritten for the user (ADR-065).
    /// </summary>
    [ObservableProperty]
    private bool _isServerFolderInsidePackFolder;

    /// <summary>
    /// The folder that warning is about, shown as a value beside a translated label.
    /// A path is data, not copy — keeping it out of the sentence spares every locale a
    /// mid-sentence substitution that Russian would have to inflect (ADR-064 skill rule).
    /// </summary>
    public string? PackFolderRoot => VelopackPackFolder.Root;

    partial void OnServerFolderChanged(string value) =>
        IsServerFolderInsidePackFolder = VelopackPackFolder.Contains(value);

    [ObservableProperty]
    private bool _isRefreshing;

    // --- Managed install state ---

    public ObservableCollection<LlamaServerInstallRowVm> Installed { get; } = new();
    public ObservableCollection<LlamaServerVariantRowVm> Available { get; } = new();

    [ObservableProperty]
    private bool _hasManagedFeatures;

    [ObservableProperty]
    private bool _isManagedActive;

    [ObservableProperty]
    private bool _isManualActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPendingActiveSwitch))]
    private LlamaServerInstallRowVm? _activeManagedInstall;

    // Identifies the install that actually backs the *currently running* llama-server
    // (best-effort match from the probe's build_info against Installed). Distinct from
    // ActiveManagedInstall, which is the user's choice for the next launch.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRunningManagedInstall))]
    [NotifyPropertyChangedFor(nameof(IsPendingActiveSwitch))]
    private LlamaServerInstallRowVm? _runningManagedInstall;

    public bool HasRunningManagedInstall => RunningManagedInstall is not null;

    // True when the user's selected active install differs from what's actually in
    // memory — the hot-swap is deferred to the next recording start (lazy restart).
    public bool IsPendingActiveSwitch =>
        ActiveManagedInstall is not null
        && RunningManagedInstall is not null
        && !string.Equals(ActiveManagedInstall.Id, RunningManagedInstall.Id, StringComparison.Ordinal);

    [ObservableProperty]
    private string? _manualFolderPath;

    [ObservableProperty]
    private bool _isLoadingCatalog;

    [ObservableProperty]
    private bool _isCheckingForUpdates;

    [ObservableProperty]
    private bool _isUpdateAvailable;

    [ObservableProperty]
    private string? _latestAvailableBuild;

    /// <summary>True when <see cref="LatestAvailableBuild"/> is upstream's released build.</summary>
    private bool _latestAvailableIsRelease;

    [ObservableProperty]
    private bool _isInstallInProgress;

    [ObservableProperty]
    private bool _isUninstallInProgress;

    [ObservableProperty]
    private string? _catalogErrorMessage;

    public LlamaCppSettingsViewModel(
        ISettingsService settings,
        ISpeechRecognizer? recognizer = null,
        ILlamaServerRegistry? registry = null,
        ILlamaServerCatalog? catalog = null,
        ILlamaServerInstaller? installer = null,
        ILogger<LlamaCppSettingsViewModel>? logger = null)
    {
        _settings = settings;
        _recognizer = recognizer;
        _registry = registry;
        _catalog = catalog;
        _installer = installer;
        _logger = logger ?? NullLogger<LlamaCppSettingsViewModel>.Instance;
        _hasManagedFeatures = registry is not null && installer is not null;

        _ = InitializeAsync();
    }

    /// <summary>Parameterless constructor for designer support.</summary>
    public LlamaCppSettingsViewModel() : this(new DesignSettingsService()) { }

    private async Task InitializeAsync()
    {
        var portStr = await _settings.GetAsync<string>(SettingsKeys.LlamaCppPort);
        if (int.TryParse(portStr, out var port) && port is > 0 and <= 65535)
            PortText = port.ToString();

        // Empty means "no manual build chosen", which is the normal state for
        // anyone using a managed install. There is no default folder to pre-fill
        // with — the old one named a directory nothing ever created (ADR-066).
        var folder = await _settings.GetAsync<string>(SettingsKeys.LlamaCppServerFolder);
        ServerFolder = folder ?? "";
        ManualFolderPath = folder;

        if (HasManagedFeatures)
        {
            await RefreshInstalledAsync();
            await LoadCatalogAsync(forceRefresh: false);
        }
    }

    [RelayCommand]
    private async Task RefreshServerInfoAsync()
    {
        IsRefreshing = true;
        _appErrorLabel = AppErrorLabel.None;
        ErrorMessage = null;

        try
        {
            if (!int.TryParse(PortText, out var port) || port is <= 0 or > 65535)
            {
                SetStatus(ServerStatusLabel.InvalidPort);
                StatusColor = "Red";
                SetAppError(AppErrorLabel.PortRange);
                IsConnected = false;
                HasPortConflict = false;
                return;
            }

            var info = await LlamaCppServerInfo.ProbeAsync(DefaultHost, port);

            switch (info.Status)
            {
                case LlamaCppServerStatus.Connected:
                    SetStatus(ServerStatusLabel.Connected);
                    StatusColor = "Green";
                    IsConnected = true;
                    HasPortConflict = false;
                    ModelAlias = info.ModelAlias;
                    ModelPath = info.ModelPath;
                    AudioSupported = info.AudioSupported;
                    BuildInfo = info.BuildInfo;
                    break;

                case LlamaCppServerStatus.Disconnected:
                    SetStatus(ServerStatusLabel.Disconnected);
                    StatusColor = "Gray";
                    IsConnected = false;
                    HasPortConflict = false;
                    ClearServerProps();
                    break;

                case LlamaCppServerStatus.PortConflict:
                    SetStatus(ServerStatusLabel.PortConflict);
                    StatusColor = "Orange";
                    IsConnected = false;
                    HasPortConflict = true;
                    _appErrorLabel = AppErrorLabel.None;
                    ErrorMessage = info.ErrorMessage;
                    ClearServerProps();
                    break;

                case LlamaCppServerStatus.Loading:
                    SetStatus(ServerStatusLabel.LoadingModel);
                    StatusColor = "Blue";
                    IsConnected = false;
                    HasPortConflict = false;
                    ClearServerProps();
                    break;

                default:
                    SetStatus(ServerStatusLabel.Error);
                    StatusColor = "Red";
                    IsConnected = false;
                    HasPortConflict = false;
                    _appErrorLabel = AppErrorLabel.None;
                    ErrorMessage = info.ErrorMessage;
                    ClearServerProps();
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to probe llama-server");
            SetStatus(ServerStatusLabel.Error);
            StatusColor = "Red";
            _appErrorLabel = AppErrorLabel.None;
            ErrorMessage = ex.Message;
            IsConnected = false;
            HasPortConflict = false;
            ClearServerProps();
        }
        finally
        {
            IsRefreshing = false;
            RefreshRunningManagedInstall();
        }
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        if (!int.TryParse(PortText, out var port) || port is <= 0 or > 65535)
        {
            SetAppError(AppErrorLabel.PortRange);
            return;
        }

        // Empty is allowed and meaningful: it clears the manual build. Blocking it
        // would also block saving a port change for every user on a managed install,
        // since the box now starts empty (ADR-066). Manual mode guards itself in
        // SetActiveManualAsync.
        var folder = ServerFolder?.Trim() ?? "";

        await _settings.SetAsync(SettingsKeys.LlamaCppPort, port.ToString());
        await _settings.SetAsync(SettingsKeys.LlamaCppServerFolder, folder);
        _logger.LogInformation("llama.cpp settings saved: port={Port}, folder={Folder}", port, folder);
        _appErrorLabel = AppErrorLabel.None;
        ErrorMessage = null;
        ManualFolderPath = folder;

        await UnloadRecognizerAsync();
        await RefreshServerInfoAsync();

        // The manual install's identity *is* this setting, so writing it changes what
        // the registry resolves — clearing the folder makes GetActiveAsync return null
        // while IsManualActive would otherwise stay true, leaving the Manual radio lit
        // over a configuration that no longer exists. Editing the path likewise moves
        // AbsolutePath/IsValid. Re-read rather than patch the flags locally: the
        // registry is the source of truth for what is active.
        //
        // The stored selector is deliberately left alone. It still says "manual", so
        // typing a folder back in and saving restores the selection on its own,
        // instead of silently demoting the user to "nothing selected" for good.
        await ReloadInstalledAndActiveAsync();
    }

    [RelayCommand]
    private async Task ResetDefaultsAsync()
    {
        PortText = DefaultPort.ToString();
        ServerFolder = "";

        await _settings.SetAsync(SettingsKeys.LlamaCppPort, DefaultPort.ToString());
        await _settings.SetAsync(SettingsKeys.LlamaCppServerFolder, "");
        _logger.LogInformation("llama.cpp settings reset to defaults");
        _appErrorLabel = AppErrorLabel.None;
        ErrorMessage = null;
        ManualFolderPath = "";

        await UnloadRecognizerAsync();
        await RefreshServerInfoAsync();

        // The manual install's identity *is* this setting, so writing it changes what
        // the registry resolves — clearing the folder makes GetActiveAsync return null
        // while IsManualActive would otherwise stay true, leaving the Manual radio lit
        // over a configuration that no longer exists. Editing the path likewise moves
        // AbsolutePath/IsValid. Re-read rather than patch the flags locally: the
        // registry is the source of truth for what is active.
        //
        // The stored selector is deliberately left alone. It still says "manual", so
        // typing a folder back in and saving restores the selection on its own,
        // instead of silently demoting the user to "nothing selected" for good.
        await ReloadInstalledAndActiveAsync();
    }

    [RelayCommand]
    private async Task BrowseServerFolderAsync()
    {
        var topLevel = Avalonia.Application.Current?.ApplicationLifetime
            is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows.FirstOrDefault()
            : null;

        if (topLevel is null)
            return;

        var result = await topLevel.StorageProvider.OpenFolderPickerAsync(
            new Avalonia.Platform.Storage.FolderPickerOpenOptions
            {
                Title = Strings.Settings_LlamaCpp_FolderPickerTitle,
                AllowMultiple = false,
            });

        if (result is { Count: > 0 })
        {
            ServerFolder = result[0].Path.LocalPath;
        }
    }

    // --- Managed install commands ---

    [RelayCommand]
    private Task RefreshInstalledAsync() => ReloadInstalledAndActiveAsync();

    [RelayCommand]
    private async Task LoadCatalogAsync(bool forceRefresh)
    {
        if (_catalog is null) return;

        IsLoadingCatalog = true;
        CatalogErrorMessage = null;
        try
        {
            var groups = await _catalog.FetchAsync(forceRefresh);
            await PopulateAvailableAsync(groups);
            UpdateUpdateBanner(groups);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load llama.cpp catalog");
            CatalogErrorMessage = ex.Message;
        }
        finally
        {
            IsLoadingCatalog = false;
        }
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (_catalog is null) return;
        IsCheckingForUpdates = true;
        try
        {
            await LoadCatalogAsync(forceRefresh: true);
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    [RelayCommand]
    private async Task InstallVariantAsync(LlamaServerVariantRowVm? row)
    {
        if (row is null || _installer is null) return;

        IsInstallInProgress = true;
        CatalogErrorMessage = null;
        try
        {
            var install = await _installer.InstallAsync(row.Variant, progress: null);
            await SelectIfNoServerWorksAsync(install);
            await ReloadInstalledAndActiveAsync();
            // Reflect the newly-installed item in the Available list (badge it as installed).
            await RecomputeAvailableInstalledFlagsAsync();
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Install of {Asset} cancelled", row.AssetName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Install of {Asset} failed", row.AssetName);
            CatalogErrorMessage = ex.Message;
        }
        finally
        {
            IsInstallInProgress = false;
        }
    }

    /// <summary>
    /// Makes a build that was just installed the active one when the current
    /// configuration has no server that could start (ADR-079): the first
    /// install on a machine, or one made after the selected build was removed.
    /// A configuration that works is left alone, a manual folder included, so
    /// installing a second build side by side changes nothing until the user
    /// picks it.
    /// </summary>
    /// <remarks>
    /// Never throws: the build is on disk either way, and a failure here must
    /// not keep it out of the Installed list.
    /// </remarks>
    private async Task SelectIfNoServerWorksAsync(LlamaServerInstall install)
    {
        if (_registry is null)
            return;

        try
        {
            if (await HasLaunchableServerAsync())
                return;

            await _registry.SetActiveAsync(install.Id, LlamaServerSource.Managed);
            _logger.LogInformation(
                "Selected llama-server install {Id}: the configuration had no server that could start", install.Id);
            await UnloadRecognizerAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not select llama-server install {Id} after installing it", install.Id);
        }
    }

    /// <summary>
    /// Whether the executable a recording would launch exists. The same rule
    /// the recognizer follows: the active managed install, otherwise the saved
    /// manual folder, whatever the selector says.
    /// </summary>
    private async Task<bool> HasLaunchableServerAsync()
    {
        var active = await _registry!.GetActiveAsync();
        var folder = active is { Source: LlamaServerSource.Managed }
            ? active.AbsolutePath
            : await _settings.GetAsync<string>(SettingsKeys.LlamaCppServerFolder);

        if (string.IsNullOrWhiteSpace(folder))
            return false;

        var executable = OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server";
        return File.Exists(Path.Combine(folder.Trim(), executable));
    }

    [RelayCommand]
    private async Task UninstallInstallAsync(LlamaServerInstallRowVm? row)
    {
        if (row is null || _installer is null) return;

        IsUninstallInProgress = true;
        try
        {
            await _installer.UninstallAsync(row.Id);
            await ReloadInstalledAndActiveAsync();
            await RecomputeAvailableInstalledFlagsAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Uninstall of {Id} failed", row.Id);
            CatalogErrorMessage = ex.Message;
        }
        finally
        {
            IsUninstallInProgress = false;
        }
    }

    [RelayCommand]
    private async Task SetActiveManagedAsync(LlamaServerInstallRowVm? row)
    {
        if (row is null || _registry is null) return;
        await _registry.SetActiveAsync(row.Id, LlamaServerSource.Managed);
        await UnloadRecognizerAsync();
        await ReloadInstalledAndActiveAsync();
    }

    [RelayCommand]
    private async Task SetActiveManualAsync()
    {
        if (_registry is null) return;

        // Checked against the *saved* folder, not the box: switching on unsaved
        // text would activate a manual install the recognizer cannot see.
        if (string.IsNullOrWhiteSpace(ManualFolderPath))
        {
            SetAppError(AppErrorLabel.ManualFolderRequired);
            await ReloadInstalledAndActiveAsync();
            return;
        }

        _appErrorLabel = AppErrorLabel.None;
        ErrorMessage = null;
        await _registry.SetActiveAsync(installId: null, LlamaServerSource.Manual);
        await UnloadRecognizerAsync();
        await ReloadInstalledAndActiveAsync();
    }

    // --- Helpers ---

    private async Task ReloadInstalledAndActiveAsync()
    {
        if (_registry is null) return;

        var installs = await _registry.ListManagedAsync();
        var active = await _registry.GetActiveAsync();
        var activeId = active?.Source == LlamaServerSource.Managed ? active.Id : null;
        var rows = installs
            .Select(i => new LlamaServerInstallRowVm(i, isActive: i.Id == activeId))
            .ToList();

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Installed.Clear();
            foreach (var row in rows)
                Installed.Add(row);

            IsManagedActive = active is { Source: LlamaServerSource.Managed };
            IsManualActive = active is { Source: LlamaServerSource.Manual };
            ActiveManagedInstall = IsManagedActive
                ? rows.FirstOrDefault(r => r.IsActive)
                : null;

            RefreshUpdateAvailable();
            RefreshRunningManagedInstall();
        });
    }

    private async Task PopulateAvailableAsync(IReadOnlyList<LlamaServerReleaseGroup> groups)
    {
        var installedIds = Installed.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var rows = new List<LlamaServerVariantRowVm>();
        foreach (var group in groups)
        {
            foreach (var variant in group.Variants)
            {
                var id = LlamaServerInstaller.BuildInstallId(variant);
                rows.Add(new LlamaServerVariantRowVm(
                    variant, alreadyInstalled: installedIds.Contains(id), group.ReleaseVersion));
            }
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Available.Clear();
            foreach (var row in rows)
                Available.Add(row);
        });
    }

    private async Task RecomputeAvailableInstalledFlagsAsync()
    {
        var installedIds = Installed.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var rebuilt = Available
            .Select(v => new LlamaServerVariantRowVm(
                v.Variant,
                alreadyInstalled: installedIds.Contains(LlamaServerInstaller.BuildInstallId(v.Variant)),
                v.ReleaseVersion))
            .ToList();

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Available.Clear();
            foreach (var row in rebuilt)
                Available.Add(row);
        });
    }

    /// <summary>
    /// The banner announces the build upstream released when the catalog knows
    /// it (ADR-074), and otherwise the newest build, as it did before.
    /// </summary>
    private void UpdateUpdateBanner(IReadOnlyList<LlamaServerReleaseGroup> groups)
    {
        var released = groups.FirstOrDefault(g => g.ReleaseVersion is not null);
        _latestAvailableIsRelease = released is not null;
        LatestAvailableBuild = (released ?? groups.FirstOrDefault())?.Build;
        RefreshUpdateAvailable();
    }

    private void RefreshUpdateAvailable()
    {
        var latest = LatestAvailableBuild;
        if (string.IsNullOrEmpty(latest))
        {
            IsUpdateAvailable = false;
            return;
        }

        // The released build is usually older than the newest nightly, so an
        // exact match is the wrong test: someone who installed a later nightly
        // is not behind, and offering them the release would be a downgrade.
        if (_latestAvailableIsRelease
            && LlamaServerReleaseGroup.TryParseBuildNumber(latest, out var releasedNumber))
        {
            IsUpdateAvailable = !Installed.Any(i =>
                LlamaServerReleaseGroup.TryParseBuildNumber(i.Build, out var installedNumber)
                && installedNumber >= releasedNumber);
            return;
        }

        // Hide the banner if any installed variant already matches the latest build,
        // regardless of backend (CPU / Vulkan / CUDA) — the user has the latest.
        var hasLatest = Installed.Any(i =>
            string.Equals(i.Build, latest, StringComparison.Ordinal));
        IsUpdateAvailable = !hasLatest;
    }

    private void RefreshRunningManagedInstall()
    {
        if (!IsConnected)
        {
            RunningManagedInstall = null;
            return;
        }

        var build = ExtractBuildPrefix(BuildInfo);
        if (string.IsNullOrEmpty(build))
        {
            RunningManagedInstall = null;
            return;
        }

        // Match the running server's build against Installed. If exactly one entry
        // shares that build we can identify the backend too; otherwise the backend
        // is ambiguous so we leave RunningManagedInstall null and only the /props
        // build readout below describes the running server.
        var matches = Installed
            .Where(i => string.Equals(i.Build, build, StringComparison.Ordinal))
            .ToList();
        RunningManagedInstall = matches.Count == 1 ? matches[0] : null;
    }

    private static string? ExtractBuildPrefix(string? buildInfo)
    {
        if (string.IsNullOrWhiteSpace(buildInfo))
            return null;
        // build_info from /props looks like "b9204-726704a16" or sometimes just "b9204".
        var dash = buildInfo.IndexOf('-');
        return dash > 0 ? buildInfo[..dash] : buildInfo;
    }

    private async Task UnloadRecognizerAsync()
    {
        if (_recognizer is not { IsReady: true })
            return;

        _logger.LogInformation("Unloading speech recognizer after settings change");
        await _recognizer.UnloadAsync();
    }

    private void ClearServerProps()
    {
        ModelAlias = null;
        ModelPath = null;
        AudioSupported = false;
        BuildInfo = null;
    }

    private sealed class DesignSettingsService : ISettingsService
    {
        public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult<T?>(default);

        public Task SetAsync<T>(string key, T value, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
