using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace WledNative.FakeDevice;

/// <summary>
/// A small in-process imitation of a WLED device's JSON API and WebSocket, for development and tests
/// without hardware. It models the parts the desktop app uses; it is not a full WLED emulator.
/// </summary>
public sealed class FakeWledServer : IAsyncDisposable
{
    private static readonly string[] BaseEffectNames =
    [
        "Solid", "Blink", "Breathe", "Wipe", "Wipe Random", "Random Colors", "Sweep", "Dynamic", "Colorloop", "Rainbow",
        "Scan", "Scan Dual", "Fade", "Theater", "Theater Rainbow", "Running", "Saw", "Twinkle", "Dissolve", "Dissolve Rnd",
        "RSVD", "Fire 2012", "Plasma", "Black Hole",
    ];

    private static readonly string[] BaseEffectData =
    [
        "", "!,Duty cycle;!,!;!;01", "!;!,!;!;01", "!,!;!,!;!", "!;;!", "!,Fade time;;!;01", "!,!;!,!;!", "!,!,,,,Smooth;;!",
        "!,Saturation;;!", "!,Size;;!", "!,# of dots,,,,,Overlay;!,!,!;!", "!,# of dots,,,,,Overlay;!,!,!;!", "!;!,!;!;01",
        "!,Gap size;!,!;!", "!,Gap size;;!", "!,Width;!,!;!", "!,Width;!,!;!", "!,!;!,!;!;;m12=0", "Repeat speed,Dissolve speed,,,,Random;!,!;!",
        "Repeat speed,Dissolve speed;,!;!", "", "!,Spark rate,,,,Boost;;!;1;sx=64,ix=160,m12=1", "Phase,!;!;!", "Fade rate,Outer Y freq.,Outer X freq.,Inner X freq.,Inner Y freq.,Solid;;;2",
    ];

    /// <summary>
    /// The first 24 effects keep fixed ids (tests rely on them); the rest of WLED 0.15's effects follow,
    /// with their real metadata, so families, looks and device-aware filtering see a realistic catalog.
    /// </summary>
    public static readonly string[] EffectNames;
    public static readonly string[] EffectData;

    public static readonly string[] PaletteNames = ["Default", "* Random Cycle", "* Color 1", "* Colors 1&2", "* Color Gradient", "* Colors Only", "Party", "Cloud", "Lava", "Ocean", "Forest", "Rainbow", "Rainbow Bands", "Sunset", "Rivendell", "Breeze", "Red & Blue", "Yellowout", "Analogous", "Splash", "Pastel", "Sunset 2", "Beach", "Vintage", "Departure", "Landscape", "Beech", "Sherbet", "Hult", "Hult 64", "Drywet", "Jul", "Grintage", "Rewhi", "Tertiary", "Fire", "Icefire", "Cyane", "Light Pink", "Autumn", "Magenta", "Magred", "Yelmag", "Yelblu", "Orange & Teal", "Tiamat", "April Night", "Orangery", "C9", "Sakura", "Aurora", "Atlantica", "C9 2", "C9 New", "Temperature", "Aurora 2", "Retro Clown", "Candy", "Toxy Reaf", "Fairy Reaf", "Semi Blue", "Pink Candy", "Red Reaf", "Aqua Flash", "Yelblu Hot", "Lite Light", "Red Flash", "Blink Red", "Red Shift", "Red Tide", "Candy2"];

    static FakeWledServer()
    {
        var names = BaseEffectNames.ToList();
        var data = BaseEffectData.ToList();
        using var s = typeof(FakeWledServer).Assembly.GetManifestResourceStream("WledNative.FakeDevice.wled-fxdata.txt");
        if (s is not null)
        {
            using var r = new StreamReader(s);
            while (r.ReadLine() is { } line)
            {
                var at = line.IndexOf('@');
                var name = at < 0 ? line : line[..at];
                if (name.Length == 0 || names.Contains(name)) continue;
                names.Add(name);
                data.Add(at < 0 ? "" : line[(at + 1)..]);
            }
        }
        EffectNames = [.. names];
        EffectData = [.. data];
    }

