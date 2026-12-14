using System.Text.Json.Serialization;

namespace WledNative.Core.Models;

/// <summary>Full device state as returned by <c>GET /json/state</c> or pushed over the WebSocket.</summary>
public sealed class WledState
{
    [JsonPropertyName("on")] public bool On { get; set; }
    [JsonPropertyName("bri")] public int Brightness { get; set; }
    /// <summary>Transition time in 100 ms units.</summary>
    [JsonPropertyName("transition")] public int Transition { get; set; }
    /// <summary>Currently active preset id, -1 if none.</summary>
    [JsonPropertyName("ps")] public int PresetId { get; set; } = -1;
    /// <summary>Currently running playlist id, -1 if none.</summary>
    [JsonPropertyName("pl")] public int PlaylistId { get; set; } = -1;
    [JsonPropertyName("nl")] public NightlightState? Nightlight { get; set; }
    [JsonPropertyName("udpn")] public UdpSyncState? UdpSync { get; set; }
    /// <summary>Live data override: 0 off, 1 until live ends, 2 until reboot.</summary>
    [JsonPropertyName("lor")] public int LiveOverride { get; set; }
    [JsonPropertyName("mainseg")] public int MainSegment { get; set; }
    [JsonPropertyName("seg")] public List<Segment> Segments { get; set; } = [];
}

public sealed class NightlightState
{
    [JsonPropertyName("on")] public bool On { get; set; }
    /// <summary>Duration in minutes (1-255).</summary>
    [JsonPropertyName("dur")] public int Duration { get; set; } = 60;
    /// <summary>0 instant, 1 fade, 2 color fade, 3 sunrise.</summary>
    [JsonPropertyName("mode")] public int Mode { get; set; } = 1;
    [JsonPropertyName("tbri")] public int TargetBrightness { get; set; }
    /// <summary>Remaining seconds, -1 when inactive.</summary>
    [JsonPropertyName("rem")] public int Remaining { get; set; } = -1;
}

public sealed class UdpSyncState
{
    [JsonPropertyName("send")] public bool Send { get; set; }
    [JsonPropertyName("recv")] public bool Receive { get; set; }
    [JsonPropertyName("sgrp")] public int SendGroups { get; set; } = 1;
    [JsonPropertyName("rgrp")] public int ReceiveGroups { get; set; } = 1;
}

public sealed class Segment
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("start")] public int Start { get; set; }
    [JsonPropertyName("stop")] public int Stop { get; set; }
    [JsonPropertyName("startY")] public int? StartY { get; set; }
    [JsonPropertyName("stopY")] public int? StopY { get; set; }
    [JsonPropertyName("len")] public int Length { get; set; }
    [JsonPropertyName("grp")] public int Grouping { get; set; } = 1;
    [JsonPropertyName("spc")] public int Spacing { get; set; }
    [JsonPropertyName("of")] public int Offset { get; set; }
    [JsonPropertyName("on")] public bool On { get; set; } = true;
    [JsonPropertyName("frz")] public bool Freeze { get; set; }
    [JsonPropertyName("bri")] public int Brightness { get; set; } = 255;
    [JsonPropertyName("cct")] public int Cct { get; set; } = 127;
    [JsonPropertyName("set")] public int Set { get; set; }
    [JsonPropertyName("n")] public string? Name { get; set; }
    [JsonPropertyName("col")] [JsonConverter(typeof(SegmentColorsConverter))]
    public List<WledColor> Colors { get; set; } = [];
    [JsonPropertyName("fx")] public int Effect { get; set; }
    [JsonPropertyName("sx")] public int Speed { get; set; } = 128;
    [JsonPropertyName("ix")] public int Intensity { get; set; } = 128;
    [JsonPropertyName("c1")] public int Custom1 { get; set; } = 128;
    [JsonPropertyName("c2")] public int Custom2 { get; set; } = 128;
    [JsonPropertyName("c3")] public int Custom3 { get; set; } = 16;
    [JsonPropertyName("o1")] public bool Option1 { get; set; }
    [JsonPropertyName("o2")] public bool Option2 { get; set; }
    [JsonPropertyName("o3")] public bool Option3 { get; set; }
    [JsonPropertyName("pal")] public int Palette { get; set; }
    [JsonPropertyName("sel")] public bool Selected { get; set; }
    [JsonPropertyName("rev")] public bool Reverse { get; set; }
    [JsonPropertyName("rY")] public bool ReverseY { get; set; }
    [JsonPropertyName("mi")] public bool Mirror { get; set; }
    [JsonPropertyName("mY")] public bool MirrorY { get; set; }
    [JsonPropertyName("tp")] public bool Transpose { get; set; }
    /// <summary>Sound simulation mode (audio-reactive effects).</summary>
    [JsonPropertyName("si")] public int SoundSim { get; set; }
    /// <summary>1D-to-2D mapping mode.</summary>
    [JsonPropertyName("m12")] public int Map1DTo2D { get; set; }
    /// <summary>Blend mode (WLED 0.16+).</summary>
    [JsonPropertyName("bm")] public int? BlendMode { get; set; }

    [JsonIgnore] public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"Segment {Id}" : Name!;
}
