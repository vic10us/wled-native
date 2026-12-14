using System.Reflection;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Velopack;
using Velopack.Sources;

namespace WledNative.App.Services;

public enum UpdateState { Idle, Checking, Downloading, ReadyToRestart, UpToDate, NotInstalled, Error }

/// <summary>
/// Checks for, downloads and applies app updates via Velopack. Checks at startup and every few hours; a
/// downloaded update is offered as "Restart to update", and is applied on the next launch if ignored.
/// </summary>
public sealed partial class UpdateService : ObservableObject
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(4);

    private readonly UpdateManager? _manager;
    private UpdateInfo? _pending;
    private CancellationTokenSource? _loopCts;

    public UpdateService(string? updateUrlOverride)
    {
        UpdateUrl = string.IsNullOrWhiteSpace(updateUrlOverride) ? DefaultUpdateUrl : updateUrlOverride.Trim();
        CurrentVersion = typeof(UpdateService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0] ?? "dev";
        if (string.IsNullOrWhiteSpace(UpdateUrl)) { State = UpdateState.NotInstalled; return; }
        try
        {
            _manager = new UpdateManager(CreateSource(UpdateUrl));
            if (!_manager.IsInstalled)
            {
                // Running from a dev build (dotnet run / unpacked publish): updates only work in installed builds.
                State = UpdateState.NotInstalled;
                _manager = null;
            }
            else CurrentVersion = _manager.CurrentVersion?.ToString() ?? CurrentVersion;
        }
        catch (Exception ex)
        {
            State = UpdateState.Error;
            Message = ex.Message;
            _manager = null;
        }
    }

    /// <summary>Baked in at build time with <c>-p:UpdateUrl=...</c>.</summary>
    public static string? DefaultUpdateUrl =>
        typeof(UpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateUrl")?.Value;

    public string? UpdateUrl { get; }
    public string CurrentVersion { get; }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowBanner), nameof(IsReady), nameof(StatusText))]
    public partial UpdateState State { get; set; } = UpdateState.Idle;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial string? Message { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial int Progress { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial string? NewVersion { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowBanner))]
    public partial bool Dismissed { get; set; }

    public bool ShowBanner => State is UpdateState.Downloading or UpdateState.ReadyToRestart && !Dismissed;
    public bool IsReady => State == UpdateState.ReadyToRestart;
    public bool CanCheck => _manager is not null;

    public string StatusText => State switch
    {
        UpdateState.Checking => "Checking for updates…",
        UpdateState.Downloading => $"Downloading version {NewVersion}… {Progress}%",
        UpdateState.ReadyToRestart => $"Version {NewVersion} is ready. Restart to update.",
        UpdateState.UpToDate => $"Up to date (v{CurrentVersion})",
        UpdateState.NotInstalled => $"v{CurrentVersion} · updates available in installed builds",
        UpdateState.Error => $"Update check failed: {Message}",
        _ => $"v{CurrentVersion}",
    };

    internal static IUpdateSource CreateSource(string url) =>
        url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)
            ? new GithubSource(url, accessToken: null, prerelease: false)
            : Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https"
                ? new SimpleWebSource(url)
                : new SimpleFileSource(new DirectoryInfo(url));

    public void Start()
    {
        if (_manager is null) return;
        _loopCts = new CancellationTokenSource();
        _ = LoopAsync(_loopCts.Token);
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            await CheckNow();
            try { await Task.Delay(CheckInterval, ct); } catch (OperationCanceledException) { return; }
        }
    }

    [RelayCommand]
    public async Task CheckNow()
    {
        if (_manager is null || State is UpdateState.Checking or UpdateState.Downloading or UpdateState.ReadyToRestart) return;
        try
        {
            Ui(() => State = UpdateState.Checking);
            var info = await _manager.CheckForUpdatesAsync();
            if (info is null) { Ui(() => State = UpdateState.UpToDate); return; }

            Ui(() =>
            {
                NewVersion = info.TargetFullRelease.Version.ToString();
                Progress = 0;
                State = UpdateState.Downloading;
            });
            await _manager.DownloadUpdatesAsync(info, p => Ui(() => Progress = p));
            _pending = info;
            Ui(() => { State = UpdateState.ReadyToRestart; Dismissed = false; });
        }
        catch (Exception ex)
        {
            Ui(() => { Message = ex.Message; State = UpdateState.Error; });
        }
    }

    [RelayCommand]
    private void RestartNow()
    {
        if (_manager is null || _pending is null) return;
        _manager.ApplyUpdatesAndRestart(_pending.TargetFullRelease);
    }

    [RelayCommand] private void Dismiss() => Dismissed = true;

    /// <summary>On exit, apply a downloaded update silently so the next launch is already up to date.</summary>
    public void OnShutdown()
    {
        _loopCts?.Cancel();
        if (_manager is null || _pending is null) return;
        try { _manager.WaitExitThenApplyUpdates(_pending.TargetFullRelease, silent: true, restart: false); }
        catch { /* applied on next startup instead */ }
    }

    private static void Ui(Action a)
    {
        if (Dispatcher.UIThread.CheckAccess()) a();
        else Dispatcher.UIThread.Post(a);
    }
}
