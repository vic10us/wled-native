using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WledNative.Core.Catalog;

namespace WledNative.App.ViewModels;

public sealed partial class LookItemViewModel(Look look, IBrush preview, bool favorite) : ObservableObject
{
    public Look Look { get; } = look;
    public string Name => Look.Name;
    public string Mood => Look.Mood;
    public string Recipe => Look.Recipe;
    public string Description => Look.Description;
    public IBrush Preview { get; } = preview;
    [ObservableProperty] public partial bool IsFavorite { get; set; } = favorite;
    [ObservableProperty] public partial bool IsActive { get; set; }
}

public sealed partial class ChipViewModel(string id, string label) : ObservableObject
{
    public string Id { get; } = id;
    public string Label { get; } = label;
    [ObservableProperty] public partial int Count { get; set; }
    [ObservableProperty] public partial bool IsSelected { get; set; }
    [ObservableProperty] public partial bool IsEnabled { get; set; } = true;
}

public sealed partial class PaletteGroupViewModel(string name) : ObservableObject
{
    public string Name { get; } = name;
    public ObservableCollection<PaletteItemViewModel> Palettes { get; } = [];
    public int Count => Palettes.Count;
    [ObservableProperty] public partial bool IsExpanded { get; set; }
    [RelayCommand] private void Toggle() => IsExpanded = !IsExpanded;
}

/// <summary>A point in a device's history the user can go back to (Ctrl+Z, or click in "Recent looks").</summary>
public sealed class HistoryEntryViewModel(string name, JsonObject state, IBrush preview)
{
    public string Name { get; } = name;
    public JsonObject State { get; } = state;
    public IBrush Preview { get; } = preview;
    public DateTime At { get; } = DateTime.Now;
    public string When
    {
        get
        {
            var ago = DateTime.Now - At;
            return ago.TotalMinutes < 1 ? "just now" : ago.TotalHours < 1 ? $"{(int)ago.TotalMinutes} min ago" : At.ToString("t");
        }
    }
}

public sealed class SceneViewModel(string name, string summary, IBrush preview)
{
    public string Name { get; } = name;
    public string Summary { get; } = summary;
    public IBrush Preview { get; } = preview;
}

public sealed partial class RoomViewModel(string name) : ObservableObject
{
    public string Name { get; } = name;
    public ObservableCollection<DeviceViewModel> Devices { get; } = [];
    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial bool AnyOn { get; set; }
}

public sealed class CommandItem(string group, string label, string hint, Func<Task> run)
{
    public string Group { get; } = group;
    public string Label { get; } = label;
    public string Hint { get; } = hint;
    public Func<Task> Run { get; } = run;
}
