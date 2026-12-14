using System.Buffers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WledNative.Core.Models;

namespace WledNative.Core.Api;

/// <summary>A frame of the live LED preview (<c>{"lv":true}</c> over the WebSocket).</summary>
public sealed class LiveFrame
{
    public required WledColor[] Pixels { get; init; }
    /// <summary>Matrix width for 2D setups, 0 for strips.</summary>
    public int Width { get; init; }
    public int Height { get; init; }

    /// <summary>Parses the binary live frame: 'L', version, [w, h,] then RGB triplets.</summary>
    public static LiveFrame? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2 || data[0] != (byte)'L') return null;
        int w = 0, h = 0, offset = 2;
        if (data[1] == 2)
        {
            if (data.Length < 4) return null;
            w = data[2]; h = data[3]; offset = 4;
        }
        var count = (data.Length - offset) / 3;
        var px = new WledColor[count];
        for (var i = 0; i < count; i++)
        {
            var o = offset + i * 3;
            px[i] = new WledColor(data[o], data[o + 1], data[o + 2]);
        }
        return new LiveFrame { Pixels = px, Width = w, Height = h };
    }
}

/// <summary>WLED WebSocket connection at <c>ws://host/ws</c>: pushes state/info and live LED frames.</summary>
public sealed class WledSocket : IAsyncDisposable
{
    private readonly Uri _uri;
    private ClientWebSocket? _ws;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public WledSocket(Uri httpBase)
    {
        var b = new UriBuilder(httpBase) { Scheme = httpBase.Scheme == "https" ? "wss" : "ws", Path = "/ws" };
        _uri = b.Uri;
    }

    public event Action<StateInfo>? StateInfoReceived;
    public event Action<LiveFrame>? LiveFrameReceived;

    public bool IsConnected => _ws?.State == WebSocketState.Open;

    public async Task ConnectAsync(CancellationToken ct)
    {
        _ws?.Dispose();
        _ws = new ClientWebSocket();
        _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        await _ws.ConnectAsync(_uri, timeout.Token);
    }

    /// <summary>Receives until the socket closes or <paramref name="ct"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var ws = _ws ?? throw new InvalidOperationException("Not connected");
        var buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        using var ms = new MemoryStream();
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                ms.SetLength(0);
                WebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(buffer, ct);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    ms.Write(buffer, 0, r.Count);
                } while (!r.EndOfMessage);

                var data = ms.GetBuffer().AsSpan(0, (int)ms.Length);
                if (r.MessageType == WebSocketMessageType.Binary)
                {
                    var frame = LiveFrame.Parse(data);
                    if (frame is not null) LiveFrameReceived?.Invoke(frame);
                }
                else
                {
                    HandleText(data);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private void HandleText(ReadOnlySpan<byte> data)
    {
        StateInfo? si;
        try { si = JsonSerializer.Deserialize<StateInfo>(data, WledClient.JsonOptions); }
        catch (JsonException) { return; }
        if (si is { State: not null } or { Info: not null }) StateInfoReceived?.Invoke(si);
    }

    public async Task SendAsync(JsonObject message, CancellationToken ct = default)
    {
        var ws = _ws;
        if (ws is null || ws.State != WebSocketState.Open) throw new InvalidOperationException("WebSocket not connected");
        var bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
        await _sendLock.WaitAsync(ct);
        try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct); }
        finally { _sendLock.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        var ws = _ws;
        _ws = null;
        if (ws is null) return;
        try
        {
            if (ws.State == WebSocketState.Open)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", cts.Token);
            }
        }
        catch { /* best effort */ }
        ws.Dispose();
    }
}
