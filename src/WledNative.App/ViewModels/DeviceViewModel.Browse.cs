using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WledNative.App.Converters;
using WledNative.App.Services;
using WledNative.Core.Api;
using WledNative.Core.Catalog;
using WledNative.Core.Models;
using WledNative.Core.Storage;

namespace WledNative.App.ViewModels;

/// <summary>Looks, the smart effect/palette picker, history/undo and UI-mode handling.</summary>
public sealed partial class DeviceViewModel
{
    private const int MaxHistory = 12;
    private static WledCatalog Catalog => WledCatalog.Instance;

    private UserPrefs _prefs = new(new AppSettings());
    private JsonObject? _previewRestore;
    private string? _previewing;
    private List<LookItemViewModel> _allLooks = [];
    public IReadOnlyList<LookItemViewModel> AllLooks => _allLooks;
    public IReadOnlyList<EffectItemViewModel> AllEffects => _allEffects.Where(Visible).ToList();
    public IReadOnlyList<PaletteItemViewModel> AllPalettes => _allPalettes;

    /// <summary>Second line on the Home card: what's showing, or why it's not.</summary>
    public string CardSubtitle => !IsOnline ? StatusText : IsTrying ? "Trying in the app" : !On ? "Off" : ActiveLookName ?? DescribeCurrent();

