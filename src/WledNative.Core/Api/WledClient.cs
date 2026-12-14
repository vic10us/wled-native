using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WledNative.Core.Models;

namespace WledNative.Core.Api;

/// <summary>HTTP client for the WLED JSON API (https://kno.wled.ge/interfaces/json-api/).</summary>
public sealed class WledClient : IDisposable
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public WledClient(string host, HttpMessageHandler? handler = null)
    {
        BaseUri = BuildBaseUri(host);
        _ownsHttp = true;
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.BaseAddress = BaseUri;
        _http.Timeout = TimeSpan.FromSeconds(8);
    }

    public Uri BaseUri { get; }

    public static Uri BuildBaseUri(string host)
    {
        host = host.Trim();
        if (!host.Contains("://")) host = "http://" + host;
        var b = new UriBuilder(host) { Path = "/" };
        return b.Uri;
    }

    public Task<StateInfo?> GetStateInfoAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<StateInfo>("json/si", JsonOptions, ct);

    public Task<WledState?> GetStateAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<WledState>("json/state", JsonOptions, ct);

    public Task<WledInfo?> GetInfoAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<WledInfo>("json/info", JsonOptions, ct);

    public async Task<IReadOnlyList<WledNode>> GetNodesAsync(CancellationToken ct = default)
    {
        var r = await _http.GetFromJsonAsync<NodesResponse>("json/nodes", JsonOptions, ct);
        return r?.Nodes ?? [];
    }

    /// <summary>Loads effect names and their metadata.</summary>
    public async Task<IReadOnlyList<EffectInfo>> GetEffectsAsync(CancellationToken ct = default)
    {
        var names = await _http.GetFromJsonAsync<List<string>>("json/eff", JsonOptions, ct) ?? [];
        List<string>? meta = null;
        try { meta = await _http.GetFromJsonAsync<List<string>>("json/fxdata", JsonOptions, ct); }
        catch (HttpRequestException) { /* older firmware has no fxdata */ }
        catch (JsonException) { }

        var list = new List<EffectInfo>(names.Count);
        for (var i = 0; i < names.Count; i++)
        {
            var raw = meta is not null && i < meta.Count ? meta[i] : null;
            // Older firmware embeds metadata in the name itself: "Name@...".
            var name = names[i];
            var at = name.IndexOf('@');
            if (at >= 0) { raw ??= name[at..]; name = name[..at]; }
            list.Add(new EffectInfo { Id = i, Name = name, Metadata = EffectMetadata.Parse(raw) });
        }
        return list;
    }

    /// <summary>Loads palette names and, when available, gradient previews.</summary>
    public async Task<IReadOnlyList<PaletteInfo>> GetPalettesAsync(bool withPreviews = true, CancellationToken ct = default)
    {
        var names = await _http.GetFromJsonAsync<List<string>>("json/pal", JsonOptions, ct) ?? [];
        var list = names.Select((n, i) => new PaletteInfo { Id = i, Name = n }).ToList();
        if (!withPreviews) return list;

        var byId = new Dictionary<int, PaletteInfo>();
        foreach (var p in list) byId[p.Id] = p;
        try
        {
            var page = 0;
            var maxPage = 0;
            do
            {
                var json = await _http.GetFromJsonAsync<JsonObject>($"json/palx?page={page}", JsonOptions, ct);
                if (json is null) break;
                maxPage = Playlist.Int(json["m"]) ?? 0;
                if (json["p"] is JsonObject pages)
                {
                    foreach (var (k, v) in pages)
                    {
                        if (!int.TryParse(k, out var id)) continue;
                        var stops = ParsePaletteStops(v);
                        if (byId.TryGetValue(id, out var info)) info.Stops = stops;
                        else if (id >= 200)
                        {
                            // Custom palettes live at ids 255, 254, ... and are not named by /json/pal.
                            var custom = new PaletteInfo { Id = id, Name = $"* Custom {255 - id}", Stops = stops };
                            byId[id] = custom;
                            list.Add(custom);
                        }
                    }
                }
                page++;
            } while (page <= maxPage && page < 64);
        }
        catch (HttpRequestException) { }
        catch (JsonException) { }
        return list;
    }

    internal static IReadOnlyList<PaletteStop> ParsePaletteStops(JsonNode? node)
    {
        if (node is not JsonArray arr || arr.Count == 0) return [];
        var stops = new List<PaletteStop>(arr.Count);
        for (var i = 0; i < arr.Count; i++)
        {
            var e = arr[i];
            if (e is JsonArray a && a.Count >= 4)
            {
                stops.Add(new PaletteStop(Playlist.Int(a[0]) ?? 0,
                    new WledColor((byte)(Playlist.Int(a[1]) ?? 0), (byte)(Playlist.Int(a[2]) ?? 0), (byte)(Playlist.Int(a[3]) ?? 0))));
            }
            else if (e is JsonValue v && v.TryGetValue<string>(out var s))
            {
                var pos = arr.Count == 1 ? 0 : (int)Math.Round(255.0 * i / (arr.Count - 1));
                stops.Add(new PaletteStop(pos, WledColor.Black, s));
            }
        }
        return stops;
    }

    public async Task<IReadOnlyList<Preset>> GetPresetsAsync(CancellationToken ct = default)
    {
        using var resp = await _http.GetAsync("presets.json", ct);
        if (!resp.IsSuccessStatusCode) return [];
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(text)) return [];
        var node = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true });
        return Preset.ParseAll(node as JsonObject);
    }

    /// <summary>POSTs a state patch. When <paramref name="returnState"/> is set the full new state is returned.</summary>
    public async Task<WledState?> PostStateAsync(JsonObject patch, bool returnState = false, CancellationToken ct = default)
    {
        var body = patch.DeepClone().AsObject();
        if (returnState) body["v"] = true;
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var resp = await _http.PostAsync("json/state", content, ct);
        resp.EnsureSuccessStatusCode();
        if (!returnState) return null;
        return await resp.Content.ReadFromJsonAsync<WledState>(JsonOptions, ct);
    }

    /// <summary>Raw device configuration (<c>/json/cfg</c>), used by the settings pages.</summary>
    public Task<JsonObject?> GetConfigAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<JsonObject>("json/cfg", JsonOptions, ct);

    public async Task PostConfigAsync(JsonObject cfg, CancellationToken ct = default)
    {
        using var content = new StringContent(cfg.ToJsonString(), Encoding.UTF8, "application/json");
        using var resp = await _http.PostAsync("json/cfg", content, ct);
        resp.EnsureSuccessStatusCode();
    }

    public Task RebootAsync(CancellationToken ct = default) => PostStateAsync(new JsonObject { ["rb"] = true }, false, ct);

    /// <summary>Sets the device clock to the given time (local wall time as unix seconds, like the web UI does).</summary>
    public Task SyncTimeAsync(DateTimeOffset now, CancellationToken ct = default) =>
        PostStateAsync(new JsonObject { ["time"] = now.ToUnixTimeSeconds() + (long)now.Offset.TotalSeconds }, false, ct);

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}
