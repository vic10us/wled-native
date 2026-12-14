using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WledNative.App.ViewModels;
using WledNative.App.Views;
using WledNative.Core.Api;
using WledNative.Core.Storage;
using WledNative.FakeDevice;

[assembly: AvaloniaTestApplication(typeof(WledNative.App.Tests.TestAppBuilder))]

namespace WledNative.App.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public class UiTests
{
    /// <summary>Where screenshots go; override with WLED_SCREENSHOT_DIR.</summary>
    private static readonly string ShotDir =
        Environment.GetEnvironmentVariable("WLED_SCREENSHOT_DIR") ?? Path.Combine(AppContext.BaseDirectory, "screenshots");

    private static async Task Pump(Func<bool> until, int timeoutMs = 10000, Func<string>? describe = null)
    {
        var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!until())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException("UI condition not met. " + describe?.Invoke());
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static void Shot(Window w, string name)
    {
        Directory.CreateDirectory(ShotDir);
        Dispatcher.UIThread.RunJobs();
        #pragma warning disable CS0618
        w.CaptureRenderedFrame()?.Save(Path.Combine(ShotDir, name + ".png"));
#pragma warning restore CS0618
    }

    private static (MainViewModel vm, string dir) NewVm(params string[] hosts)
    {
        var dir = Path.Combine(Path.GetTempPath(), "wledtest-" + Guid.NewGuid().ToString("N"));
        var store = new AppSettingsStore(dir);
        store.Save(new AppSettings
        {
            AutoDiscover = false,
            Devices = hosts.Select(h => new SavedDevice { Host = h }).ToList(),
        });
        return (new MainViewModel(store), dir);
    }

    [AvaloniaFact]
    public async Task MainWindow_ControlsFakeDevices_AndRendersAllTabs()
    {
        await using var a = await FakeWledServer.StartAsync(name: "Living Room", leds: 60);
        await using var b = await FakeWledServer.StartAsync(name: "Desk Strip", leds: 30);
        var (vm, _) = NewVm(a.Host, b.Host);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        vm.Start();
        Assert.Equal(2, vm.Devices.Count);

        await Pump(() => vm.Devices.All(d => d.IsOnline && d.HasState && d.Presets.Count == 2 && d.Effects.Count > 0), 10000,
            () => string.Join(" | ", vm.Devices.Select(d => $"{d.Host} {d.Status} state={d.HasState} presets={d.Presets.Count} fx={d.Effects.Count} err={d.Device.LastError}")));
        await Pump(() => vm.SelectedDevice?.LiveFrame is not null, 10000, () => $"sel={vm.SelectedDevice?.Host} status={vm.SelectedDevice?.Status} live={vm.LivePreview} err={vm.SelectedDevice?.Device.LastError}");
        var dev = vm.SelectedDevice!;
        // Connecting must never change the device: no state commands other than the live-view request.
        Assert.Empty(a.ReceivedCommands.Concat(b.ReceivedCommands));
        Assert.Equal(128, dev.Brightness);
        Assert.Equal("Living Room", dev.Name);
        Assert.Equal("Desk Strip", vm.Devices[1].Name);
        Assert.True(dev.HasWhite);
        Assert.Contains(dev.EffectParams, p => p.IsVisible);
        Shot(window, "01-lights");

        // Brightness slider -> device
        dev.Brightness = 77;
        await Pump(() => a.Snapshot()["bri"]!.GetValue<int>() == 77);

        // Pick an effect -> labels follow metadata, device gets fx id
        dev.SelectedEffect = dev.Effects.First(e => e.Name == "Fire 2012");
        await Pump(() => a.Snapshot()["seg"]![0]!["fx"]!.GetValue<int>() == 21);
        Assert.Equal("Spark rate", dev.EffectParams[1].Label);
        Assert.False(dev.EffectParams[2].IsVisible);
        Assert.Equal("Boost", dev.EffectOptions[0].Label);

        // Color editor -> slot 1 of selected segments
        dev.EditorColor = Avalonia.Media.Color.FromRgb(10, 20, 250);
        await Pump(() => a.Snapshot()["seg"]![0]!["col"]![0]![2]!.GetValue<int>() == 250);

        // Palette
        dev.SelectedPalette = dev.Palettes.First(p => p.Name == "Sunset");
        await Pump(() => a.Snapshot()["seg"]![0]!["pal"]!.GetValue<int>() == 13);
        Shot(window, "02-lights-fire");

        // Presets: apply
        await dev.ApplyPresetCommand.ExecuteAsync(dev.Presets.First(p => p.Name == "Rainbow"));
        await Pump(() => a.Snapshot()["ps"]!.GetValue<int>() == 2);

        // Multi-device group control
        foreach (var d in vm.Devices) d.IsChecked = true;
        await vm.GroupOffCommand.ExecuteAsync(null);
        await Pump(() => !a.Snapshot()["on"]!.GetValue<bool>() && !b.Snapshot()["on"]!.GetValue<bool>());
        await vm.GroupOnCommand.ExecuteAsync(null);
        await Pump(() => a.Snapshot()["on"]!.GetValue<bool>() && b.Snapshot()["on"]!.GetValue<bool>());
        await vm.CopyLookToCheckedCommand.ExecuteAsync(null);
        await Pump(() => b.Snapshot()["seg"]![0]!["fx"]!.GetValue<int>() == a.Snapshot()["seg"]![0]!["fx"]!.GetValue<int>());

        // Visit every tab for screenshots (also proves the templates/bindings load)
        var tabs = window.GetVisualDescendants().OfType<TabControl>().First();
        var names = new[] { "01-lights", "03-segments", "04-presets", "05-timer-sync", "06-info" };
        for (var i = 1; i < tabs.ItemCount; i++)
        {
            tabs.SelectedIndex = i;
            await Pump(() => true);
            await Task.Delay(100);
            if (i == 2) { dev.NewPlaylistCommand.Execute(null); Dispatcher.UIThread.RunJobs(); }
            Shot(window, names[i]);
        }

        // Segment add
        dev.AddSegmentCommand.Execute(null);
        await Pump(() => dev.Segments.Count == 2);

        // Second device selected
        vm.SelectedDevice = vm.Devices[1];
        tabs.SelectedIndex = 0;
        await Pump(() => vm.Devices[1].LiveFrame is not null);
        Shot(window, "07-second-device");

        vm.Shutdown();
        window.Close();
    }

    [AvaloniaFact]
    public async Task EmptyState_AndOfflineDevice_Render()
    {
        var (vm, _) = NewVm();
        var window = new MainWindow { DataContext = vm, Width = 1100, Height = 700 };
        window.Show();
        vm.Start();
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.HasDevices);
        Shot(window, "08-empty");

        vm.NewDeviceHost = "127.0.0.1:1";
        vm.AddDeviceCommand.Execute(null);
        await Pump(() => vm.Devices[0].Status == ConnectionStatus.Offline, 20000);
        Shot(window, "09-offline");
        vm.Shutdown();
        window.Close();
    }
}
