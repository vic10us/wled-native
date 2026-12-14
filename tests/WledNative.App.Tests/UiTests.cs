using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WledNative.App.Controls;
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

    private static (MainViewModel vm, string dir) NewVm(UiMode? mode, params (string host, string? room)[] hosts)
    {
        var dir = Path.Combine(Path.GetTempPath(), "wledtest-" + Guid.NewGuid().ToString("N"));
        var store = new AppSettingsStore(dir);
        store.Save(new AppSettings
        {
            AutoDiscover = false,
            Mode = mode,
            Devices = hosts.Select(h => new SavedDevice { Host = h.host, Room = h.room }).ToList(),
        });
        return (new MainViewModel(store), dir);
    }

    private static TabControl Tabs(Window w) => w.GetVisualDescendants().OfType<TabControl>().First(t => t.IsEffectivelyVisible);

    private static async Task SelectTab(Window w, string header)
    {
        var tabs = Tabs(w);
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().First(t => (string?)t.Header == header);
        await Pump(() => true);
        await Task.Delay(120);
        Dispatcher.UIThread.RunJobs();
    }

    private static int Fx(FakeWledServer d) => d.Snapshot()["seg"]![0]!["fx"]!.GetValue<int>();

    [AvaloniaFact]
    public async Task Redesign_ModesHomeLooksPickerAndPalette()
    {
        await using var a = await FakeWledServer.StartAsync(name: "TV backlight", leds: 60);
        await using var b = await FakeWledServer.StartAsync(name: "Desk strip", leds: 30);
        var (vm, _) = NewVm(null, (a.Host, "Living room"), (b.Host, "Office"));
        var window = new MainWindow { DataContext = vm, Width = 1360, Height = 880 };
        window.Show();
        vm.Start();
        vm.Theme = "Dark";

        // ---- First run asks for a mode; nothing is sent to the lights while connecting ----
        Assert.True(vm.ShowModePicker);
        await Pump(() => vm.Devices.All(d => d.IsOnline && d.HasState && d.Presets.Count == 2 && d.Effects.Count > 100 && d.Looks.Count > 0), 15000,
            () => string.Join(" | ", vm.Devices.Select(d => $"{d.Host} {d.Status} state={d.HasState} presets={d.Presets.Count} fx={d.Effects.Count} looks={d.Looks.Count} err={d.Device.LastError}")));
        Assert.Empty(a.ReceivedCommands.Concat(b.ReceivedCommands));
        Shot(window, "00-mode-picker");
        vm.ChooseModeCommand.Execute(UiMode.Intermediate);
        Assert.False(vm.ShowModePicker);

        // ---- Home: rooms, cards ----
        Assert.True(vm.ShowHome);
        Assert.Equal(["All", "Living room", "Office"], vm.RoomTabs.Select(t => t.Id));
        Assert.Equal(2, vm.HomeDevices.Count);
        vm.PickRoomCommand.Execute(vm.RoomTabs[2]);
        Assert.Equal("Desk strip", Assert.Single(vm.HomeDevices).Name);
        vm.PickRoomCommand.Execute(vm.RoomTabs[0]);
        Shot(window, "01-home");

        // ---- Group bar: tick both, apply a look to both ----
        foreach (var d in vm.Devices) d.IsChecked = true;
        await vm.GroupOffCommand.ExecuteAsync(null);
        await Pump(() => !a.Snapshot()["on"]!.GetValue<bool>() && !b.Snapshot()["on"]!.GetValue<bool>());
        await vm.GroupOnCommand.ExecuteAsync(null);
        await Pump(() => a.Snapshot()["on"]!.GetValue<bool>() && b.Snapshot()["on"]!.GetValue<bool>());
        var groupLook = vm.GroupLooks.First(l => l.Effect == "Fire 2012" || l.Effect == "Pacifica" || l.Effect == "Twinklefox");
        vm.SelectedGroupLook = groupLook;
        await Pump(() => Fx(a) != 0 && Fx(b) == Fx(a));
        Shot(window, "02-home-group-bar");
        vm.CheckNoneCommand.Execute(null);

        // ---- Device page opens on Looks; moods filter; hover previews then restores ----
        var dev = vm.Devices[0];
        vm.OpenDeviceCommand.Execute(dev);
        Assert.True(vm.ShowDevice);
        Assert.True(dev.IsCurrent);
        dev.UndoCommand.Execute(null); // back from the group look to the start state
        await Pump(() => Fx(a) == 0);
        Assert.Contains(dev.Moods, m => m.Id == "Cozy" && m.Count > 0);
        Assert.DoesNotContain(dev.Looks, l => l.Look.Effect is "Metaballs" or "Gravcenter"); // 2D / audio hidden on a strip without a mic
        Assert.False(string.IsNullOrEmpty(dev.LooksNote));
        dev.PickMoodCommand.Execute(dev.Moods.First(m => m.Id == "Cozy"));
        Assert.All(dev.Looks, l => Assert.Equal("Cozy", l.Mood));
        var cozy = dev.Looks.First(l => l.Look.Effect != "Solid");
        var cozyFx = dev.Device.Effects.First(e => e.Name == cozy.Look.Effect).Id;
        dev.PreviewLook(cozy);
        await Pump(() => Fx(a) == cozyFx);
        Assert.Equal($"Trying “{cozy.Name}”", dev.NowShowing);
        Shot(window, "03-looks-trying");
        dev.EndPreview(cozy);
        await Pump(() => Fx(a) == 0);

        // Click keeps it, Undo goes back
        dev.ApplyLookCommand.Execute(cozy);
        await Pump(() => Fx(a) == cozyFx);
        Assert.True(dev.CanUndo);
        Assert.True(cozy.IsActive);
        dev.ToggleFavoriteLookCommand.Execute(cozy);
        Assert.True(vm.Prefs.IsFavoriteLook(cozy.Name));
        Shot(window, "04-looks-applied");
        dev.UndoCommand.Execute(null);
        await Pump(() => Fx(a) == 0);

        // ---- Smart picker ----
        await SelectTab(window, "Effects");
        Assert.True(dev.OnlySupported);
        Assert.DoesNotContain(dev.AllEffects, e => !e.Supported);
        Assert.Contains(dev.Families, f => f.Id == "fire" && f.Count > 0);
        Assert.DoesNotContain(dev.Families, f => f.Id == "matrix" && f.Count > 0);
        dev.PickFamilyCommand.Execute(dev.Families.First(f => f.Id == "fire"));
        Assert.All(dev.Effects, e => Assert.Equal("fire", e.Family));
        dev.PickEffectCommand.Execute(dev.Effects.First(e => e.Name == "Fire 2012"));
        await Pump(() => Fx(a) == 21);
        Assert.Equal("Spark rate", dev.EffectParams[1].Label);
        Assert.False(dev.EffectOptions[0].IsVisible); // "Boost" option is Pro-only
        Assert.True(dev.ShowPalette);
        Assert.NotEmpty(dev.SuggestedPalettes);
        Assert.Contains(dev.PaletteGroups, g => g.Name == WledNative.Core.Catalog.PaletteGroups.Warm && g.Palettes.Any(p => p.Name == "Lava"));
        Assert.Contains(dev.PaletteGroups, g => g.Name == WledNative.Core.Catalog.PaletteGroups.Cool && g.Palettes.Any(p => p.Name == "Ocean"));
        dev.PickPaletteCommand.Execute(dev.AllPalettes.First(p => p.Name == "Sunset"));
        await Pump(() => a.Snapshot()["seg"]![0]!["pal"]!.GetValue<int>() == 13);
        Shot(window, "05-picker-fire");
        // Search spans families
        dev.EffectFilter = "ocean";
        Assert.Contains(dev.Effects, e => e.Name == "Pacifica");
        dev.EffectFilter = "";
        // Effects that ignore palettes hide the palette list
        dev.PickFamilyCommand.Execute(dev.Families.First(f => f.Id == "solid"));
        dev.PickEffectCommand.Execute(dev.Effects.First(e => e.Name == "Solid"));
        await Pump(() => Fx(a) == 0);
        Assert.False(dev.ShowPalette);
        Shot(window, "06-picker-solid");
        // Hide an effect, then bring it back
        var hideMe = dev.AllEffects.First(e => e.Name == "Blink");
        dev.HideEffectCommand.Execute(hideMe);
        await Pump(() => dev.AllEffects.All(e => e.Name != "Blink"));
        dev.UnhideAllCommand.Execute(null);
        await Pump(() => dev.AllEffects.Any(e => e.Name == "Blink"));

        // Recent rail has the history
        Assert.True(dev.History.Count >= 2);

        // ---- Classic controls still work ----
        dev.Brightness = 77;
        await Pump(() => a.Snapshot()["bri"]!.GetValue<int>() == 77);
        dev.EditorColor = Avalonia.Media.Color.FromRgb(10, 20, 250);
        await Pump(() => a.Snapshot()["seg"]![0]!["col"]![0]![2]!.GetValue<int>() == 250);
        // RGBW: the white channel shows up in the swatches, not just the RGB part
        dev.EditorWhite = 200;
        await Pump(() => a.Snapshot()["seg"]![0]!["col"]![0]![3]!.GetValue<int>() == 200);
        await Pump(() => ((Avalonia.Media.ISolidColorBrush)dev.ColorSlots[0].Display).Color.R > 150);
        Assert.True(((Avalonia.Media.ISolidColorBrush)dev.ColorSlots[0].Display).Color.G > 150);
        await dev.ApplyPresetCommand.ExecuteAsync(dev.Presets.First(p => p.Name == "Rainbow"));
        await Pump(() => a.Snapshot()["ps"]!.GetValue<int>() == 2);

        foreach (var (tab, file) in new[] { ("Color", "07-color"), ("Presets", "08-presets"), ("Segments", "09-segments"), ("Timer & Sync", "10-timer-sync") })
        {
            await SelectTab(window, tab);
            if (tab == "Presets") { dev.NewPlaylistCommand.Execute(null); Dispatcher.UIThread.RunJobs(); }
            Shot(window, file);
        }

        // ---- Ctrl+K ----
        vm.OpenPaletteCommand.Execute(null);
        vm.CommandQuery = "fire 2";
        Assert.Equal("Fire 2012", vm.CommandResults.First().Label);
        Shot(window, "11-command-palette");
        await vm.RunCommandCommand.ExecuteAsync(null);
        Assert.False(vm.ShowCommandPalette);
        await Pump(() => Fx(a) == 21);
        vm.CommandQuery = "desk";
        Assert.Contains(vm.CommandResults, c => c.Group == "Light" && c.Label == "Desk strip");

        // ---- Scenes ----
        vm.GoHomeCommand.Execute(null);
        vm.NewSceneName = "Movie night";
        vm.SaveSceneCommand.Execute(null);
        var scene = Assert.Single(vm.Scenes);
        dev.SelectedEffect = dev.AllEffects.First(e => e.Name == "Solid");
        await Pump(() => Fx(a) == 0);
        await vm.ApplySceneCommand.ExecuteAsync(scene);
        await Pump(() => Fx(a) == 21);
        Shot(window, "12-home-scene");

        // ---- Pro: straight to device, timeline, every option ----
        vm.ChooseModeCommand.Execute(UiMode.Pro);
        vm.OpenDeviceCommand.Execute(dev);
        await Pump(() => true);
        Assert.True(dev.IsPro);
        dev.SelectedEffect = dev.AllEffects.First(e => e.Name == "Fire 2012");
        Assert.True(dev.EffectOptions[0].IsVisible);
        dev.AddSegmentCommand.Execute(null);
        await Pump(() => dev.Segments.Count == 2);
        await SelectTab(window, "Effects");
        Shot(window, "13-pro-effects");
        await SelectTab(window, "Info");
        Shot(window, "14-pro-info");

        // ---- Beginner: looks only, with a way to more ----
        vm.ChooseModeCommand.Execute(UiMode.Beginner);
        vm.OpenDeviceCommand.Execute(vm.Devices[1]);
        await Pump(() => vm.Devices[1].IsBeginner);
        Shot(window, "15-beginner-device");
        vm.Devices[1].ToggleMoreControlsCommand.Execute(null);
        Assert.True(vm.Devices[1].IsAdvanced);
        Assert.Equal(UiMode.Beginner, vm.Mode);

        vm.Theme = "Default";
        vm.Shutdown();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Preview_OffStripAndRoomScenes()
    {
        await using var a = await FakeWledServer.StartAsync(name: "Under cabinets", leds: 90);
        var (vm, dir) = NewVm(UiMode.Intermediate, (a.Host, "Kitchen"));
        var window = new MainWindow { DataContext = vm, Width = 1360, Height = 880 };
        window.Show();
        vm.Start();
        vm.Theme = "Dark";
        var dev = vm.Devices[0];
        await Pump(() => dev.HasState && dev.Looks.Count > 0, 15000);
        vm.OpenDeviceCommand.Execute(dev);
        dev.ShowMoreControls = true;

        // Default is the strip, streaming live frames from the light.
        Assert.Equal(PreviewStyle.Strip, vm.Preview);
        await Pump(() => dev.LiveFrame is not null, 10000);

        // Off stops the stream and hides the preview.
        vm.SetPreviewCommand.Execute("Off");
        Assert.False(vm.LivePreview);
        Assert.Null(dev.LiveFrame);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<RoomPreview>(), r => r.IsEffectivelyVisible);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<LedPreview>(), r => r.IsEffectivelyVisible);
        Shot(window, "20-preview-off");

        // Room picks the setting from the room name, and renders every setting.
        vm.SetPreviewCommand.Execute("Room");
        Assert.True(vm.LivePreview);
        Assert.Equal("Kitchen", dev.SceneName);
        await Pump(() => dev.LiveFrame is not null, 10000);
        var look = dev.Looks.First(l => l.Look.Palette is not null && l.Look.Palette.Length > 0 && !l.Look.Palette.StartsWith('*'));
        dev.ApplyLookCommand.Execute(look);
        await Pump(() => window.GetVisualDescendants().OfType<RoomPreview>().Any(r => r.IsEffectivelyVisible));
        var i = 21;
        foreach (var scene in DeviceViewModel.SceneNames)
        {
            dev.SceneName = scene;
            await Task.Delay(150);
            Shot(window, $"{i++}-room-{scene.ToLowerInvariant().Replace(' ', '-')}");
        }

        // Without live frames it falls back to an approximation from the colours.
        vm.LivePreview = false;
        vm.LivePreview = true;
        Assert.Equal(PreviewStyle.Room, vm.Preview); // turning back on returns to the last view
        dev.SceneName = "Christmas tree";
        vm.Shutdown();
        window.Close();

        // Choices survive a restart.
        var saved = new AppSettingsStore(dir).Load();
        Assert.Equal(PreviewStyle.Room, saved.Preview);
        Assert.Equal("Christmas tree", saved.Devices[0].PreviewScene);
        Assert.Equal("Bedroom", RoomScenes.Guess("Master bedroom"));
        Assert.Equal("House", RoomScenes.Guess("Front porch"));
        Assert.Equal("Living room", RoomScenes.Guess(null));
    }

    [AvaloniaFact]
    public async Task TryInApp_HoldsChanges_ThenSendsOrDiscards()
    {
        Assert.True(DeviceViewModel.CanSimulate, "native/wledfx not built: run native/wledfx/build.sh");
        await using var a = await FakeWledServer.StartAsync(name: "Tree", leds: 120);
        var (vm, _) = NewVm(UiMode.Intermediate, (a.Host, "Christmas tree"));
        var window = new MainWindow { DataContext = vm, Width = 1360, Height = 880 };
        window.Show();
        vm.Start();
        vm.Theme = "Dark";
        var dev = vm.Devices[0];
        await Pump(() => dev.HasState && dev.Looks.Count > 0 && dev.Effects.Count > 100, 15000);
        vm.OpenDeviceCommand.Execute(dev);
        dev.ShowMoreControls = true;
        vm.Preview = PreviewStyle.Off;

        // ---- Start trying: preview comes on, nothing reaches the light ----
        var fxBefore = Fx(a);
        var briBefore = a.Snapshot()["bri"]!.GetValue<int>();
        dev.StartTryingCommand.Execute(null);
        Assert.True(dev.IsTrying);
        Assert.True(vm.LivePreview);
        var sent = a.ReceivedCommands.Count;

        dev.PickEffectCommand.Execute(dev.Effects.First(e => e.Name == "Fire 2012"));
        dev.Brightness = 200;
        await Pump(() => dev.SelectedEffect?.Name == "Fire 2012" && dev.PreviewSource == "TRYING IN THE APP", 5000,
            () => $"fx={dev.SelectedEffect?.Name} src={dev.PreviewSource}");
        await Task.Delay(300);
        Assert.Equal(sent, a.ReceivedCommands.Count);
        Assert.Equal(fxBefore, Fx(a));
        Assert.Equal(briBefore, a.Snapshot()["bri"]!.GetValue<int>());
        Assert.Equal("Trying in the app", dev.CardSubtitle);

        // The preview runs WLED's Fire 2012: lit and moving.
        var f1 = dev.LiveFrame!.Pixels.ToArray();
        await Pump(() => !dev.LiveFrame!.Pixels.SequenceEqual(f1), 3000);
        Assert.Contains(dev.LiveFrame!.Pixels, p => p.R > 100);
        Assert.True(window.GetVisualDescendants().OfType<Control>().First(c => c.Name == "TryBanner").IsEffectivelyVisible);
        Shot(window, "30-try-strip");
        vm.Preview = PreviewStyle.Room;
        await Task.Delay(200);
        Shot(window, "31-try-room-tree");

        // Looks and undo stay in the app too.
        dev.ApplyLookCommand.Execute(dev.Looks.First(l => l.Look.Effect == "Twinklefox" || l.Look.Effect == "Pacifica"));
        await Pump(() => dev.SelectedEffect?.Name is "Twinklefox" or "Pacifica");
        dev.UndoCommand.Execute(null);
        await Pump(() => dev.SelectedEffect?.Name == "Fire 2012");
        Assert.Equal(sent, a.ReceivedCommands.Count);

        // ---- Send to light applies the draft in one go ----
        await dev.SendToLightCommand.ExecuteAsync(null);
        Assert.False(dev.IsTrying);
        await Pump(() => Fx(a) == dev.Effects.First(e => e.Name == "Fire 2012").Id && a.Snapshot()["bri"]!.GetValue<int>() == 200);

        // ---- Discard goes back to the light ----
        dev.StartTryingCommand.Execute(null);
        dev.PickEffectCommand.Execute(dev.Effects.First(e => e.Name == "Rainbow"));
        await Pump(() => dev.SelectedEffect?.Name == "Rainbow");
        await dev.DiscardTryingCommand.ExecuteAsync(null);
        await Pump(() => dev.SelectedEffect?.Name == "Fire 2012");
        Assert.Equal(dev.Effects.First(e => e.Name == "Fire 2012").Id, Fx(a));
        Shot(window, "32-after-discard");

        vm.Shutdown();
        window.Close();
    }

    [AvaloniaFact]
    public async Task TryInApp_SurvivesALongRandomSession()
    {
        await using var a = await FakeWledServer.StartAsync(name: "Desk", leds: 90);
        await using var b = await FakeWledServer.StartAsync(name: "Shelf", leds: 40);
        var (vm, _) = NewVm(UiMode.Pro, (a.Host, "Office"), (b.Host, "Office"));
        var window = new MainWindow { DataContext = vm, Width = 1360, Height = 880 };
        window.Show();
        vm.Start();
        await Pump(() => vm.Devices.All(d => d.HasState && d.Looks.Count > 0 && d.Effects.Count > 100 && d.Presets.Count > 0), 15000);
        var dev = vm.Devices[0];
        vm.OpenDeviceCommand.Execute(dev);
        vm.Preview = PreviewStyle.Room;
        dev.StartTryingCommand.Execute(null);
        var sentAtStart = a.ReceivedCommands.Count;
        var rnd = new Random(7);
        var effects = dev.AllEffects.ToList();
        var palettes = dev.AllPalettes.ToList();
        var looks = dev.Looks.ToList();
        LiveFrame? lastFrame = null;
        var stalls = 0;
        for (var step = 0; step < 400; step++)
        {
            switch (rnd.Next(12))
            {
                case 0: dev.PickEffectCommand.Execute(effects[rnd.Next(effects.Count)]); break;
                case 1: dev.PickPaletteCommand.Execute(palettes[rnd.Next(palettes.Count)]); break;
                case 2: dev.ApplyLookCommand.Execute(looks[rnd.Next(looks.Count)]); break;
                case 3: { var l = looks[rnd.Next(looks.Count)]; dev.PreviewLook(l); Dispatcher.UIThread.RunJobs(); dev.EndPreview(l); break; }
                case 4: dev.Brightness = rnd.Next(1, 256); break;
                case 5: dev.EditorColor = Avalonia.Media.Color.FromRgb((byte)rnd.Next(256), (byte)rnd.Next(256), (byte)rnd.Next(256)); break;
                case 6: if (dev.EffectParams.Count > 0) dev.EffectParams[rnd.Next(dev.EffectParams.Count)].Value = rnd.Next(256); break;
                case 7: if (dev.CanUndo) dev.UndoCommand.Execute(null); break;
                case 8: if (dev.Segments.Count < 3) dev.AddSegmentCommand.Execute(null); else dev.Segments[^1].DeleteCommand.Execute(null); break;
                case 9: await dev.ApplyPresetCommand.ExecuteAsync(dev.Presets[rnd.Next(dev.Presets.Count)]); break;
                case 10: dev.On = !dev.On; break;
                case 11: vm.SelectedDevice = rnd.Next(4) == 0 ? vm.Devices[1] : dev; break;
            }
            vm.SelectedDevice = dev;
            await Task.Delay(40);
            Dispatcher.UIThread.RunJobs();
            Assert.True(dev.IsTrying);
            // The preview keeps moving (unless the light is off or the look is static, which is fine for a few steps).
            if (dev.On && ReferenceEquals(dev.LiveFrame, lastFrame)) stalls++; else stalls = 0;
            Assert.True(stalls < 25, $"preview stopped at step {step}: fx={dev.SelectedEffect?.Name} src={dev.PreviewSource}");
            lastFrame = dev.LiveFrame;
        }
        Assert.Equal(sentAtStart, a.ReceivedCommands.Count);
        dev.PickEffectCommand.Execute(effects.First(e => e.Name == "Rainbow"));
        dev.On = true;
        await dev.SendToLightCommand.ExecuteAsync(null);
        await Pump(() => Fx(a) == dev.Effects.First(e => e.Name == "Rainbow").Id && a.Snapshot()["on"]!.GetValue<bool>());
        vm.Shutdown();
        window.Close();
    }

    [AvaloniaFact]
    public async Task LightTheme_Renders()
    {
        await using var a = await FakeWledServer.StartAsync(name: "Kitchen", leds: 40);
        var (vm, _) = NewVm(UiMode.Intermediate, (a.Host, "Kitchen"));
        var window = new MainWindow { DataContext = vm, Width = 1360, Height = 880 };
        window.Show();
        vm.Start();
        vm.Theme = "Light";
        await Pump(() => vm.Devices[0].HasState && vm.Devices[0].Looks.Count > 0, 15000);
        Shot(window, "16-light-home");
        vm.OpenDeviceCommand.Execute(vm.Devices[0]);
        await Pump(() => true);
        await SelectTab(window, "Effects");
        Shot(window, "17-light-effects");
        vm.Theme = "Default";
        vm.Shutdown();
        window.Close();
    }

    [AvaloniaFact]
    public async Task EmptyState_AndOfflineDevice_Render()
    {
        var (vm, _) = NewVm(UiMode.Intermediate);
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
