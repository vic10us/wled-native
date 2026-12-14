using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WledNative.App.Converters;
using WledNative.App.Services;
using WledNative.Core.Api;
using WledNative.Core.Models;

namespace WledNative.App.ViewModels;

/// <summary>Everything the UI shows and controls for one WLED device.</summary>
public sealed partial class DeviceViewModel : ObservableObject, IAsyncDisposable
{
    /// <summary>After a local change, incoming state is held back briefly so sliders don't jump while dragging.</summary>
    private static readonly TimeSpan EchoHold = TimeSpan.FromMilliseconds(700);

    private readonly WledDevice _device;
    private bool _applying;
    private DateTime _lastLocalChange;
    private DispatcherTimer? _deferredApply;
    private List<EffectItemViewModel> _allEffects = [];
    private List<PaletteItemViewModel> _allPalettes = [];

    public static IReadOnlyList<Color> QuickColors { get; } =
    [
        Color.Parse("#FF0000"), Color.Parse("#FFA000"), Color.Parse("#FFC800"), Color.Parse("#FFE0A0"),
        Color.Parse("#FFFFFF"), Color.Parse("#000000"), Color.Parse("#FF00FF"), Color.Parse("#0000FF"),
        Color.Parse("#00FFC8"), Color.Parse("#08FF00"),
    ];

    public static IReadOnlyList<string> NightlightModes { get; } = ["Instant", "Fade", "Color fade", "Sunrise"];
    public static IReadOnlyList<string> LiveOverrideModes { get; } = ["Off", "Until live data ends", "Until reboot"];

    public DeviceViewModel(string host, string? savedName, string? mac)
    {
        Host = host;
        Name = savedName ?? host;
        Mac = mac;
        _device = new WledDevice(host);
        _device.Updated += _ => Dispatcher.UIThread.Post(OnDeviceUpdated);
        _device.StatusChanged += d => Dispatcher.UIThread.Post(() => Status = d.Status);
        _device.CatalogLoaded += _ => Dispatcher.UIThread.Post(OnCatalogLoaded);
        _device.PresetsChanged += _ => Dispatcher.UIThread.Post(OnPresetsChanged);
        _device.LiveFrameReceived += (_, f) => Dispatcher.UIThread.Post(() => OnRealFrame(f), DispatcherPriority.Background);

        EffectParams =
        [
            new("sx", SendSeg), new("ix", SendSeg), new("c1", SendSeg), new("c2", SendSeg), new("c3", SendSeg),
        ];
        EffectOptions = [new("o1", SendSeg), new("o2", SendSeg), new("o3", SendSeg)];
        ColorSlots = [new() { Index = 0, IsSelected = true, Label = "Fx" }, new() { Index = 1, Label = "Bg" }, new() { Index = 2, Label = "Cs" }];
        SelectedSlot = ColorSlots[0];
    }

    public WledDevice Device => _device;
    public string Host { get; }
    public string? Mac { get; private set; }

    public event Action<DeviceViewModel>? Changed;