    private readonly WebApplication _app;
    private readonly object _lock = new();
    private sealed class Client { public volatile bool Live; public readonly SemaphoreSlim Lock = new(1, 1); }
    private readonly ConcurrentDictionary<WebSocket, Client> _clients = new();
    private readonly JsonObject _state;
    private readonly JsonObject _presets = new() { ["0"] = new JsonObject() };
    private readonly DateTime _started = DateTime.UtcNow;
    private long _pmt = 1;

    private FakeWledServer(WebApplication app, string name, int leds)
    {
        _app = app;
        Name = name;
        LedCount = leds;
        _state = new JsonObject
        {
            ["on"] = true, ["bri"] = 128, ["transition"] = 7, ["ps"] = -1, ["pl"] = -1,
            ["nl"] = new JsonObject { ["on"] = false, ["dur"] = 60, ["mode"] = 1, ["tbri"] = 0, ["rem"] = -1 },
            ["udpn"] = new JsonObject { ["send"] = false, ["recv"] = true, ["sgrp"] = 1, ["rgrp"] = 1 },
            ["lor"] = 0, ["mainseg"] = 0,
            ["seg"] = new JsonArray(NewSegment(0, 0, leds, true)),
        };
        _presets["1"] = new JsonObject
        {
            ["n"] = "Warm white", ["ql"] = "W", ["on"] = true, ["bri"] = 200,
            ["seg"] = new JsonArray(new JsonObject { ["id"] = 0, ["col"] = new JsonArray(new JsonArray(255, 180, 100), new JsonArray(0, 0, 0), new JsonArray(0, 0, 0)), ["fx"] = 0 }),
        };
        _presets["2"] = new JsonObject
        {
            ["n"] = "Rainbow", ["ql"] = "🌈", ["on"] = true,
            ["seg"] = new JsonArray(new JsonObject { ["id"] = 0, ["fx"] = 9, ["pal"] = 11 }),
        };
    }

    public string Name { get; }
    public int LedCount { get; }
    public string Url => _app.Urls.First();
    public string Host => new Uri(Url).Authority;
    /// <summary>Every state patch received, in order (for tests).</summary>
    public ConcurrentQueue<string> ReceivedCommands { get; } = new();

