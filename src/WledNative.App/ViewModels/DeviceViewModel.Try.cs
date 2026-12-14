using System.Text.Json.Nodes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WledNative.App.Services;
using WledNative.Core.Api;
using WledNative.Core.Models;
using WledNative.Core.Simulation;

namespace WledNative.App.ViewModels;

/// <summary>
/// "Try in the app": changes are kept in a draft state instead of being sent, and the preview runs WLED's own
/// effect engine on that draft. Send to light applies the draft in one command; Discard goes back to the light.
/// </summary>
public sealed partial class DeviceViewModel
{
    private JsonObject? _draft;
    private WledState? _draftState;
    private DispatcherTimer? _simTimer;
    private DateTime _lastRealFrame;
    private bool _previewWanted;
    private Dictionary<int, int>? _effectMap;

    /// <summary>True while changes stay in the app instead of going to the light.</summary>
    [ObservableProperty] public partial bool IsTrying { get; set; }

    /// <summary>What the preview is showing, for its caption.</summary>
    [ObservableProperty] public partial string PreviewSource { get; set; } = "APPROXIMATE";

    /// <summary>The app can run WLED's effects itself on this computer.</summary>
    public static bool CanSimulate => WledEngine.Instance is not null;

    /// <summary>The state the controls show: the draft while trying, otherwise the light's.</summary>
    private WledState? CurrentState => IsTrying ? _draftState : _device.State;

    /// <summary>While trying, applies <paramref name="patch"/> to the draft instead of sending it. Returns true if held.</summary>
    private bool Hold(JsonObject patch)
    {
        if (!IsTrying) return false;
        if (_draft is null || _draftState is null) return true; // never let a change slip through to the light while trying
        var backup = (JsonObject)_draft.DeepClone();
        try
        {
            StatePatcher.Apply(_draft, patch, _device.Presets);
            _draftState = StatePatcher.FromJson(_draft);
        }
        catch (Exception ex)
        {
            // Keep the last good draft so one odd command can't wedge the session.
            _draft = backup;
            ErrorLog.Write($"Try in app: applying {patch.ToJsonString()}", ex);
        }
        // Refresh the controls after the current change has finished (this can be called from a property setter).
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsTrying) return;
            Applying(ApplyFromDevice);
            Changed?.Invoke(this);
        });
        return true;
    }

    [RelayCommand]
    private void StartTrying()
    {
        if (IsTrying || _device.State is null) return;
        _draft = StatePatcher.ToJson(_device.State);
        _draftState = StatePatcher.FromJson(_draft);
        IsTrying = true;
    }

    [RelayCommand]
    private async Task SendToLight()
    {
        if (!IsTrying || _draft is null) return;
        var cmd = StatePatcher.CommandFor(_draft, _device.State);
        StopTrying();
        _lastLocalChange = DateTime.UtcNow;
        await SafeAction(() => _device.SendAsync(cmd));
        await FlashToast("Sent to the light");
    }

    [RelayCommand]
    private async Task DiscardTrying()
    {
        if (!IsTrying) return;
        StopTrying();
        Applying(ApplyFromDevice);
        Changed?.Invoke(this);
        await FlashToast("Back to what the light is showing");
    }

    private void StopTrying()
    {
        IsTrying = false;
        _draft = null;
        _draftState = null;
    }

    partial void OnIsTryingChanged(bool value)
    {
        OnPropertyChanged(nameof(CardSubtitle));
        UpdateSimulation();
        if (!value && !_previewWanted) LiveFrame = null;
    }

    private async Task FlashToast(string text)
    {
        Toast = text;
        await Task.Delay(2500);
        if (Toast == text) Toast = null;
    }

    // ---- preview frames ----

    private void OnRealFrame(LiveFrame f)
    {
        _lastRealFrame = DateTime.UtcNow;
        if (IsTrying) return; // the light isn't showing the draft
        LiveFrame = f;
        PreviewSource = "LIVE FROM THE LIGHT";
    }

    /// <summary>Runs the simulation while the preview is shown and either we're trying, or the light isn't streaming.</summary>
    private void UpdateSimulation()
    {
        // Only the device on screen runs the engine: it holds one strip, so two devices would keep restarting each other's effects.
        var want = _previewWanted && CanSimulate;
        if (want && _simTimer is null)
        {
            _simTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Normal, (_, _) => SimTick());
            _simTimer.Start();
        }
        else if (!want && _simTimer is not null)
        {
            _simTimer.Stop();
            _simTimer = null;
        }
        if (!want) PreviewSource = "APPROXIMATE";
    }

    private void SimTick()
    {
        var realActive = DateTime.UtcNow - _lastRealFrame < TimeSpan.FromSeconds(1.5);
        if (!IsTrying && realActive) return;
        var engine = WledEngine.Instance;
        var st = CurrentState;
        if (engine is null || st is null || LedCount <= 0) return;
        var matrix = _device.Info?.Leds.Matrix;
        var (w, h) = Is2D && matrix is { Width: > 0, Height: > 0 } ? (matrix.Width, matrix.Height) : (LedCount, 1);
        try
        {
            var px = engine.Render(this, w, h, st, SimClock(), MapEffect);
            LiveFrame = new LiveFrame { Pixels = px, Width = h > 1 ? w : 0, Height = h > 1 ? h : 0 };
            PreviewSource = IsTrying ? "TRYING IN THE APP" : "SIMULATED";
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Simulated preview", ex);
            engine.Restart(); // start the engine afresh on the next frame
        }
    }

    private static readonly long ClockStart = Environment.TickCount64;

    /// <summary>Milliseconds since the app started: small, steady numbers like a freshly booted light (no 49-day wrap).</summary>
    private static uint SimClock() => (uint)(Environment.TickCount64 - ClockStart + 1000);

    /// <summary>Maps the light's effect ids to the engine's by name, in case the light runs a different WLED version.</summary>
    private int MapEffect(int id)
    {
        var engine = WledEngine.Instance;
        if (engine is null) return id;
        if (_effectMap is null && _device.Effects.Count > 0)
        {
            var byName = engine.EffectNames.Select((n, i) => (n, i)).GroupBy(x => x.n, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().i, StringComparer.OrdinalIgnoreCase);
            _effectMap = _device.Effects.Where(e => byName.ContainsKey(e.Name)).ToDictionary(e => e.Id, e => byName[e.Name]);
        }
        return _effectMap is not null && _effectMap.TryGetValue(id, out var mapped) ? mapped : id;
    }
}
