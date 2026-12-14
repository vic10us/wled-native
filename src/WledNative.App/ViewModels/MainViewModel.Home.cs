using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WledNative.App.Converters;
using WledNative.Core.Catalog;
using WledNative.Core.Storage;

namespace WledNative.App.ViewModels;

/// <summary>Home dashboard (rooms, scenes, group bar), UI mode, navigation and the Ctrl+K command palette.</summary>
public sealed partial class MainViewModel
{
    // ---- Mode ----
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsPro), nameof(IsBeginner))]
    public partial UiMode Mode { get; set; }
    [ObservableProperty] public partial bool ShowModePicker { get; set; }
    public bool IsPro => Mode == UiMode.Pro;
    public bool IsBeginner => Mode == UiMode.Beginner;

    partial void OnModeChanged(UiMode value)
    {
        foreach (var d in Devices) { d.Mode = value; d.ShowMoreControls = false; }
        SaveSettings();
    }

    [RelayCommand]
    private void ChooseMode(UiMode mode)
    {
        Mode = mode;
        ShowModePicker = false;
        ShowHome = mode != UiMode.Pro || SelectedDevice is null;
        SaveSettings();
    }

    // ---- Navigation ----
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowDevice))]
    public partial bool ShowHome { get; set; } = true;
    public bool ShowDevice => !ShowHome && SelectedDevice is not null;

    [RelayCommand] private void GoHome() => ShowHome = true;

    partial void OnShowHomeChanged(bool value) => UpdateCurrent();

    private void UpdateCurrent()
    {
        foreach (var d in Devices) d.IsCurrent = !ShowHome && d == SelectedDevice;
    }

    [RelayCommand]
    private void OpenDevice(DeviceViewModel d)
    {
        SelectedDevice = d;
        ShowHome = false;
        OnPropertyChanged(nameof(ShowDevice));
    }

    // ---- Rooms ----
    public ObservableCollection<RoomViewModel> Rooms { get; } = [];
    public ObservableCollection<ChipViewModel> RoomTabs { get; } = [];
    public ObservableCollection<DeviceViewModel> HomeDevices { get; } = [];
    public ObservableCollection<string> RoomNames { get; } = [];
    [ObservableProperty] public partial string SelectedRoom { get; set; } = "All";
    [ObservableProperty] public partial string HomeSummary { get; set; } = "";

    partial void OnSelectedRoomChanged(string value) => FilterHome();

    [RelayCommand] private void PickRoom(ChipViewModel chip) => SelectedRoom = chip.Id;

    private static string RoomOf(DeviceViewModel d) => string.IsNullOrWhiteSpace(d.Room) ? OtherRoom : d.Room.Trim();

    private void RebuildRooms()
    {
        var groups = Devices.GroupBy(RoomOf, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key == OtherRoom ? 1 : 0).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
        Rooms.Clear();
        RoomNames.Clear();
        foreach (var g in groups)
        {
            var r = new RoomViewModel(g.Key);
            foreach (var d in g) r.Devices.Add(d);
            Rooms.Add(r);
            if (g.Key != OtherRoom) RoomNames.Add(g.Key);
        }
        RoomTabs.Clear();
        RoomTabs.Add(new ChipViewModel("All", "All rooms") { Count = Devices.Count });
        foreach (var r in Rooms) RoomTabs.Add(new ChipViewModel(r.Name, r.Name) { Count = r.Devices.Count });
        if (RoomTabs.All(t => t.Id != SelectedRoom)) SelectedRoom = "All";
        FilterHome();
        UpdateRoomSummaries();
    }

    private void FilterHome()
    {
        foreach (var t in RoomTabs) t.IsSelected = t.Id == SelectedRoom;
        HomeDevices.Clear();
        foreach (var d in Devices.Where(d => SelectedRoom == "All" || RoomOf(d).Equals(SelectedRoom, StringComparison.OrdinalIgnoreCase)))
            HomeDevices.Add(d);
    }

    private void UpdateRoomSummaries()
    {
        foreach (var r in Rooms)
        {
            var on = r.Devices.Count(d => d.IsOnline && d.On);
            r.AnyOn = on > 0;
            r.Summary = on == 0 ? "All off" : $"{on} of {r.Devices.Count} on";
        }
        var total = Devices.Count(d => d.IsOnline && d.On);
        var offline = Devices.Count(d => !d.IsOnline);
        HomeSummary = $"{total} of {Devices.Count} lights on" + (offline > 0 ? $" · {offline} offline" : "");
    }

    /// <summary>Turns a whole room (or everything, for "All") on or off.</summary>
    [RelayCommand]
    private Task RoomPower(bool on) => Task.WhenAll(HomeDevices.Where(d => d.IsOnline).Select(d => d.SafeSend(new JsonObject { ["on"] = on })));

    // ---- Scenes (app-level, span devices) ----
    public ObservableCollection<SceneViewModel> Scenes { get; } = [];
    [ObservableProperty] public partial string NewSceneName { get; set; } = "";

    private void RebuildScenes()
    {
        Scenes.Clear();
        foreach (var s in _settings.Scenes)
        {
            var hosts = s.Entries.Select(e => Devices.FirstOrDefault(d => d.Host == e.Host)?.Name ?? e.Host).ToList();
            var brush = Devices.FirstOrDefault(d => d.Host == s.Entries.FirstOrDefault()?.Host)?.CurrentBrush ?? PreviewBrushes.ForFamily("other");
            Scenes.Add(new SceneViewModel(s.Name, hosts.Count == 1 ? hosts[0] : $"{hosts.Count} lights", brush));
        }
    }

    /// <summary>Saves how every online light in the current room looks right now as a scene.</summary>
    [RelayCommand]
    private void SaveScene()
    {
        var targets = (CheckedCount > 0 ? Devices.Where(d => d.IsChecked) : HomeDevices).Where(d => d.IsOnline && d.HasState).ToList();
        if (targets.Count == 0) return;
        var name = string.IsNullOrWhiteSpace(NewSceneName)
            ? (SelectedRoom == "All" ? "Scene" : SelectedRoom) + $" {_settings.Scenes.Count + 1}"
            : NewSceneName.Trim();
        _settings.Scenes.RemoveAll(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        _settings.Scenes.Add(new SavedScene
        {
            Name = name,
            Entries = targets.Select(d => new SceneEntry { Host = d.Host, State = d.CaptureState() }).ToList(),
        });
        NewSceneName = "";
        RebuildScenes();
        SaveSettings();
    }

    [RelayCommand]
    private Task ApplyScene(SceneViewModel scene)
    {
        var s = _settings.Scenes.FirstOrDefault(x => x.Name == scene.Name);
        if (s is null) return Task.CompletedTask;
        return Task.WhenAll(s.Entries.Select(e =>
        {
            var d = Devices.FirstOrDefault(x => x.Host == e.Host);
            if (d is null || !d.IsOnline) return Task.CompletedTask;
            d.RecordHistory();
            return d.SafeSend((JsonObject)e.State.DeepClone());
        }));
    }

    [RelayCommand]
    private void DeleteScene(SceneViewModel scene)
    {
        _settings.Scenes.RemoveAll(x => x.Name == scene.Name);
        RebuildScenes();
        SaveSettings();
    }

    [RelayCommand] private Task AllOff() => Task.WhenAll(Devices.Where(d => d.IsOnline).Select(d => d.SafeSend(new JsonObject { ["on"] = false })));

    // ---- Group bar: looks for ticked lights ----
    public IReadOnlyList<Look> GroupLooks => WledCatalog.Instance.Looks;
    [ObservableProperty] public partial Look? SelectedGroupLook { get; set; }

    partial void OnSelectedGroupLookChanged(Look? value)
    {
        if (value is null) return;
        foreach (var d in Targets.ToList())
        {
            var patch = value.ToPatch(d.Device.Effects, d.Device.Palettes, d.HasWhite);
            if (patch is null) continue;
            d.RecordHistory();
            d.ActiveLookName = value.Name;
            _ = d.SafeSend(patch);
        }
    }

    // ---- Ctrl+K command palette ----
    [ObservableProperty] public partial bool ShowCommandPalette { get; set; }
    [ObservableProperty] public partial string CommandQuery { get; set; } = "";
    [ObservableProperty] public partial CommandItem? SelectedCommand { get; set; }
    public ObservableCollection<CommandItem> CommandResults { get; } = [];

    [RelayCommand]
    private void OpenPalette()
    {
        CommandQuery = "";
        ShowCommandPalette = true;
        RefreshCommands();
    }

    [RelayCommand] private void ClosePalette() => ShowCommandPalette = false;

    partial void OnCommandQueryChanged(string value) => RefreshCommands();

    [RelayCommand]
    private async Task RunCommand(CommandItem? item)
    {
        item ??= SelectedCommand ?? CommandResults.FirstOrDefault();
        if (item is null) return;
        ShowCommandPalette = false;
        await item.Run();
    }

    [RelayCommand]
    private void MoveCommandSelection(string delta)
    {
        if (CommandResults.Count == 0) return;
        var i = SelectedCommand is null ? -1 : CommandResults.IndexOf(SelectedCommand);
        i = Math.Clamp(i + int.Parse(delta), 0, CommandResults.Count - 1);
        SelectedCommand = CommandResults[i];
    }

    private IEnumerable<CommandItem> AllCommands()
    {
        var dev = SelectedDevice;
        yield return new CommandItem("Action", "Go home", "Rooms and scenes", () => { GoHome(); return Task.CompletedTask; });
        yield return new CommandItem("Action", "All lights off", "Every device", AllOff);
        if (dev is not null)
        {
            yield return new CommandItem("Action", dev.On ? $"Turn {dev.Name} off" : $"Turn {dev.Name} on", "Power", () => dev.SafeSend(new JsonObject { ["on"] = !dev.On }));
            if (dev.CanUndo) yield return new CommandItem("Action", "Undo", $"Back to “{dev.History[0].Name}”", () => { dev.UndoCommand.Execute(null); return Task.CompletedTask; });
        }
        foreach (var m in ModeChoices.Where(m => m != Mode))
            yield return new CommandItem("Action", $"Switch to {m} mode", "Change how much the app shows", () => { ChooseMode(m); return Task.CompletedTask; });
        foreach (var d in Devices)
            yield return new CommandItem("Light", d.Name, string.IsNullOrWhiteSpace(d.Room) ? d.Host : d.Room!, () => { OpenDevice(d); return Task.CompletedTask; });
        foreach (var s in Scenes)
            yield return new CommandItem("Scene", s.Name, s.Summary, () => ApplySceneCommand.ExecuteAsync(s));
        if (dev is null) yield break;
        foreach (var l in dev.AllLooks)
            yield return new CommandItem("Look", l.Name, $"{l.Mood} · on {dev.Name}", () => { dev.ApplyLookCommand.Execute(l); return Task.CompletedTask; });
        foreach (var p in dev.Presets)
            yield return new CommandItem("Preset", p.Name, $"on {dev.Name}", () => dev.ApplyPresetCommand.ExecuteAsync(p));
        foreach (var e in dev.AllEffects)
            yield return new CommandItem("Effect", e.Name, string.IsNullOrEmpty(e.Description) ? $"on {dev.Name}" : e.Description, () => { dev.PickEffectCommand.Execute(e); return Task.CompletedTask; });
        foreach (var p in dev.AllPalettes)
            yield return new CommandItem("Palette", p.Name, $"on {dev.Name}", () => { dev.PickPaletteCommand.Execute(p); return Task.CompletedTask; });
    }

    private void RefreshCommands()
    {
        var q = CommandQuery.Trim();
        var all = AllCommands();
        IEnumerable<CommandItem> hits = q.Length == 0
            ? all.Where(c => c.Group is "Action" or "Light" or "Scene").Take(12)
            : all.Select(c => (c, score: Score(c, q))).Where(x => x.score > 0).OrderByDescending(x => x.score).Select(x => x.c).Take(30);
        CommandResults.Clear();
        foreach (var c in hits) CommandResults.Add(c);
        SelectedCommand = CommandResults.FirstOrDefault();
    }

    /// <summary>Prefix beats word-start beats substring beats subsequence ("frp" → "Fire 2012 · ...").</summary>
    private static int Score(CommandItem c, string q)
    {
        var name = c.Label;
        if (name.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 100 - name.Length / 4;
        if (name.Split(' ', '-', '&').Any(w => w.StartsWith(q, StringComparison.OrdinalIgnoreCase))) return 80 - name.Length / 4;
        if (name.Contains(q, StringComparison.OrdinalIgnoreCase)) return 60;
        if (c.Hint.Contains(q, StringComparison.OrdinalIgnoreCase)) return 30;
        int i = 0;
        foreach (var ch in name)
            if (i < q.Length && char.ToLowerInvariant(ch) == char.ToLowerInvariant(q[i])) i++;
        return i == q.Length ? 10 : 0;
    }
}