    public static async Task<FakeWledServer> StartAsync(int port = 0, string name = "Fake WLED", int leds = 60)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        var app = builder.Build();
        var server = new FakeWledServer(app, name, leds);
        server.Map();
        await app.StartAsync();
        return server;
    }

    private static JsonObject NewSegment(int id, int start, int stop, bool selected) => new()
    {
        ["id"] = id, ["start"] = start, ["stop"] = stop, ["len"] = stop - start, ["grp"] = 1, ["spc"] = 0, ["of"] = 0,
        ["on"] = true, ["frz"] = false, ["bri"] = 255, ["cct"] = 127, ["set"] = 0, ["n"] = "",
        ["col"] = new JsonArray(new JsonArray(255, 160, 0), new JsonArray(0, 0, 0), new JsonArray(0, 0, 0)),
        ["fx"] = 0, ["sx"] = 128, ["ix"] = 128, ["c1"] = 128, ["c2"] = 128, ["c3"] = 16,
        ["sel"] = selected, ["rev"] = false, ["mi"] = false, ["o1"] = false, ["o2"] = false, ["o3"] = false, ["pal"] = 0, ["si"] = 0, ["m12"] = 0,
    };

    private JsonObject Info() => new()
    {
        ["ver"] = "0.15.0-fake", ["vid"] = 2412100,
        ["leds"] = new JsonObject
        {
            ["count"] = LedCount, ["pwr"] = 420, ["fps"] = 42, ["maxpwr"] = 850, ["maxseg"] = 32,
            ["lc"] = 3, ["seglc"] = new JsonArray(3), ["rgbw"] = true, ["wv"] = 1, ["cct"] = 0,
        },
        ["str"] = false, ["name"] = Name, ["udpport"] = 21324, ["live"] = false, ["liveseg"] = -1,
        ["lm"] = "", ["lip"] = "", ["ws"] = _clients.Count, ["fxcount"] = EffectNames.Length, ["palcount"] = PaletteNames.Length,
        ["cpalcount"] = 0,
        ["wifi"] = new JsonObject { ["bssid"] = "00:11:22:33:44:55", ["rssi"] = -55, ["signal"] = 90, ["channel"] = 6 },
        ["fs"] = new JsonObject { ["u"] = 12, ["t"] = 983, ["pmt"] = _pmt },
        ["ndc"] = 0, ["arch"] = "esp32", ["core"] = "v4.4.7", ["freeheap"] = 180000,
        ["uptime"] = (long)(DateTime.UtcNow - _started).TotalSeconds, ["time"] = DateTime.Now.ToString("yyyy-M-d, HH:mm:ss"),
        ["opt"] = 79, ["brand"] = "WLED", ["product"] = "FOSS", ["mac"] = "aabbcc" + (Name.GetHashCode() & 0xFFFFFF).ToString("x6"), ["ip"] = "127.0.0.1",
        ["u"] = new JsonObject { ["Fake sensor"] = new JsonArray(21.5, " °C") },
    };

    private string StateInfoJson()
    {
        lock (_lock) return new JsonObject { ["state"] = _state.DeepClone(), ["info"] = Info() }.ToJsonString();
    }

    private void Map()
    {
        _app.UseWebSockets();
        _app.MapGet("/json/si", () => Results.Text(StateInfoJson(), "application/json"));
        _app.MapGet("/json", () => Results.Text(StateInfoJson(), "application/json"));
        _app.MapGet("/json/state", () => { lock (_lock) return Results.Text(_state.ToJsonString(), "application/json"); });
        _app.MapGet("/json/info", () => { lock (_lock) return Results.Text(Info().ToJsonString(), "application/json"); });
        _app.MapGet("/json/eff", () => Results.Json(EffectNames));
        _app.MapGet("/json/fxdata", () => Results.Json(EffectData));
        _app.MapGet("/json/pal", () => Results.Json(PaletteNames));
        _app.MapGet("/json/nodes", () => Results.Text("""{"nodes":[]}""", "application/json"));
        _app.MapGet("/json/palx", (int? page) =>
        {
            var p = new JsonObject
            {
                ["0"] = new JsonArray(new JsonArray(0, 255, 0, 0), new JsonArray(255, 0, 0, 255)),
                ["1"] = new JsonArray("r", "r", "r", "r"),
                ["2"] = new JsonArray("c1"),
                ["3"] = new JsonArray("c1", "c1", "c2", "c2"),
                ["4"] = new JsonArray("c3", "c2", "c1"),
                ["5"] = new JsonArray("c1", "c1", "c1", "c1", "c2", "c2", "c2", "c2", "c3", "c3", "c3", "c3", "c1", "c1", "c1", "c1"),
                ["11"] = new JsonArray(new JsonArray(0, 255, 0, 0), new JsonArray(85, 0, 255, 0), new JsonArray(170, 0, 0, 255), new JsonArray(255, 255, 0, 0)),
                ["13"] = new JsonArray(new JsonArray(0, 120, 0, 0), new JsonArray(128, 255, 104, 0), new JsonArray(255, 255, 200, 80)),
                ["6"] = new JsonArray(new JsonArray(0, 85, 0, 171), new JsonArray(64, 255, 64, 0), new JsonArray(128, 255, 0, 120), new JsonArray(255, 180, 0, 255)),
                ["7"] = new JsonArray(new JsonArray(0, 0, 40, 180), new JsonArray(128, 200, 220, 255), new JsonArray(255, 0, 40, 180)),
                ["8"] = new JsonArray(new JsonArray(0, 0, 0, 0), new JsonArray(80, 180, 0, 0), new JsonArray(160, 255, 80, 0), new JsonArray(255, 255, 255, 200)),
                ["9"] = new JsonArray(new JsonArray(0, 0, 20, 80), new JsonArray(100, 0, 100, 200), new JsonArray(200, 0, 200, 220), new JsonArray(255, 0, 40, 120)),
                ["10"] = new JsonArray(new JsonArray(0, 0, 60, 0), new JsonArray(128, 40, 160, 40), new JsonArray(255, 110, 200, 60)),
                ["14"] = new JsonArray(new JsonArray(0, 20, 80, 40), new JsonArray(128, 90, 160, 110), new JsonArray(255, 40, 100, 60)),
                ["15"] = new JsonArray(new JsonArray(0, 20, 120, 180), new JsonArray(128, 120, 220, 240), new JsonArray(255, 0, 80, 140)),
                ["16"] = new JsonArray(new JsonArray(0, 255, 0, 0), new JsonArray(128, 40, 0, 120), new JsonArray(255, 0, 0, 255)),
                ["20"] = new JsonArray(new JsonArray(0, 255, 190, 210), new JsonArray(85, 255, 235, 180), new JsonArray(170, 190, 240, 210), new JsonArray(255, 190, 210, 255)),
                ["21"] = new JsonArray(new JsonArray(0, 120, 0, 60), new JsonArray(128, 255, 90, 0), new JsonArray(255, 255, 200, 0)),
                ["22"] = new JsonArray(new JsonArray(0, 255, 220, 150), new JsonArray(128, 0, 180, 200), new JsonArray(255, 0, 90, 160)),
                ["35"] = new JsonArray(new JsonArray(0, 0, 0, 0), new JsonArray(90, 200, 20, 0), new JsonArray(180, 255, 140, 0), new JsonArray(255, 255, 255, 120)),
                ["36"] = new JsonArray(new JsonArray(0, 0, 0, 0), new JsonArray(64, 0, 40, 255), new JsonArray(128, 0, 200, 255), new JsonArray(192, 255, 60, 0), new JsonArray(255, 255, 220, 0)),
                ["39"] = new JsonArray(new JsonArray(0, 90, 20, 0), new JsonArray(128, 200, 90, 0), new JsonArray(255, 140, 30, 0)),
                ["40"] = new JsonArray(new JsonArray(0, 0, 0, 0), new JsonArray(128, 255, 0, 200), new JsonArray(255, 255, 255, 255)),
                ["38"] = new JsonArray(new JsonArray(0, 255, 180, 200), new JsonArray(128, 240, 120, 200), new JsonArray(255, 255, 220, 230)),
                ["44"] = new JsonArray(new JsonArray(0, 0, 150, 140), new JsonArray(128, 0, 150, 140), new JsonArray(129, 255, 100, 0), new JsonArray(255, 255, 100, 0)),
                ["49"] = new JsonArray(new JsonArray(0, 200, 20, 60), new JsonArray(128, 255, 120, 160), new JsonArray(255, 255, 200, 220)),
                ["50"] = new JsonArray(new JsonArray(0, 0, 20, 40), new JsonArray(80, 0, 220, 100), new JsonArray(160, 120, 0, 220), new JsonArray(255, 0, 40, 60)),
                ["51"] = new JsonArray(new JsonArray(0, 0, 30, 100), new JsonArray(128, 0, 160, 160), new JsonArray(255, 40, 200, 80)),
                ["54"] = new JsonArray(new JsonArray(0, 0, 40, 255), new JsonArray(128, 255, 255, 255), new JsonArray(255, 255, 60, 0)),
                ["57"] = new JsonArray(new JsonArray(0, 255, 0, 120), new JsonArray(128, 255, 200, 0), new JsonArray(255, 120, 0, 255)),
                ["43"] = new JsonArray(new JsonArray(0, 0, 0, 255), new JsonArray(128, 0, 200, 255), new JsonArray(255, 255, 255, 0)),
                ["56"] = new JsonArray(new JsonArray(0, 230, 160, 0), new JsonArray(128, 255, 60, 120), new JsonArray(255, 90, 0, 200)),
            };
            return Results.Text(new JsonObject { ["m"] = 0, ["p"] = p }.ToJsonString(), "application/json");
        });
        _app.MapGet("/presets.json", () => { lock (_lock) return Results.Text(_presets.ToJsonString(), "application/json"); });
        _app.MapPost("/json/state", async (HttpRequest req) => await HandlePost(req));
        _app.MapPost("/json", async (HttpRequest req) => await HandlePost(req));
        _app.Map("/ws", HandleWebSocket);
    }

    private async Task<IResult> HandlePost(HttpRequest req)
    {
        using var reader = new StreamReader(req.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();
        if (JsonNode.Parse(body) is not JsonObject patch) return Results.BadRequest();
        var verbose = patch["v"]?.GetValue<bool>() == true;
        ApplyPatch(patch);
        await BroadcastAsync();
        lock (_lock)
            return Results.Text(verbose ? _state.ToJsonString() : """{"success":true}""", "application/json");
    }

    private async Task HandleWebSocket(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        _clients[ws] = new Client();
        await SendTextAsync(ws, StateInfoJson());
        using var liveCts = new CancellationTokenSource();
        var liveTask = Task.Run(() => LiveLoopAsync(ws, liveCts.Token));
        var buf = new byte[16384];
        try
        {
            while (ws.State == WebSocketState.Open)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(buf, ctx.RequestAborted);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    ms.Write(buf, 0, r.Count);
                } while (!r.EndOfMessage);
                if (JsonNode.Parse(Encoding.UTF8.GetString(ms.ToArray())) is not JsonObject patch) continue;
                if (patch["lv"] is JsonValue lv) { _clients[ws].Live = lv.GetValue<bool>(); if (patch.Count == 1) continue; }
                ApplyPatch(patch);
                await BroadcastAsync();
            }
        }
        catch (Exception) { /* client went away */ }
        finally
        {
            liveCts.Cancel();
            _clients.TryRemove(ws, out _);
            try { await liveTask; } catch { }
        }
    }

    private async Task LiveLoopAsync(WebSocket ws, CancellationToken ct)
    {
        var t = 0;
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            await Task.Delay(100, ct);
            if (!_clients.TryGetValue(ws, out var client) || !client.Live) continue;
            var frame = new byte[2 + LedCount * 3];
            frame[0] = (byte)'L'; frame[1] = 1;
            bool on; int bri; JsonArray col;
            lock (_lock)
            {
                on = _state["on"]!.GetValue<bool>();
                bri = _state["bri"]!.GetValue<int>();
                col = (JsonArray)_state["seg"]![0]!["col"]![0]!.DeepClone();
            }
            for (var i = 0; i < LedCount; i++)
            {
                var wave = (Math.Sin((i + t) * 0.3) + 1) / 2;
                var k = on ? bri / 255.0 * (0.3 + 0.7 * wave) : 0;
                for (var c = 0; c < 3; c++) frame[2 + i * 3 + c] = (byte)(col[c]!.GetValue<int>() * k);
            }
            t++;
            await client.Lock.WaitAsync(ct);
            try { await ws.SendAsync(frame, WebSocketMessageType.Binary, true, ct); } catch { return; }
            finally { client.Lock.Release(); }
        }
    }

    private async Task BroadcastAsync()
    {
        var json = StateInfoJson();
        foreach (var ws in _clients.Keys) await SendTextAsync(ws, json);
    }

    private async Task SendTextAsync(WebSocket ws, string text)
    {
        if (!_clients.TryGetValue(ws, out var client)) return;
        await client.Lock.WaitAsync();
        try { await ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None); }
        catch { /* ignore */ }
        finally { client.Lock.Release(); }
    }

    public JsonObject Snapshot() { lock (_lock) return (JsonObject)_state.DeepClone(); }
    public JsonObject PresetsSnapshot() { lock (_lock) return (JsonObject)_presets.DeepClone(); }

    private static readonly HashSet<string> Ignored = ["v", "lv", "rb", "time", "psave", "pdel", "n", "ql", "ib", "sb", "sc", "o", "playlist", "seg", "ps", "pl", "nl", "udpn"];

    public void ApplyPatch(JsonObject patch)
    {
        ReceivedCommands.Enqueue(patch.ToJsonString());
        lock (_lock)
        {
            if (patch["pdel"] is JsonValue pdel) { _presets.Remove(pdel.ToString()); _pmt++; }
            if (patch["psave"] is JsonValue psave)
            {
                var id = psave.ToString();
                JsonObject saved;
                if (patch["playlist"] is JsonObject pl)
                    saved = new JsonObject { ["playlist"] = pl.DeepClone(), ["on"] = true };
                else
                {
                    saved = (JsonObject)_state.DeepClone();
                    saved.Remove("ps"); saved.Remove("pl"); saved.Remove("nl"); saved.Remove("udpn"); saved.Remove("lor");
                }
                saved["n"] = patch["n"]?.DeepClone() ?? $"Preset {id}";
                if (patch["ql"] is { } ql) saved["ql"] = ql.DeepClone();
                _presets[id] = saved;
                _pmt++;
                return;
            }
            if (patch["ps"] is JsonValue ps && _presets[ps.ToString()] is JsonObject preset)
            {
                if (preset["playlist"] is JsonObject) { _state["pl"] = ps.GetValue<int>(); _state["ps"] = ps.GetValue<int>(); }
                else
                {
                    var p = (JsonObject)preset.DeepClone();
                    p.Remove("n"); p.Remove("ql");
                    ApplyStateFields(p);
                    _state["ps"] = ps.GetValue<int>();
                }
            }
            if (patch["pl"] is JsonValue plv && plv.GetValue<int>() < 0) _state["pl"] = -1;
            ApplyStateFields(patch);
        }
    }

    private void ApplyStateFields(JsonObject patch)
    {
        foreach (var (k, v) in patch)
            if (!Ignored.Contains(k) && v is not null) _state[k] = v.DeepClone();
        foreach (var k in new[] { "nl", "udpn" })
            if (patch[k] is JsonObject o)
                foreach (var (kk, vv) in o) _state[k]![kk] = vv?.DeepClone();

        var segs = (JsonArray)_state["seg"]!;
        if (patch["seg"] is JsonArray arr)
        {
            foreach (var n in arr.OfType<JsonObject>())
            {
                var id = n["id"]?.GetValue<int>() ?? 0;
                var existing = segs.OfType<JsonObject>().FirstOrDefault(s => s["id"]!.GetValue<int>() == id);
                if (n["stop"] is JsonValue stop && stop.GetValue<int>() == 0)
                {
                    if (existing is not null && segs.Count > 1) segs.Remove(existing);
                    continue;
                }
                if (existing is null)
                {
                    existing = NewSegment(id, n["start"]?.GetValue<int>() ?? 0, n["stop"]?.GetValue<int>() ?? LedCount, false);
                    segs.Add(existing);
                }
                MergeSegment(existing, n);
            }
        }
        else if (patch["seg"] is JsonObject one)
        {
            var targets = segs.OfType<JsonObject>().Where(s => s["sel"]!.GetValue<bool>()).ToList();
            if (targets.Count == 0) targets.Add((JsonObject)segs[0]!);
            foreach (var s in targets) MergeSegment(s, one);
        }
        if (patch.ContainsKey("seg") || patch.ContainsKey("bri") || patch.ContainsKey("on"))
            if (!patch.ContainsKey("ps")) _state["ps"] = -1;
    }

    private static void MergeSegment(JsonObject seg, JsonObject patch)
    {
        foreach (var (k, v) in patch)
        {
            if (k == "id" || v is null) continue;
            if (k == "col" && v is JsonArray cols)
            {
                var cur = (JsonArray)seg["col"]!;
                for (var i = 0; i < cols.Count && i < 3; i++)
                    if (cols[i] is JsonArray c && c.Count >= 3) cur[i] = c.DeepClone();
                continue;
            }
            seg[k] = v.DeepClone();
        }
        seg["len"] = seg["stop"]!.GetValue<int>() - seg["start"]!.GetValue<int>();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var ws in _clients.Keys)
        {
            try { ws.Abort(); } catch { }
        }
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
