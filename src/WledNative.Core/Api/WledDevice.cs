using System.Text.Json.Nodes;
using WledNative.Core.Models;

namespace WledNative.Core.Api;

public enum ConnectionStatus { Connecting, Online, Polling, Offline }

/// <summary>
/// A live connection to one WLED device. Keeps state/info current via the WebSocket (falling back to HTTP
/// polling), loads the effect/palette/preset catalogs, and coalesces rapid commands such as slider drags.
/// </summary>
public sealed class WledDevice : IAsyncDisposable
{
    private static readonly TimeSpan ThrottleInterval = TimeSpan.FromMilliseconds(60);

    private readonly CancellationTokenSource _cts = new();
    private readonly object _pendingLock = new();
    private JsonObject? _pending;
    private Task? _flushTask;
    private WledSocket? _socket;
    private Task? _loop;
    private bool _liveView;
    private long _presetsModified = -1;

    public WledDevice(string host, HttpMessageHandler? handler = null)
    {
        Host = host;
        Client = new WledClient(host, handler);
    }

    public string Host { get; }
    public WledClient Client { get; }
    public ConnectionStatus Status { get; private set; } = ConnectionStatus.Connecting;
    public WledState? State { get; private set; }
    public WledInfo? Info { get; private set; }
    public IReadOnlyList<EffectInfo> Effects { get; private set; } = [];
    public IReadOnlyList<PaletteInfo> Palettes { get; private set; } = [];
    public IReadOnlyList<Preset> Presets { get; private set; } = [];
    public string? LastError { get; private set; }

    /// <summary>Raised (on a background thread) whenever new state and/or info arrives.</summary>
    public event Action<WledDevice>? Updated;
    public event Action<WledDevice>? StatusChanged;
    public event Action<WledDevice>? CatalogLoaded;
    public event Action<WledDevice>? PresetsChanged;
    public event Action<WledDevice, LiveFrame>? LiveFrameReceived;

    public void Start() => _loop ??= Task.Run(() => RunAsync(_cts.Token));

    private async Task RunAsync(CancellationToken ct)
    {
        var backoff = TimeSpan.FromSeconds(2);
        var catalogLoaded = false;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!catalogLoaded)
                {
                    var si = await Client.GetStateInfoAsync(ct);
                    if (si is not null) Apply(si);
                    await LoadCatalogAsync(ct);
                    catalogLoaded = true;
                }

                var socket = new WledSocket(Client.BaseUri);
                socket.StateInfoReceived += Apply;
                socket.LiveFrameReceived += f => LiveFrameReceived?.Invoke(this, f);
                await socket.ConnectAsync(ct);
                _socket = socket;
                SetStatus(ConnectionStatus.Online);
                backoff = TimeSpan.FromSeconds(2);
                if (_liveView) _ = socket.SendAsync(new JsonObject { ["lv"] = true }, ct);
                try { await socket.RunAsync(ct); }
                finally
                {
                    _socket = null;
                    await socket.DisposeAsync();
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }

            if (ct.IsCancellationRequested) break;

            // WebSocket unavailable: try plain HTTP so the device is still usable (e.g. WS client limit reached).
            try
            {
                var si = await Client.GetStateInfoAsync(ct);
                if (si is not null)
                {
                    Apply(si);
                    if (!catalogLoaded) { await LoadCatalogAsync(ct); catalogLoaded = true; }
                    SetStatus(ConnectionStatus.Polling);
                    await Task.Delay(TimeSpan.FromSeconds(3), ct);
                    continue;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { LastError = ex.Message; }

            SetStatus(ConnectionStatus.Offline);
            try { await Task.Delay(backoff, ct); } catch (OperationCanceledException) { break; }
            backoff = TimeSpan.FromSeconds(Math.Min(30, backoff.TotalSeconds * 2));
        }
    }

    private async Task LoadCatalogAsync(CancellationToken ct)
    {
        Effects = await Client.GetEffectsAsync(ct);
        Palettes = await Client.GetPalettesAsync(true, ct);
        CatalogLoaded?.Invoke(this);
        await ReloadPresetsAsync(ct);
    }

    public async Task ReloadPresetsAsync(CancellationToken ct = default)
    {
        try
        {
            Presets = await Client.GetPresetsAsync(ct);
            PresetsChanged?.Invoke(this);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { LastError = ex.Message; }
    }

    private void Apply(StateInfo si)
    {
        if (si.State is not null) State = si.State;
        if (si.Info is not null)
        {
            Info = si.Info;
            var pmt = si.Info.FileSystem?.PresetsModified ?? -1;
            if (_presetsModified != -1 && pmt != _presetsModified) _ = ReloadPresetsAsync(_cts.Token);
            _presetsModified = pmt;
        }
        Updated?.Invoke(this);
    }

    private void SetStatus(ConnectionStatus s)
    {
        if (Status == s) return;
        Status = s;
        StatusChanged?.Invoke(this);
    }

    /// <summary>Sends a command now (WebSocket when connected, otherwise HTTP).</summary>
    public async Task SendAsync(JsonObject patch, CancellationToken ct = default)
    {
        await FlushAsync();
        await SendNowAsync(patch, ct);
    }

    private async Task SendNowAsync(JsonObject patch, CancellationToken ct)
    {
        var socket = _socket;
        if (socket is { IsConnected: true })
        {
            try { await socket.SendAsync(patch, ct); return; }
            catch (Exception ex) when (ex is not OperationCanceledException) { LastError = ex.Message; }
        }
        var state = await Client.PostStateAsync(patch, returnState: true, ct);
        if (state is not null) Apply(new StateInfo { State = state });
    }

    /// <summary>Queues a command; rapid calls within the throttle window are deep-merged into one message.</summary>
    public void Patch(JsonObject patch)
    {
        lock (_pendingLock)
        {
            if (_pending is null) _pending = (JsonObject)patch.DeepClone();
            else JsonMerge.Into(_pending, patch);
            _flushTask ??= Task.Run(async () =>
            {
                await Task.Delay(ThrottleInterval);
                await FlushAsync();
            });
        }
    }

    private async Task FlushAsync()
    {
        JsonObject? p;
        lock (_pendingLock)
        {
            p = _pending;
            _pending = null;
            _flushTask = null;
        }
        if (p is null) return;
        try { await SendNowAsync(p, _cts.Token); }
        catch (Exception ex) { LastError = ex.Message; }
    }

    /// <summary>Enables/disables the live LED preview stream (only one client per device receives it).</summary>
    public void SetLiveView(bool enabled)
    {
        _liveView = enabled;
        var socket = _socket;
        if (socket is { IsConnected: true }) _ = socket.SendAsync(new JsonObject { ["lv"] = enabled }).ContinueWith(_ => { });
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_loop is not null) { try { await _loop; } catch { } }
        Client.Dispose();
        _cts.Dispose();
    }
}
