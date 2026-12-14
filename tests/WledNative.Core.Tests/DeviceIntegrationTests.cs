using System.Text.Json.Nodes;
using WledNative.Core.Api;
using WledNative.FakeDevice;

namespace WledNative.Core.Tests;

public class DeviceIntegrationTests
{
    private static async Task WaitFor(Func<bool> condition, int timeoutMs = 8000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Condition not met");
            await Task.Delay(25);
        }
    }

    [Fact]
    public async Task Connects_LoadsCatalog_AndReceivesPushedState()
    {
        await using var fake = await FakeWledServer.StartAsync(leds: 30);
        await using var dev = new WledDevice(fake.Host);
        dev.Start();

        await WaitFor(() => dev.Status == ConnectionStatus.Online && dev.Presets.Count > 0);
        Assert.Equal(FakeWledServer.EffectNames.Length, dev.Effects.Count);
        Assert.Equal("Spark rate", dev.Effects.Single(e => e.Name == "Fire 2012").Metadata.Sliders[1]);
        Assert.Equal(FakeWledServer.PaletteNames.Length, dev.Palettes.Count);
        Assert.NotEmpty(dev.Palettes[11].Stops);
        Assert.Equal(30, dev.Info!.Leds.Count);
        Assert.Equal(["Warm white", "Rainbow"], dev.Presets.Select(p => p.Name));

        // A change made by someone else is pushed over the WebSocket.
        using var other = new WledClient(fake.Host);
        await other.PostStateAsync(new JsonObject { ["bri"] = 42 }, ct: TestContext.Current.CancellationToken);
        await WaitFor(() => dev.State!.Brightness == 42);
    }

    [Fact]
    public async Task Patch_CoalescesRapidChangesIntoFewMessages()
    {
        await using var fake = await FakeWledServer.StartAsync();
        await using var dev = new WledDevice(fake.Host);
        dev.Start();
        await WaitFor(() => dev.Status == ConnectionStatus.Online);
        while (fake.ReceivedCommands.TryDequeue(out _)) { }

        for (var i = 1; i <= 50; i++) dev.Patch(new JsonObject { ["bri"] = i });
        dev.Patch(new JsonObject { ["seg"] = new JsonObject { ["sx"] = 200 } });
        dev.Patch(new JsonObject { ["seg"] = new JsonObject { ["ix"] = 33 } });

        await WaitFor(() => fake.Snapshot()["bri"]!.GetValue<int>() == 50 && fake.Snapshot()["seg"]![0]!["ix"]!.GetValue<int>() == 33);
        Assert.True(fake.ReceivedCommands.Count <= 3, $"expected coalescing, got {fake.ReceivedCommands.Count} messages");
        Assert.Equal(200, fake.Snapshot()["seg"]![0]!["sx"]!.GetValue<int>());
    }

    [Fact]
    public async Task SavesAndDeletesPresets_AndStreamsLiveFrames()
    {
        await using var fake = await FakeWledServer.StartAsync(leds: 12);
        await using var dev = new WledDevice(fake.Host);
        var frames = 0;
        dev.LiveFrameReceived += (_, f) => { if (f.Pixels.Length == 12) Interlocked.Increment(ref frames); };
        dev.Start();
        await WaitFor(() => dev.Status == ConnectionStatus.Online && dev.Presets.Count == 2);

        await dev.SendAsync(new JsonObject { ["psave"] = 5, ["n"] = "Mine", ["ib"] = true, ["sb"] = true }, TestContext.Current.CancellationToken);
        await WaitFor(() => dev.Presets.Any(p => p.Id == 5 && p.Name == "Mine")); // reloaded via info.fs.pmt change

        await dev.SendAsync(new JsonObject { ["pdel"] = 5 }, TestContext.Current.CancellationToken);
        await WaitFor(() => dev.Presets.All(p => p.Id != 5));

        dev.SetLiveView(true);
        await WaitFor(() => frames >= 2);
    }

    [Fact]
    public async Task GoesOffline_WhenDeviceUnreachable()
    {
        await using var dev = new WledDevice("127.0.0.1:1");
        dev.Start();
        await WaitFor(() => dev.Status == ConnectionStatus.Offline, 20000);
        Assert.NotNull(dev.LastError);
    }
}
