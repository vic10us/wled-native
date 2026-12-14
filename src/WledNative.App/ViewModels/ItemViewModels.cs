using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WledNative.App.Converters;
using WledNative.Core.Models;

namespace WledNative.App.ViewModels;

/// <summary>An effect slider (sx/ix/c1-c3) or checkbox (o1-o3) whose label/visibility come from effect metadata.</summary>
public sealed partial class EffectParamViewModel(string key, Action<string, JsonNode> send) : ObservableObject
{
    internal bool Suppress;

    public string Key { get; } = key;
    [ObservableProperty] public partial string Label { get; set; } = "";
    [ObservableProperty] public partial bool IsVisible { get; set; }
    [ObservableProperty] public partial int Value { get; set; }
    [ObservableProperty] public partial bool IsChecked { get; set; }

    partial void OnValueChanged(int value) { if (!Suppress) send(Key, value); }
    partial void OnIsCheckedChanged(bool value) { if (!Suppress) send(Key, value); }
}

public sealed partial class ColorSlotViewModel : ObservableObject
{
    public int Index { get; init; }
    [ObservableProperty] public partial string Label { get; set; } = "";
    [ObservableProperty] public partial bool IsVisible { get; set; } = true;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Display))] public partial Color Color { get; set; } = Colors.Black;
    [ObservableProperty] public partial bool IsSelected { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Display))] public partial byte White { get; set; }
    /// <summary>White balance for tinting the white channel (null when the strip has no CCT).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Display))] public partial int? Cct { get; set; }
    /// <summary>The slot as it looks on the LEDs, white channel included.</summary>
    public IBrush Display => new SolidColorBrush(new WledColor(Color.R, Color.G, Color.B, White).Display(Cct).ToAvalonia());
}

public sealed partial class EffectItemViewModel(EffectInfo info, string family, string description, bool supported) : ObservableObject
{
    public EffectInfo Info { get; } = info;
    public int Id => Info.Id;
    public string Name => Info.Name;
    public string Family { get; } = family;
    public string Description { get; } = description;
    /// <summary>False when the device can't show it (2D-only on a strip, sound-reactive without a microphone).</summary>
    public bool Supported { get; } = supported;
    public bool UsesPalette => Info.Metadata.UsesPalette;
    public string Badges =>
        string.Join(" ", new[] { Info.Metadata.Is2D ? "2D" : null, Info.Metadata.VolumeReactive || Info.Metadata.FrequencyReactive ? "♪" : null }.Where(b => b is not null));
    [ObservableProperty] public partial bool IsFavorite { get; set; }
    [ObservableProperty] public partial IBrush? Preview { get; set; }
    [ObservableProperty] public partial bool IsSelected { get; set; }
}

public sealed partial class PaletteItemViewModel(PaletteInfo info) : ObservableObject
{
    public PaletteInfo Info { get; } = info;
    public int Id => Info.Id;
    public string Name => Info.Name;
    public bool HasDynamicStops => Info.Stops.Any(s => s.Reference is not null);
    [ObservableProperty] public partial IBrush? Preview { get; set; }
    [ObservableProperty] public partial bool IsSelected { get; set; }
}

public sealed partial class PresetViewModel(Preset preset) : ObservableObject
{
    public Preset Preset { get; } = preset;
    public int Id => Preset.Id;
    public string Name => Preset.DisplayName;
    public string? QuickLoad => Preset.QuickLoad;
    public bool HasQuickLoad => !string.IsNullOrWhiteSpace(Preset.QuickLoad);
    public bool IsPlaylist => Preset.IsPlaylist;
    public string Kind => Preset.IsPlaylist ? "Playlist" : Preset.ApiCommand is not null ? "API" : "Preset";
    [ObservableProperty] public partial bool IsActive { get; set; }
    public override string ToString() => $"{Id}: {Name}";
}

public sealed partial class PlaylistEntryViewModel : ObservableObject
{
    [ObservableProperty] public partial PresetViewModel? Preset { get; set; }
    [ObservableProperty] public partial decimal DurationSeconds { get; set; } = 10;
    [ObservableProperty] public partial decimal TransitionSeconds { get; set; } = 0.7m;
}

public sealed partial class PlaylistEditorViewModel : ObservableObject
{
    private readonly Func<PlaylistEditorViewModel, Task> _save;
    private readonly Action _close;

    public PlaylistEditorViewModel(IReadOnlyList<PresetViewModel> available, int id, Preset? existing,
        Func<PlaylistEditorViewModel, Task> save, Action close)
    {
        _save = save;
        _close = close;
        AvailablePresets = available.Where(p => !p.IsPlaylist).ToList();
        Id = id;
        Name = existing?.Name ?? "New playlist";
        if (existing?.Playlist is { } pl)
        {
            Repeat = pl.Repeat;
            Shuffle = pl.Shuffle;
            EndPreset = available.FirstOrDefault(p => p.Id == pl.EndPreset);
            foreach (var e in pl.Entries)
                Entries.Add(new PlaylistEntryViewModel
                {
                    Preset = AvailablePresets.FirstOrDefault(p => p.Id == e.PresetId),
                    DurationSeconds = e.Duration / 10m,
                    TransitionSeconds = e.Transition / 10m,
                });
        }
        if (Entries.Count == 0) AddEntry();
    }

    public IReadOnlyList<PresetViewModel> AvailablePresets { get; }
    public ObservableCollection<PlaylistEntryViewModel> Entries { get; } = [];
    [ObservableProperty] public partial int Id { get; set; }
    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] public partial int Repeat { get; set; }
    [ObservableProperty] public partial bool Shuffle { get; set; }
    [ObservableProperty] public partial PresetViewModel? EndPreset { get; set; }

    [RelayCommand] private void AddEntry() => Entries.Add(new PlaylistEntryViewModel { Preset = AvailablePresets.FirstOrDefault() });
    [RelayCommand] private void RemoveEntry(PlaylistEntryViewModel e) => Entries.Remove(e);
    [RelayCommand] private Task Save() => _save(this);
    [RelayCommand] private void Cancel() => _close();

    public Playlist ToPlaylist() => new()
    {
        Repeat = Repeat,
        Shuffle = Shuffle,
        EndPreset = EndPreset?.Id ?? 0,
        Entries = Entries.Where(e => e.Preset is not null).Select(e => new PlaylistEntry
        {
            PresetId = e.Preset!.Id,
            Duration = (int)Math.Round(e.DurationSeconds * 10),
            Transition = (int)Math.Round(e.TransitionSeconds * 10),
        }).ToList(),
    };
}

public sealed record InfoRow(string Label, string Value);
