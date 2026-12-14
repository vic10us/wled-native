using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WledNative.Core.Models;

namespace WledNative.App.ViewModels;

public sealed partial class SegmentViewModel : ObservableObject
{
    private readonly DeviceViewModel _owner;
    private bool _suppress;

    public SegmentViewModel(DeviceViewModel owner, Segment s)
    {
        _owner = owner;
        Id = s.Id;
        Update(s, owner.Is2D);
    }

    public int Id { get; }
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial int Start { get; set; }
    [ObservableProperty] public partial int Stop { get; set; }
    [ObservableProperty] public partial int StartY { get; set; }
    [ObservableProperty] public partial int StopY { get; set; }
    [ObservableProperty] public partial int Grouping { get; set; } = 1;
    [ObservableProperty] public partial int Spacing { get; set; }
    [ObservableProperty] public partial int Offset { get; set; }
    [ObservableProperty] public partial int Length { get; set; }
    [ObservableProperty] public partial int Brightness { get; set; }
    [ObservableProperty] public partial bool On { get; set; }
    [ObservableProperty] public partial bool Selected { get; set; }
    [ObservableProperty] public partial bool Reverse { get; set; }
    [ObservableProperty] public partial bool Mirror { get; set; }
    [ObservableProperty] public partial bool ReverseY { get; set; }
    [ObservableProperty] public partial bool MirrorY { get; set; }
    [ObservableProperty] public partial bool Transpose { get; set; }
    [ObservableProperty] public partial bool Freeze { get; set; }
    [ObservableProperty] public partial bool Is2D { get; set; }
    [ObservableProperty] public partial string Summary { get; set; } = "";
    /// <summary>The segment's primary color, for the Pro timeline.</summary>
    [ObservableProperty] public partial Avalonia.Media.IBrush? Swatch { get; set; }

    public void Update(Segment s, bool is2D)
    {
        _suppress = true;
        try
        {
            Name = s.Name ?? "";
            Start = s.Start; Stop = s.Stop;
            StartY = s.StartY ?? 0; StopY = s.StopY ?? 1;
            Grouping = s.Grouping; Spacing = s.Spacing; Offset = s.Offset;
            Length = s.Length;
            Brightness = s.Brightness;
            On = s.On; Selected = s.Selected; Freeze = s.Freeze;
            Reverse = s.Reverse; Mirror = s.Mirror;
            ReverseY = s.ReverseY; MirrorY = s.MirrorY; Transpose = s.Transpose;
            Is2D = is2D;
            Swatch = s.Colors.Count > 0 ? Avalonia.Media.Brush.Parse(s.Colors[0].Display(_owner.HasCct ? s.Cct : null).ToHex()) : null;
            var fx = _owner.EffectName(s.Effect);
            Summary = is2D
                ? $"{s.DisplayName} · {Start}-{Stop} × {StartY}-{StopY} · {fx}"
                : $"{s.DisplayName} · LEDs {Start}-{Stop - 1} ({Length}) · {fx}";
        }
        finally { _suppress = false; }
    }

    private void Send(string key, JsonNode value)
    {
        if (_suppress) return;
        _owner.SendSegmentById(Id, new JsonObject { [key] = value });
    }

    partial void OnOnChanged(bool value) => Send("on", value);
    partial void OnSelectedChanged(bool value) => Send("sel", value);
    partial void OnReverseChanged(bool value) => Send("rev", value);
    partial void OnMirrorChanged(bool value) => Send("mi", value);
    partial void OnReverseYChanged(bool value) => Send("rY", value);
    partial void OnMirrorYChanged(bool value) => Send("mY", value);
    partial void OnTransposeChanged(bool value) => Send("tp", value);
    partial void OnFreezeChanged(bool value) => Send("frz", value);
    partial void OnBrightnessChanged(int value) => Send("bri", value);

    /// <summary>Applies the edited name, bounds, grouping, spacing and offset.</summary>
    [RelayCommand]
    private void ApplyLayout()
    {
        var o = new JsonObject
        {
            ["n"] = Name,
            ["start"] = Start,
            ["stop"] = Stop,
            ["grp"] = Math.Max(1, Grouping),
            ["spc"] = Spacing,
            ["of"] = Offset,
        };
        if (Is2D) { o["startY"] = StartY; o["stopY"] = StopY; }
        _owner.SendSegmentById(Id, o, immediate: true);
    }

    [RelayCommand] private void Delete() => _owner.SendSegmentById(Id, new JsonObject { ["stop"] = 0 }, immediate: true);
}