    public void AttachPrefs(UserPrefs prefs)
    {
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(On) or nameof(Status) or nameof(ActiveLookName) or nameof(CurrentBrush) or nameof(IsTrying))
                OnPropertyChanged(nameof(CardSubtitle));
        };
        _prefs = prefs;
        prefs.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(RefreshPrefs);
    }

    // ---- UI mode ----
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsBeginner), nameof(IsIntermediate), nameof(IsPro), nameof(IsAdvanced), nameof(EffectiveMode))]
    public partial UiMode Mode { get; set; } = UiMode.Intermediate;

    /// <summary>Beginner can open the fuller controls for this device without changing the app's mode.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsBeginner), nameof(IsIntermediate), nameof(IsPro), nameof(IsAdvanced), nameof(EffectiveMode))]
    public partial bool ShowMoreControls { get; set; }

    public UiMode EffectiveMode => Mode == UiMode.Beginner && ShowMoreControls ? UiMode.Intermediate : Mode;
    public bool IsBeginner => EffectiveMode == UiMode.Beginner;
    public bool IsIntermediate => EffectiveMode == UiMode.Intermediate;
    public bool IsPro => EffectiveMode == UiMode.Pro;
    /// <summary>Intermediate or Pro: the tabbed device view.</summary>
    public bool IsAdvanced => EffectiveMode != UiMode.Beginner;

    partial void OnModeChanged(UiMode value) { ApplyModeToControls(); OnPropertyChanged(nameof(IsModeBeginner)); }
    partial void OnShowMoreControlsChanged(bool value) => ApplyModeToControls();

    [RelayCommand] private void ToggleMoreControls() => ShowMoreControls = !ShowMoreControls;

    private void ApplyModeToControls()
    {
        if (SelectedEffect is { } fx) UpdateEffectControls(fx.Info.Metadata);
    }

    // ---- Looks ----
    public ObservableCollection<ChipViewModel> Moods { get; } = [];
    public ObservableCollection<LookItemViewModel> Looks { get; } = [];
    [ObservableProperty] public partial string SelectedMood { get; set; } = "All";
    [ObservableProperty] public partial string LooksNote { get; set; } = "";
    [ObservableProperty] public partial bool TryOnHover { get; set; } = true;
    [ObservableProperty] public partial string? PreviewingLook { get; set; }

    [RelayCommand] private void PickMood(ChipViewModel chip) { SelectedMood = chip.Id; FilterLooks(); }

    private void BuildLooks()
    {
        var info = _device.Info;
        var effects = _device.Effects;
        var compatible = new List<LookItemViewModel>();
        int hidden = 0;
        foreach (var look in Catalog.Looks)
        {
            var fx = effects.FirstOrDefault(e => string.Equals(e.Name, look.Effect, StringComparison.OrdinalIgnoreCase));
            if (fx is null || !info.Supports(fx)) { hidden++; continue; }
            compatible.Add(new LookItemViewModel(look, LookPreview(look), _prefs.IsFavoriteLook(look.Name)));
        }
        _allLooks = compatible;
        LooksNote = hidden == 0 ? "" :
            $"{hidden} look{(hidden == 1 ? "" : "s")} hidden because this device can't show them" +
            (info is { Is2D: false } ? " (no 2D matrix" + (info.HasAudio ? ")" : ", no microphone)") : info is { HasAudio: false } ? " (no microphone)" : "") + ".";

        Moods.Clear();
        Moods.Add(new ChipViewModel("All", "All") { Count = compatible.Count });
        Moods.Add(new ChipViewModel("Favorites", "Favorites") { Count = compatible.Count(l => l.IsFavorite) });
        foreach (var m in WledCatalog.Moods)
            Moods.Add(new ChipViewModel(m, m) { Count = compatible.Count(l => l.Mood == m) });
        FilterLooks();
    }

    private IBrush LookPreview(Look look)
    {
        if (look.Palette is not null && _device.Palettes.FirstOrDefault(p => string.Equals(p.Name, look.Palette, StringComparison.OrdinalIgnoreCase)) is { Stops.Count: > 1 } pal
            && pal.Stops.All(s => s.Reference is null))
            return ColorUtil.GradientFor(pal.Stops, []);
        if (look.Colors is { Count: > 0 })
        {
            var cols = look.Colors.Select(h => { try { return WledColor.FromHex(h); } catch (FormatException) { return WledColor.Black; } }).ToList();
            // Only show the slots the look actually uses: Solid and "* Color 1" use one color, "* Colors 1&2" two.
            var used = look.Effect.Equals("Solid", StringComparison.OrdinalIgnoreCase) || look.Palette == "* Color 1" ? 1
                : look.Palette == "* Colors 1&2" ? 2 : cols.Count;
            cols = cols.Take(used).ToList();
            if (cols.Count == 1 && Catalog.Find(look.Effect)?.Family == "breathe")
            {
                var c = cols[0];
                cols = [c, new WledColor((byte)(c.R * 0.3), (byte)(c.G * 0.3), (byte)(c.B * 0.3))];
            }
            return PreviewBrushes.FromColors(cols);
        }
        return PreviewBrushes.ForFamily(Catalog.Find(look.Effect)?.Family ?? "other");
    }

    private void FilterLooks()
    {
        foreach (var c in Moods) c.IsSelected = c.Id == SelectedMood;
        Looks.Clear();
        foreach (var l in _allLooks.Where(l => SelectedMood switch
                 {
                     "All" => true,
                     "Favorites" => l.IsFavorite,
                     _ => l.Mood == SelectedMood,
                 }))
            Looks.Add(l);
    }

    [RelayCommand]
    private void ToggleFavoriteLook(LookItemViewModel look)
    {
        look.IsFavorite = !look.IsFavorite;
        _prefs.SetFavoriteLook(look.Name, look.IsFavorite);
        var fav = Moods.FirstOrDefault(m => m.Id == "Favorites");
        if (fav is not null) fav.Count = _allLooks.Count(l => l.IsFavorite);
        if (SelectedMood == "Favorites") FilterLooks();
    }

    /// <summary>Temporarily shows a look on the lights (hover). <see cref="EndPreview"/> puts the old state back.</summary>
    public void PreviewLook(LookItemViewModel look)
    {
        if (!TryOnHover || !IsOnline) return;
        _previewRestore ??= CaptureState();
        _previewing = look.Name;
        PreviewingLook = look.Name;
        SendLookPatch(look.Look);
    }

    public void EndPreview(LookItemViewModel look)
    {
        if (_previewing != look.Name) return;
        var restore = _previewRestore;
        _previewing = null;
        _previewRestore = null;
        PreviewingLook = null;
        if (restore is not null) _ = SafeSend(restore);
    }

    [RelayCommand]
    private void ApplyLook(LookItemViewModel look)
    {
        // A click during a hover preview keeps it; history records what was there before the preview.
        var before = _previewRestore ?? CaptureState();
        _previewRestore = null;
        _previewing = null;
        PreviewingLook = null;
        PushHistory(before);
        SendLookPatch(look.Look);
        foreach (var l in _allLooks) l.IsActive = l == look;
        ActiveLookName = look.Name;
    }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(NowShowing), nameof(HasNowShowing))]
    public partial string? ActiveLookName { get; set; }

    public string? NowShowing => PreviewingLook is { } p ? $"Trying “{p}”" : ActiveLookName is { } a ? $"Showing “{a}”" : null;
    public bool HasNowShowing => NowShowing is not null;
    partial void OnPreviewingLookChanged(string? value) { OnPropertyChanged(nameof(NowShowing)); OnPropertyChanged(nameof(HasNowShowing)); }

    public bool IsModeBeginner => Mode == UiMode.Beginner;

    [ObservableProperty] public partial string? Toast { get; set; }

    /// <summary>Saves what's on the lights now as a device preset named after the look.</summary>
    [RelayCommand]
    private async Task SaveLookAsPreset()
    {
        var name = ActiveLookName ?? DescribeCurrent();
        NewPresetName = name;
        NewPresetIncludeBrightness = true;
        NewPresetSaveSegmentBounds = false;
        NewPresetSelectedOnly = false;
        await SavePreset();
        Toast = $"Saved “{name}” as a preset";
        await Task.Delay(3000);
        Toast = null;
    }

    private void SendLookPatch(Look look)
    {
        var patch = look.ToPatch(_device.Effects, _device.Palettes, HasWhite);
        if (patch is null) return;
        _lastLocalChange = DateTime.UtcNow;
        _ = SafeSend(patch);
    }

    // ---- Smart effect picker ----
    public ObservableCollection<ChipViewModel> Families { get; } = [];
    [ObservableProperty] public partial string SelectedFamily { get; set; } = "all";
    [ObservableProperty] public partial bool OnlySupported { get; set; } = true;
    [ObservableProperty] public partial string FamilyTitle { get; set; } = "All effects";
    [ObservableProperty] public partial string PickerNote { get; set; } = "";

    partial void OnOnlySupportedChanged(bool value) { BuildFamilies(); FilterEffects(); }
    partial void OnSelectedFamilyChanged(string value) => FilterEffects();

    [RelayCommand] private void PickFamily(ChipViewModel chip) { EffectFilter = ""; SelectedFamily = chip.Id; }

    [RelayCommand]
    private void ToggleFavoriteEffect(EffectItemViewModel fx)
    {
        fx.IsFavorite = !fx.IsFavorite;
        _prefs.SetFavoriteEffect(fx.Name, fx.IsFavorite);
    }

    [RelayCommand] private void HideEffect(EffectItemViewModel fx) => _prefs.SetHidden(fx.Name, true);
    [RelayCommand] private void UnhideAll() => _prefs.UnhideAll();

    private bool Visible(EffectItemViewModel e) => (!OnlySupported || e.Supported) && !_prefs.IsHidden(e.Name);

    private void BuildFamilies()
    {
        var keep = SelectedFamily;
        Families.Clear();
        var visible = _allEffects.Where(Visible).ToList();
        Families.Add(new ChipViewModel("all", "All effects") { Count = visible.Count });
        Families.Add(new ChipViewModel("favorites", "Favorites") { Count = visible.Count(e => e.IsFavorite) });
        foreach (var f in Catalog.Families)
        {
            var n = visible.Count(e => e.Family == f.Id);
            var total = _allEffects.Count(e => e.Family == f.Id);
            if (total == 0) continue;
            Families.Add(new ChipViewModel(f.Id, f.Name) { Count = n, IsEnabled = n > 0 });
        }
        var hiddenUnsupported = OnlySupported ? _allEffects.Count(e => !e.Supported) : 0;
        var hiddenByUser = _allEffects.Count(e => _prefs.IsHidden(e.Name));
        var parts = new List<string>();
        if (hiddenUnsupported > 0) parts.Add($"{hiddenUnsupported} this device can't show");
        if (hiddenByUser > 0) parts.Add($"{hiddenByUser} hidden by you");
        PickerNote = parts.Count == 0 ? "Showing every effect." : "Hiding " + string.Join(" and ", parts) + ".";
        SelectedFamily = Families.Any(f => f.Id == keep) ? keep : "all";
        foreach (var c in Families) c.IsSelected = c.Id == SelectedFamily;
    }

    private void RefreshPrefs()
    {
        foreach (var e in _allEffects) e.IsFavorite = _prefs.IsFavoriteEffect(e.Name);
        BuildFamilies();
        FilterEffects();
    }

    // ---- Palette suggestions & groups ----
    public ObservableCollection<PaletteItemViewModel> SuggestedPalettes { get; } = [];
    public ObservableCollection<PaletteGroupViewModel> PaletteGroups { get; } = [];

    private void BuildPaletteGroups()
    {
        PaletteGroups.Clear();
        foreach (var g in _allPalettes.GroupBy(p => WledNative.Core.Catalog.PaletteGroups.Classify(p.Info))
                     .OrderBy(g => Array.IndexOf(WledNative.Core.Catalog.PaletteGroups.Order, g.Key)))
        {
            var vm = new PaletteGroupViewModel(g.Key);
            foreach (var p in g.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)) vm.Palettes.Add(p);
            PaletteGroups.Add(vm);
        }
    }

    private void UpdateSuggestedPalettes(EffectItemViewModel? fx)
    {
        SuggestedPalettes.Clear();
        if (fx is null) return;
        var names = Catalog.Find(fx.Name)?.Palettes ?? [];
        foreach (var n in names)
            if (_allPalettes.FirstOrDefault(p => string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase)) is { } p)
                SuggestedPalettes.Add(p);
        if (SuggestedPalettes.Count == 0)
            foreach (var p in _allPalettes.Where(p => p.Id is 0 or 2 or 3).Take(3)) SuggestedPalettes.Add(p);
        foreach (var g in PaletteGroups) g.IsExpanded = g.Palettes.Contains(SelectedPalette!);
    }

    [RelayCommand] private void PickPalette(PaletteItemViewModel p) { RecordHistory(); SelectedPalette = p; }
    [RelayCommand] private void PickEffect(EffectItemViewModel e) { RecordHistory(); SelectedEffect = e; }

    // ---- History & undo ----
    public ObservableCollection<HistoryEntryViewModel> History { get; } = [];
    public bool CanUndo => History.Count > 0;

    /// <summary>Snapshot of the current state that can be posted back to /json/state.</summary>
    public JsonObject CaptureState()
    {
        var st = CurrentState;
        if (st is null) return new JsonObject();
        var node = JsonSerializer.SerializeToNode(st, WledClient.JsonOptions)!.AsObject();
        foreach (var k in new[] { "ps", "pl", "nl", "udpn", "lor", "mainseg" }) node.Remove(k);
        if (node["seg"] is JsonArray segs)
            foreach (var s in segs.OfType<JsonObject>()) { s.Remove("len"); s.Remove("startY"); s.Remove("stopY"); s.Remove("bm"); }
        return node;
    }

    private string DescribeCurrent()
    {
        if (ActiveLookName is { } look) return look;
        var seg = FocusSegment;
        if (seg is null) return "Previous";
        var fx = EffectName(seg.Effect);
        var pal = _device.Palettes.FirstOrDefault(p => p.Id == seg.Palette)?.Name;
        return seg.Effect == 0 ? $"Solid {DescribeColor(seg.Colors.FirstOrDefault())}" : pal is null || !(SelectedEffect?.UsesPalette ?? true) ? fx : $"{fx} · {pal}";
    }

    private static string DescribeColor(WledColor c) =>
        c.W == 0 ? c.ToHex() : c.R + c.G + c.B == 0 ? $"white {c.W * 100 / 255}%" : $"{c.ToHex()} + white {c.W * 100 / 255}%";

    private IBrush DescribeBrush()
    {
        var seg = FocusSegment;
        if (seg is null) return Brushes.Gray;
        var pal = _device.Palettes.FirstOrDefault(p => p.Id == seg.Palette);
        var cct = HasCct ? seg.Cct : (int?)null;
        if (seg.Effect != 0 && pal is { Stops.Count: > 1 } && (SelectedEffect?.UsesPalette ?? true) && ShowPalette)
            return ColorUtil.GradientFor(pal.Stops, seg.Colors, cct);
        return PreviewBrushes.FromColors(seg.Colors.Take(seg.Effect == 0 ? 1 : 3), cct);
    }

    /// <summary>Remembers the current state before a big change (look, effect, palette, preset).</summary>
    public void RecordHistory() => PushHistory(CaptureState());

    private void PushHistory(JsonObject state)
    {
        if (state.Count == 0) return;
        History.Insert(0, new HistoryEntryViewModel(DescribeCurrent(), state, DescribeBrush()));
        while (History.Count > MaxHistory) History.RemoveAt(History.Count - 1);
        ActiveLookName = null;
        OnPropertyChanged(nameof(CanUndo));
    }

    [RelayCommand]
    private void Undo()
    {
        if (History.Count == 0) return;
        var e = History[0];
        History.RemoveAt(0);
        OnPropertyChanged(nameof(CanUndo));
        _ = SafeSend(e.State);
    }

    [RelayCommand]
    private void RestoreHistory(HistoryEntryViewModel e)
    {
        var current = CaptureState();
        var name = DescribeCurrent();
        var brush = DescribeBrush();
        History.Remove(e);
        History.Insert(0, new HistoryEntryViewModel(name, current, brush));
        _ = SafeSend(e.State);
    }

    /// <summary>Gradient of the focus segment for the Home card / rail swatch.</summary>
    [ObservableProperty] public partial IBrush? CurrentBrush { get; set; }

    // ---- room preview ----

    /// <summary>Setting picked for the room preview; null means "guess from the room name".</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SceneName))] public partial string? PreviewScene { get; set; }

    public static IReadOnlyList<string> SceneNames => Controls.RoomScenes.Names;

    /// <summary>The setting the room preview draws.</summary>
    public string SceneName
    {
        get => PreviewScene ?? Controls.RoomScenes.Guess(Room);
        set { if (value is not null && value != SceneName) PreviewScene = value; }
    }
}
