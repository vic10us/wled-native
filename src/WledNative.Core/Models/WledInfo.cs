using System.Text.Json.Serialization;

namespace WledNative.Core.Models;

/// <summary>Device info as returned by <c>GET /json/info</c>.</summary>
public sealed class WledInfo
{
    [JsonPropertyName("ver")] public string Version { get; set; } = "";
    [JsonPropertyName("vid")] public long BuildId { get; set; }
    [JsonPropertyName("leds")] public LedInfo Leds { get; set; } = new();
    [JsonPropertyName("str")] public bool SyncToggleReceive { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "WLED";
    [JsonPropertyName("udpport")] public int UdpPort { get; set; }
    [JsonPropertyName("live")] public bool Live { get; set; }
    [JsonPropertyName("liveseg")] public int LiveSegment { get; set; } = -1;
    /// <summary>Live data source mode name (e.g. "E1.31", "DDP").</summary>
    [JsonPropertyName("lm")] public string? LiveMode { get; set; }
    [JsonPropertyName("lip")] public string? LiveIp { get; set; }
    [JsonPropertyName("ws")] public int WebSocketClients { get; set; }
    [JsonPropertyName("fxcount")] public int EffectCount { get; set; }
    [JsonPropertyName("palcount")] public int PaletteCount { get; set; }
    [JsonPropertyName("cpalcount")] public int CustomPaletteCount { get; set; }
    [JsonPropertyName("wifi")] public WifiInfo Wifi { get; set; } = new();
    [JsonPropertyName("fs")] public FsInfo? FileSystem { get; set; }
    [JsonPropertyName("ndc")] public int NodeCount { get; set; }
    [JsonPropertyName("arch")] public string? Arch { get; set; }
    [JsonPropertyName("core")] public string? Core { get; set; }
    [JsonPropertyName("clock")] public int? CpuMhz { get; set; }
    [JsonPropertyName("flash")] public int? FlashMb { get; set; }
    [JsonPropertyName("freeheap")] public long FreeHeap { get; set; }
    [JsonPropertyName("psram")] public long? Psram { get; set; }
    [JsonPropertyName("uptime")] public long Uptime { get; set; }
    [JsonPropertyName("time")] public string? Time { get; set; }
    [JsonPropertyName("opt")] public int Options { get; set; }
    [JsonPropertyName("brand")] public string? Brand { get; set; }
    [JsonPropertyName("product")] public string? Product { get; set; }
    [JsonPropertyName("mac")] public string? Mac { get; set; }
    [JsonPropertyName("ip")] public string? Ip { get; set; }
    [JsonPropertyName("u")] public System.Text.Json.Nodes.JsonObject? Usermods { get; set; }

    [JsonIgnore] public bool Is2D => Leds.Matrix is { Width: > 0, Height: > 0 };
    /// <summary>True when the AudioReactive usermod is present (sound-reactive effects can work).</summary>
    [JsonIgnore] public bool HasAudio => Usermods is { } u && u.Any(kv => kv.Key.Contains("Audio", StringComparison.OrdinalIgnoreCase));
}

public sealed class LedInfo
{
    [JsonPropertyName("count")] public int Count { get; set; }
    /// <summary>Current power draw estimate in mA.</summary>
    [JsonPropertyName("pwr")] public int Power { get; set; }
    [JsonPropertyName("fps")] public int Fps { get; set; }
    [JsonPropertyName("maxpwr")] public int MaxPower { get; set; }
    [JsonPropertyName("maxseg")] public int MaxSegments { get; set; } = 16;
    [JsonPropertyName("cct")] public int CctCapabilities { get; set; }
    /// <summary>Light capabilities bitmask over all buses: 1 RGB, 2 white channel, 4 CCT.</summary>
    [JsonPropertyName("lc")] public int Capabilities { get; set; } = 1;
    [JsonPropertyName("seglc")] public List<int> SegmentCapabilities { get; set; } = [];
    [JsonPropertyName("rgbw")] public bool Rgbw { get; set; }
    [JsonPropertyName("wv")] public int WhiteValueMode { get; set; }
    [JsonPropertyName("matrix")] public MatrixInfo? Matrix { get; set; }

    [JsonIgnore] public bool HasRgb => (Capabilities & 1) != 0;
    [JsonIgnore] public bool HasWhite => (Capabilities & 2) != 0;
    [JsonIgnore] public bool HasCct => (Capabilities & 4) != 0;
}

public sealed class MatrixInfo
{
    [JsonPropertyName("w")] public int Width { get; set; }
    [JsonPropertyName("h")] public int Height { get; set; }
}

public sealed class WifiInfo
{
    [JsonPropertyName("bssid")] public string? Bssid { get; set; }
    [JsonPropertyName("rssi")] public int Rssi { get; set; }
    [JsonPropertyName("signal")] public int Signal { get; set; }
    [JsonPropertyName("channel")] public int Channel { get; set; }
}

public sealed class FsInfo
{
    [JsonPropertyName("u")] public int UsedKb { get; set; }
    [JsonPropertyName("t")] public int TotalKb { get; set; }
    [JsonPropertyName("pmt")] public long PresetsModified { get; set; }
}

public sealed class WledNode
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("type")] public int Type { get; set; }
    [JsonPropertyName("ip")] public string Ip { get; set; } = "";
    [JsonPropertyName("age")] public int Age { get; set; }
    [JsonPropertyName("vid")] public long BuildId { get; set; }
}

public sealed class NodesResponse
{
    [JsonPropertyName("nodes")] public List<WledNode> Nodes { get; set; } = [];
}

/// <summary>Combined payload of <c>GET /json/si</c> and WebSocket pushes.</summary>
public sealed class StateInfo
{
    [JsonPropertyName("state")] public WledState? State { get; set; }
    [JsonPropertyName("info")] public WledInfo? Info { get; set; }
}