    // ---- connection / identity ----
    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsOnline), nameof(StatusText))]
    public partial ConnectionStatus Status { get; set; } = ConnectionStatus.Connecting;
    [ObservableProperty] public partial bool IsChecked { get; set; }
    /// <summary>This device's page is open (sidebar highlight).</summary>
    [ObservableProperty] public partial bool IsCurrent { get; set; }
    /// <summary>Room this light belongs to on the Home screen; null/empty = "Other lights".</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SceneName))] public partial string? Room { get; set; }
    [ObservableProperty] public partial bool HasState { get; set; }
    public bool IsOnline => Status is ConnectionStatus.Online or ConnectionStatus.Polling;
    public string StatusText => Status switch
    {
        ConnectionStatus.Online => "Connected",
        ConnectionStatus.Polling => "Connected (HTTP polling)",
        ConnectionStatus.Connecting => "Connecting…",
        _ => "Offline" + (string.IsNullOrEmpty(_device.LastError) ? "" : $" — {_device.LastError}"),
    };

    // ---- master ----
    [ObservableProperty] public partial bool On { get; set; }
    [ObservableProperty] public partial int Brightness { get; set; }
    [ObservableProperty] public partial decimal TransitionSeconds { get; set; }
    [ObservableProperty] public partial LiveFrame? LiveFrame { get; set; }
    [ObservableProperty] public partial bool HasWhite { get; set; }
    [ObservableProperty] public partial bool HasCct { get; set; }
    [ObservableProperty] public partial bool HasRgb { get; set; } = true;
    [ObservableProperty] public partial bool Is2D { get; set; }
    [ObservableProperty] public partial string Subtitle { get; set; } = "";

    partial void OnOnChanged(bool value) => Local(new JsonObject { ["on"] = value });
    partial void OnBrightnessChanged(int value) => Local(new JsonObject { ["bri"] = value }, throttle: true);
    partial void OnTransitionSecondsChanged(decimal value) => Local(new JsonObject { ["transition"] = (int)Math.Round(value * 10) });

    [RelayCommand] private void TogglePower() => On = !On;

    // ---- colors ----
    public ObservableCollection<ColorSlotViewModel> ColorSlots { get; }
    [ObservableProperty] public partial ColorSlotViewModel SelectedSlot { get; set; }
    [ObservableProperty] public partial Color EditorColor { get; set; } = Colors.White;
    [ObservableProperty] public partial int EditorWhite { get; set; }
    [ObservableProperty] public partial int Cct { get; set; } = 127;

    [RelayCommand]
    private void SelectSlot(ColorSlotViewModel slot)
    {
        foreach (var s in ColorSlots) s.IsSelected = s == slot;
        SelectedSlot = slot;
        Applying(() => { EditorColor = slot.Color; EditorWhite = slot.White; });
    }

    [RelayCommand] private void SetQuickColor(Color c) => EditorColor = c;

    [RelayCommand]
    private void RandomColor() => EditorColor = new HsvColor(1, Random.Shared.Next(360), 1, 1).ToRgb();

    partial void OnEditorColorChanged(Color value)
    {
        if (Muted) return;
        SelectedSlot.Color = value;
        SendSlotColor();
    }

    partial void OnEditorWhiteChanged(int value)
    {
        if (Muted) return;
        SelectedSlot.White = (byte)value;
        SendSlotColor();
    }

    partial void OnCctChanged(int value)
    {
        foreach (var slot in ColorSlots) slot.Cct = SlotCct;
        RefreshDynamicPalettes();
        if (!Muted) SendSeg("cct", value);
    }

    /// <summary>White balance used to draw the white channel; neutral when the strip has no CCT control.</summary>
    internal int? SlotCct => HasCct ? Cct : null;

    private void SendSlotColor()
    {
        var slot = SelectedSlot;
        var col = new JsonArray();
        for (var i = 0; i < 3; i++)
            col.Add(i == slot.Index ? slot.Color.ToWled(slot.White).ToJson(HasWhite) : new JsonArray());
        SendSeg("col", col);
        RefreshDynamicPalettes();
    }

    // ---- effects ----
    public ObservableCollection<EffectItemViewModel> Effects { get; } = [];
    public ObservableCollection<EffectParamViewModel> EffectParams { get; }
    public ObservableCollection<EffectParamViewModel> EffectOptions { get; }
    [ObservableProperty] public partial EffectItemViewModel? SelectedEffect { get; set; }
    [ObservableProperty] public partial string EffectFilter { get; set; } = "";
    [ObservableProperty] public partial bool ShowPalette { get; set; } = true;
    partial void OnEffectFilterChanged(string value) => FilterEffects();

    partial void OnSelectedEffectChanged(EffectItemViewModel? oldValue, EffectItemViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is null) return;
        newValue.IsSelected = true;
        UpdateEffectControls(newValue.Info.Metadata);
        UpdateSuggestedPalettes(newValue);
        if (!Muted) SendSeg("fx", newValue.Id);
    }

    public string EffectName(int id) => id >= 0 && id < _device.Effects.Count ? _device.Effects[id].Name : $"FX {id}";

    private void FilterEffects()
    {
        var f = EffectFilter.Trim();
        var keep = SelectedEffect;
        // Searching looks across every family; otherwise show the chosen family.
        var items = _allEffects.Where(e => Visible(e) && (f.Length > 0
            ? e.Name.Contains(f, StringComparison.OrdinalIgnoreCase) || e.Description.Contains(f, StringComparison.OrdinalIgnoreCase)
            : SelectedFamily switch { "all" => true, "favorites" => e.IsFavorite, var fam => e.Family == fam }));
        FamilyTitle = f.Length > 0 ? $"Results for “{f}”" : Families.FirstOrDefault(c => c.Id == SelectedFamily)?.Label ?? "All effects";
        foreach (var c in Families) c.IsSelected = f.Length == 0 && c.Id == SelectedFamily;
        Applying(() =>
        {
            Effects.Clear();
            foreach (var e in items) Effects.Add(e);
            SelectedEffect = keep is not null && Effects.Contains(keep) ? keep : SelectedEffect;
        });
    }

    private void UpdateEffectControls(EffectMetadata m)
    {
        // Intermediate shows speed and intensity; Pro shows every slider and option the effect has.
        var pro = IsPro;
        for (var i = 0; i < 5; i++)
        {
            EffectParams[i].Label = m.Sliders[i] ?? "";
            EffectParams[i].IsVisible = m.Sliders[i] is not null && (pro || i < 2);
        }
        for (var i = 0; i < 3; i++)
        {
            EffectOptions[i].Label = m.Options[i] ?? "";
            EffectOptions[i].IsVisible = m.Options[i] is not null && pro;
            ColorSlots[i].Label = m.Colors[i] ?? EffectMetadata.DefaultColorLabels[i];
            ColorSlots[i].IsVisible = m.Colors[i] is not null;
        }
        // Effects without metadata (e.g. Solid) default to "uses palette"; the catalog knows better.
        ShowPalette = m.UsesPalette && !(SelectedEffect is { } sel && Catalog.Find(sel.Name) is { Palettes.Count: 0 });
    }

    // ---- palettes ----
    public ObservableCollection<PaletteItemViewModel> Palettes { get; } = [];
    [ObservableProperty] public partial PaletteItemViewModel? SelectedPalette { get; set; }
    [ObservableProperty] public partial string PaletteFilter { get; set; } = "";

    partial void OnPaletteFilterChanged(string value)
    {
        var f = value.Trim();
        var keep = SelectedPalette;
        Applying(() =>
        {
            Palettes.Clear();
            foreach (var p in _allPalettes.Where(p => f.Length == 0 || p.Name.Contains(f, StringComparison.OrdinalIgnoreCase)))
                Palettes.Add(p);
            SelectedPalette = keep is not null && Palettes.Contains(keep) ? keep : SelectedPalette;
        });
    }

    partial void OnSelectedPaletteChanged(PaletteItemViewModel? oldValue, PaletteItemViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is null) return;
        newValue.IsSelected = true;
        if (!Muted) SendSeg("pal", newValue.Id);
    }

    private void RefreshDynamicPalettes()
    {
        var slots = ColorSlots.Select(s => s.Color.ToWled(s.White)).ToList();
        foreach (var p in _allPalettes.Where(p => p.HasDynamicStops))
            p.Preview = ColorUtil.GradientFor(p.Info.Stops, slots);
    }

    // ---- segments ----
    public ObservableCollection<SegmentViewModel> Segments { get; } = [];
    [ObservableProperty] public partial int MaxSegments { get; set; } = 16;
    [ObservableProperty] public partial int LedCount { get; set; }

    [RelayCommand]
    private void AddSegment()
    {
        var state = CurrentState;
        if (state is null) return;
        var id = Enumerable.Range(0, MaxSegments).FirstOrDefault(i => state.Segments.All(s => s.Id != i), -1);
        if (id < 0) return;
        var lastStop = state.Segments.Count > 0 ? state.Segments.Max(s => s.Stop) : 0;
        var start = lastStop < LedCount ? lastStop : 0;
        var o = new JsonObject { ["id"] = id, ["start"] = start, ["stop"] = LedCount, ["sel"] = false };
        if (Is2D) { o["startY"] = 0; o["stopY"] = _device.Info?.Leds.Matrix?.Height ?? 1; o["stop"] = _device.Info?.Leds.Matrix?.Width ?? LedCount; o["start"] = 0; }
        _ = SafeSend(new JsonObject { ["seg"] = new JsonArray(o) });
    }

    [RelayCommand] private void SelectAllSegments() => SetAllSegments("sel", true);
    [RelayCommand] private void SelectNoSegments() => SetAllSegments("sel", false);

    private void SetAllSegments(string key, bool value)
    {
        var arr = new JsonArray();
        foreach (var s in Segments) arr.Add(new JsonObject { ["id"] = s.Id, [key] = value });
        _ = SafeSend(new JsonObject { ["seg"] = arr });
    }

    internal void SendSegmentById(int id, JsonObject values, bool immediate = false)
    {
        if (Muted) return;
        values["id"] = id;
        var patch = new JsonObject { ["seg"] = new JsonArray(values) };
        if (Hold(patch)) return;
        _lastLocalChange = DateTime.UtcNow;
        if (immediate || !values.ContainsKey("bri")) _ = SafeSend(patch);
        else _device.Patch(patch);
    }

    // ---- presets & playlists ----
    public ObservableCollection<PresetViewModel> Presets { get; } = [];
    public ObservableCollection<PresetViewModel> QuickLoadPresets { get; } = [];
    [ObservableProperty] public partial int ActivePresetId { get; set; } = -1;
    [ObservableProperty] public partial int ActivePlaylistId { get; set; } = -1;
    [ObservableProperty] public partial string NewPresetName { get; set; } = "";
    [ObservableProperty] public partial string NewPresetQuickLoad { get; set; } = "";
    [ObservableProperty] public partial decimal NewPresetId { get; set; } = 1;
    [ObservableProperty] public partial bool NewPresetIncludeBrightness { get; set; } = true;
    [ObservableProperty] public partial bool NewPresetSaveSegmentBounds { get; set; } = true;
    [ObservableProperty] public partial bool NewPresetSelectedOnly { get; set; }
    [ObservableProperty] public partial PlaylistEditorViewModel? PlaylistEditor { get; set; }

    [RelayCommand]
    private Task ApplyPreset(PresetViewModel p)
    {
        RecordHistory();
        return SafeSend(new JsonObject { ["ps"] = p.Id });
    }

    /// <summary>Effect thumbnail: its best palette's real colors when known, else a family impression.</summary>
    private IBrush EffectPreview(EffectInfo e, WledNative.Core.Catalog.EffectEntry? entry, string family)
    {
        if (e.Metadata.UsesPalette && entry is { Palettes.Count: > 0 })
        {
            var pal = _device.Palettes.FirstOrDefault(p => string.Equals(p.Name, entry.Palettes[0], StringComparison.OrdinalIgnoreCase));
            if (pal is { Stops.Count: > 1 } && pal.Stops.All(s => s.Reference is null)) return ColorUtil.GradientFor(pal.Stops, []);
        }
        return PreviewBrushes.ForFamily(family);
    }

    [RelayCommand]
    private async Task SavePreset()
    {
        var id = (int)NewPresetId;
        if (id is < 1 or > 250) return;
        var o = new JsonObject
        {
            ["psave"] = id,
            ["n"] = string.IsNullOrWhiteSpace(NewPresetName) ? $"Preset {id}" : NewPresetName.Trim(),
            ["ib"] = NewPresetIncludeBrightness,
            ["sb"] = NewPresetSaveSegmentBounds,
            ["sc"] = NewPresetSelectedOnly,
        };
        if (!string.IsNullOrWhiteSpace(NewPresetQuickLoad)) o["ql"] = NewPresetQuickLoad.Trim();
        await SafeSend(o);
        NewPresetName = "";
        NewPresetQuickLoad = "";
        await Task.Delay(400);
        await _device.ReloadPresetsAsync();
    }

    /// <summary>Overwrites an existing preset with the current state, keeping its name and quick-load label.</summary>
    [RelayCommand]
    private async Task UpdatePreset(PresetViewModel p)
    {
        var o = new JsonObject { ["psave"] = p.Id, ["n"] = p.Preset.Name, ["ib"] = true, ["sb"] = true, ["o"] = true };
        if (p.HasQuickLoad) o["ql"] = p.QuickLoad;
        await SafeSend(o);
        await Task.Delay(400);
        await _device.ReloadPresetsAsync();
    }

    [RelayCommand]
    private async Task DeletePreset(PresetViewModel p)
    {
        await SafeSend(new JsonObject { ["pdel"] = p.Id });
        await Task.Delay(400);
        await _device.ReloadPresetsAsync();
    }

    [RelayCommand] private Task ReloadPresets() => _device.ReloadPresetsAsync();

    [RelayCommand] private Task StopPlaylist() => SafeSend(new JsonObject { ["pl"] = -1 });

    [RelayCommand]
    private void NewPlaylist() =>
        PlaylistEditor = new PlaylistEditorViewModel(Presets, NextFreePresetId(), null, SavePlaylist, () => PlaylistEditor = null);

    [RelayCommand]
    private void EditPlaylist(PresetViewModel p) =>
        PlaylistEditor = new PlaylistEditorViewModel(Presets, p.Id, p.Preset, SavePlaylist, () => PlaylistEditor = null);

    private async Task SavePlaylist(PlaylistEditorViewModel ed)
    {
        var pl = ed.ToPlaylist();
        if (pl.Entries.Count == 0 || ed.Id is < 1 or > 250) return;
        await SafeSend(new JsonObject { ["psave"] = ed.Id, ["n"] = ed.Name, ["on"] = true, ["playlist"] = pl.ToJson(), ["o"] = true });
        PlaylistEditor = null;
        await Task.Delay(400);
        await _device.ReloadPresetsAsync();
    }

    private int NextFreePresetId()
    {
        for (var i = 1; i <= 250; i++) if (Presets.All(p => p.Id != i)) return i;
        return 250;
    }

    // ---- nightlight, sync, live ----
    [ObservableProperty] public partial bool NightlightOn { get; set; }
    [ObservableProperty] public partial decimal NightlightDuration { get; set; } = 60;
    [ObservableProperty] public partial int NightlightMode { get; set; } = 1;
    [ObservableProperty] public partial int NightlightTarget { get; set; }
    [ObservableProperty] public partial string NightlightRemaining { get; set; } = "";
    [ObservableProperty] public partial bool SyncSend { get; set; }
    [ObservableProperty] public partial bool SyncReceive { get; set; }
    [ObservableProperty] public partial bool IsLive { get; set; }
    [ObservableProperty] public partial string LiveSource { get; set; } = "";
    [ObservableProperty] public partial int LiveOverride { get; set; }

    partial void OnNightlightOnChanged(bool value) => SendNightlight();
    partial void OnNightlightDurationChanged(decimal value) => SendNightlight();
    partial void OnNightlightModeChanged(int value) => SendNightlight();
    partial void OnNightlightTargetChanged(int value) => SendNightlight(throttle: true);

    private void SendNightlight(bool throttle = false) => Local(new JsonObject
    {
        ["nl"] = new JsonObject
        {
            ["on"] = NightlightOn,
            ["dur"] = (int)Math.Clamp(NightlightDuration, 1, 255),
            ["mode"] = Math.Max(0, NightlightMode),
            ["tbri"] = NightlightTarget,
        },
    }, throttle);

    partial void OnSyncSendChanged(bool value) => Local(new JsonObject { ["udpn"] = new JsonObject { ["send"] = value } });
    partial void OnSyncReceiveChanged(bool value) => Local(new JsonObject { ["udpn"] = new JsonObject { ["recv"] = value } });
    partial void OnLiveOverrideChanged(int value) => Local(new JsonObject { ["lor"] = Math.Max(0, value) });

    // ---- info & maintenance ----
    public ObservableCollection<InfoRow> InfoRows { get; } = [];

    [RelayCommand] private Task Reboot() => SafeAction(() => _device.Client.RebootAsync());
    [RelayCommand] private Task SyncTime() => SafeAction(() => _device.Client.SyncTimeAsync(DateTimeOffset.Now));

    [RelayCommand]
    private void OpenWebUi(string? path)
    {
        var uri = new Uri(_device.Client.BaseUri, path ?? "");
        try { Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true }); }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    // ---- plumbing ----
    public void Start() => _device.Start();
    public void SetLiveView(bool enabled)
    {
        _previewWanted = enabled;
        if (!enabled) LiveFrame = null;
        _device.SetLiveView(enabled);
        UpdateSimulation();
    }

    private void Applying(Action a)
    {
        var prev = _applying;
        _applying = true;
        try { a(); } finally { _applying = prev; }
    }

    /// <summary>
    /// True when a UI-originated change must not be sent: while applying device state, and before the first
    /// state arrived (controls coerce their defaults, e.g. a brightness slider with Minimum=1, on first bind).
    /// </summary>
    private bool Muted => _applying || !HasState;

    private void Local(JsonObject patch, bool throttle = false)
    {
        if (Muted || Hold(patch)) return;
        _lastLocalChange = DateTime.UtcNow;
        if (throttle) _device.Patch(patch);
        else _ = SafeSend(patch);
    }

    /// <summary>Sends a value to all selected segments (WLED applies a non-array "seg" to selected segments).</summary>
    private void SendSeg(string key, JsonNode value)
    {
        if (Muted) return;
        var patch = new JsonObject { ["seg"] = new JsonObject { [key] = value } };
        if (Hold(patch)) return;
        _lastLocalChange = DateTime.UtcNow;
        _device.Patch(patch);
    }

    /// <summary>Sends a whole segment-look patch to all selected segments.</summary>
    internal Task SendLook(JsonObject seg) => SafeSend(new JsonObject { ["seg"] = seg });

    /// <summary>Queues a change (merged with others for a moment), or keeps it in the app while trying.</summary>
    internal void PatchThrottled(JsonObject patch) { if (!Hold(patch)) _device.Patch(patch); }

    internal Task SafeSend(JsonObject patch) => Hold(patch) ? Task.CompletedTask : SafeAction(() => _device.SendAsync(patch));

    private static async Task SafeAction(Func<Task> a)
    {
        try { await a(); }
        catch (Exception ex) { Debug.WriteLine($"WLED command failed: {ex.Message}"); ErrorLog.Write("Command to light", ex); }
    }

    /// <summary>The segment whose values the controls display: first selected, else the main segment.</summary>
    public Segment? FocusSegment
    {
        get
        {
            var st = CurrentState;
            if (st is null || st.Segments.Count == 0) return null;
            return st.Segments.FirstOrDefault(s => s.Selected)
                   ?? st.Segments.FirstOrDefault(s => s.Id == st.MainSegment)
                   ?? st.Segments[0];
        }
    }

    private void OnDeviceUpdated()
    {
        var since = DateTime.UtcNow - _lastLocalChange;
        if (since < EchoHold)
        {
            _deferredApply ??= new DispatcherTimer(EchoHold - since, DispatcherPriority.Normal, (_, _) =>
            {
                _deferredApply?.Stop();
                _deferredApply = null;
                OnDeviceUpdated();
            });
            _deferredApply.Start();
            return;
        }
        Applying(ApplyFromDevice);
        Changed?.Invoke(this);
    }

    private void ApplyFromDevice()
    {
        var st = CurrentState;
        var info = _device.Info;
        if (info is not null)
        {
            Name = info.Name;
            Mac ??= info.Mac;
            HasWhite = info.Leds.HasWhite;
            HasCct = info.Leds.HasCct;
            foreach (var slot in ColorSlots) slot.Cct = SlotCct;
            HasRgb = info.Leds.HasRgb || !info.Leds.HasWhite;
            Is2D = info.Is2D;
            LedCount = info.Leds.Count;
            MaxSegments = info.Leds.MaxSegments;
            IsLive = info.Live;
            LiveSource = info.Live ? $"{info.LiveMode} from {info.LiveIp}" : "";
            Subtitle = $"{info.Leds.Count} LEDs · {info.Leds.Fps} fps · {info.Leds.Power} mA · v{info.Version}";
            UpdateInfoRows(info);
        }
        if (st is null) return;
        HasState = true;

        On = st.On;
        Brightness = st.Brightness;
        TransitionSeconds = st.Transition / 10m;
        ActivePresetId = st.PresetId;
        ActivePlaylistId = st.PlaylistId;
        LiveOverride = st.LiveOverride;
        foreach (var p in Presets) p.IsActive = p.Id == st.PresetId || p.Id == st.PlaylistId;

        if (st.Nightlight is { } nl)
        {
            NightlightOn = nl.On;
            NightlightDuration = Math.Clamp(nl.Duration, 1, 255);
            NightlightMode = nl.Mode;
            NightlightTarget = nl.TargetBrightness;
            NightlightRemaining = nl.On && nl.Remaining > 0 ? $"{nl.Remaining / 60}:{nl.Remaining % 60:00} remaining" : "";
        }
        if (st.UdpSync is { } u) { SyncSend = u.Send; SyncReceive = u.Receive; }

        // Segments: update in place to keep the list stable.
        var is2D = Is2D;
        foreach (var s in st.Segments)
        {
            var vm = Segments.FirstOrDefault(x => x.Id == s.Id);
            if (vm is null) Segments.Add(new SegmentViewModel(this, s));
            else vm.Update(s, is2D);
        }
        for (var i = Segments.Count - 1; i >= 0; i--)
            if (st.Segments.All(s => s.Id != Segments[i].Id)) Segments.RemoveAt(i);

        var seg = FocusSegment;
        if (seg is null) return;
        for (var i = 0; i < 3; i++)
        {
            var c = i < seg.Colors.Count ? seg.Colors[i] : WledColor.Black;
            ColorSlots[i].Color = c.ToAvalonia();
            ColorSlots[i].White = c.W;
        }
        EditorColor = SelectedSlot.Color;
        EditorWhite = SelectedSlot.White;
        Cct = seg.Cct;
        RefreshDynamicPalettes();
        CurrentBrush = DescribeBrush();

        var fx = _allEffects.FirstOrDefault(e => e.Id == seg.Effect);
        if (fx is not null)
        {
            if (!Effects.Contains(fx)) { EffectFilter = ""; }
            SelectedEffect = fx;
            UpdateEffectControls(fx.Info.Metadata);
        }
        int[] vals = [seg.Speed, seg.Intensity, seg.Custom1, seg.Custom2, seg.Custom3];
        bool[] opts = [seg.Option1, seg.Option2, seg.Option3];
        for (var i = 0; i < 5; i++) { EffectParams[i].Suppress = true; EffectParams[i].Value = vals[i]; EffectParams[i].Suppress = false; }
        for (var i = 0; i < 3; i++) { EffectOptions[i].Suppress = true; EffectOptions[i].IsChecked = opts[i]; EffectOptions[i].Suppress = false; }

        var pal = _allPalettes.FirstOrDefault(p => p.Id == seg.Palette);
        if (pal is not null)
        {
            if (!Palettes.Contains(pal)) PaletteFilter = "";
            SelectedPalette = pal;
        }
    }

    private void UpdateInfoRows(WledInfo i)
    {
        var up = TimeSpan.FromSeconds(i.Uptime);
        var rows = new List<InfoRow>
        {
            new("Name", i.Name),
            new("Version", $"{i.Version} (build {i.BuildId})"),
            new("Product", string.Join(" ", new[] { i.Brand, i.Product }.Where(s => !string.IsNullOrEmpty(s)))),
            new("Chip", string.Join(" · ", new[] { i.Arch, i.CpuMhz is { } mhz ? $"{mhz} MHz" : null, i.FlashMb is { } fl ? $"{fl} MB flash" : null, i.Core is { } c ? $"core {c}" : null }.Where(x => !string.IsNullOrEmpty(x)))),
            new("IP address", i.Ip ?? Host),
            new("MAC address", i.Mac ?? ""),
            new("Wi-Fi signal", $"{i.Wifi.Signal}% ({i.Wifi.Rssi} dBm) · channel {i.Wifi.Channel}"),
            new("LEDs", $"{i.Leds.Count}{(i.Is2D ? $" ({i.Leds.Matrix!.Width}×{i.Leds.Matrix.Height} matrix)" : "")} · {(i.Leds.HasWhite ? "RGBW" : "RGB")}{(i.Leds.HasCct ? " + CCT" : "")}"),
            new("Power", $"{i.Leds.Power} mA{(i.Leds.MaxPower > 0 ? $" / {i.Leds.MaxPower} mA limit" : "")}"),
            new("Frame rate", $"{i.Leds.Fps} fps"),
            new("Segments", $"max {i.Leds.MaxSegments}"),
            new("Effects / palettes", $"{i.EffectCount} / {i.PaletteCount}{(i.CustomPaletteCount > 0 ? $" + {i.CustomPaletteCount} custom" : "")}"),
            new("Free heap", $"{i.FreeHeap / 1024} kB{(i.Psram is { } ps ? $" · PSRAM free {ps / 1024} kB" : "")}"),
            new("Filesystem", i.FileSystem is { } fs ? $"{fs.UsedKb} / {fs.TotalKb} kB" : "—"),
            new("Uptime", $"{(int)up.TotalDays}d {up.Hours:00}:{up.Minutes:00}:{up.Seconds:00}"),
            new("Device time", i.Time ?? "—"),
            new("Sync UDP port", i.UdpPort.ToString()),
            new("WebSocket clients", i.WebSocketClients.ToString()),
            new("Live data", i.Live ? $"{i.LiveMode} from {i.LiveIp}" : "inactive"),
            new("Other WLED nodes", i.NodeCount.ToString()),
        };
        if (i.Usermods is { Count: > 0 } um)
            foreach (var (k, v) in um)
                rows.Add(new InfoRow(k, v is JsonArray a ? string.Join(" ", a.Select(x => x?.ToString())) : v?.ToString() ?? ""));

        // Update in place when the labels are unchanged to avoid list flicker.
        if (InfoRows.Count == rows.Count && InfoRows.Select(r => r.Label).SequenceEqual(rows.Select(r => r.Label)))
        {
            for (var k = 0; k < rows.Count; k++) if (InfoRows[k] != rows[k]) InfoRows[k] = rows[k];
        }
        else
        {
            InfoRows.Clear();
            foreach (var r in rows) InfoRows.Add(r);
        }
    }

    private void OnCatalogLoaded()
    {
        _effectMap = null;
        var slots = ColorSlots.Select(s => s.Color.ToWled(s.White)).ToList();
        _allPalettes = _device.Palettes.Select(p => new PaletteItemViewModel(p) { Preview = ColorUtil.GradientFor(p.Stops, slots, SlotCct) }).ToList();
        var info = _device.Info;
        _allEffects = _device.Effects
            .Where(e => !e.IsReserved)
            .OrderBy(e => e.Id == 0 ? 0 : 1).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Select(e =>
            {
                var entry = Catalog.Find(e.Name);
                var family = Catalog.FamilyOf(e);
                var vm = new EffectItemViewModel(e, family, entry?.Description ?? "", info.Supports(e))
                {
                    IsFavorite = _prefs.IsFavoriteEffect(e.Name),
                    Preview = EffectPreview(e, entry, family),
                };
                return vm;
            }).ToList();
        BuildFamilies();
        FilterEffects();
        OnPaletteFilterChanged(PaletteFilter);
        BuildPaletteGroups();
        BuildLooks();
        Applying(ApplyFromDevice);
    }

    private void OnPresetsChanged()
    {
        Presets.Clear();
        QuickLoadPresets.Clear();
        var activeId = CurrentState?.PresetId ?? -1;
        var activePl = CurrentState?.PlaylistId ?? -1;
        foreach (var p in _device.Presets)
        {
            var vm = new PresetViewModel(p) { IsActive = p.Id == activeId || p.Id == activePl };
            Presets.Add(vm);
            if (vm.HasQuickLoad) QuickLoadPresets.Add(vm);
        }
        NewPresetId = NextFreePresetId();
        Changed?.Invoke(this);
    }

    public ValueTask DisposeAsync()
    {
        _deferredApply?.Stop();
        return _device.DisposeAsync();
    }
}
