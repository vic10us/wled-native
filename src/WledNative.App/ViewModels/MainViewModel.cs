using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WledNative.App.Converters;
using WledNative.App.Services;
using WledNative.Core.Api;
using WledNative.Core.Discovery;
using WledNative.Core.Storage;

namespace WledNative.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppSettingsStore _store;
    private readonly AppSettings _settings;
    private readonly CancellationTokenSource _cts = new();
    private bool _loading;

    public MainViewModel(AppSettingsStore store, UpdateService? updates = null)
    {
        _store = store;
        Updates = updates ?? new UpdateService(null);
        _settings = store.Load();
        _loading = true; // property assignments below must not trigger a save before devices are loaded
        AutoDiscover = _settings.AutoDiscover;
        Preview = _settings.Preview ?? (_settings.LivePreview ? PreviewStyle.Strip : PreviewStyle.Off);
        Theme = _settings.Theme;
        Prefs = new UserPrefs(_settings);
        Prefs.Changed += SaveSettings;
        Mode = _settings.Mode ?? UiMode.Intermediate;
        ShowModePicker = _settings.Mode is null;
        // Pro opens straight onto a device; Beginner and Intermediate start at Home.
        ShowHome = Mode != UiMode.Pro;
        _loading = false;
    }

    public UserPrefs Prefs { get; }

    public UpdateService Updates { get; }
    public ObservableCollection<DeviceViewModel> Devices { get; } = [];
    public ObservableCollection<string> GroupPresetNames { get; } = [];
    public static IReadOnlyList<string> Themes { get; } = ["Default", "Light", "Dark"];
    public static IReadOnlyList<UiMode> ModeChoices { get; } = [UiMode.Beginner, UiMode.Intermediate, UiMode.Pro];
    public const string OtherRoom = "Other lights";

    [ObservableProperty] public partial DeviceViewModel? SelectedDevice { get; set; }
    [ObservableProperty] public partial string NewDeviceHost { get; set; } = "";
    [ObservableProperty] public partial bool IsScanning { get; set; }
    [ObservableProperty] public partial string ScanStatus { get; set; } = "";
    [ObservableProperty] public partial bool AutoDiscover { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LivePreview), nameof(IsPreviewOff), nameof(IsPreviewStrip), nameof(IsPreviewRoom))]
    public partial PreviewStyle Preview { get; set; }

    private PreviewStyle _lastShownPreview = PreviewStyle.Strip;

    /// <summary>Whether the device streams its LEDs to the app (any preview but Off).</summary>
    public bool LivePreview
    {
        get => Preview != PreviewStyle.Off;
        set { if (value != LivePreview) Preview = value ? _lastShownPreview : PreviewStyle.Off; }
    }

    public bool IsPreviewOff => Preview == PreviewStyle.Off;
    public bool IsPreviewStrip => Preview == PreviewStyle.Strip;
    public bool IsPreviewRoom => Preview == PreviewStyle.Room;

    [RelayCommand] private void SetPreview(string style) => Preview = Enum.Parse<PreviewStyle>(style);
    [ObservableProperty] public partial string Theme { get; set; } = "Default";
    [ObservableProperty] public partial int GroupBrightness { get; set; } = 128;
    [ObservableProperty] public partial string? SelectedGroupPreset { get; set; }
    [ObservableProperty] public partial int CheckedCount { get; set; }
    public bool HasDevices => Devices.Count > 0;
    public bool HasChecked => CheckedCount > 0;

    public void Start()
    {
        _loading = true;
        foreach (var d in _settings.Devices.ToList()) { var dv = AddDeviceInternal(d.Host, d.Name, d.Mac); dv.Room = d.Room; dv.PreviewScene = d.PreviewScene; }
        RebuildRooms();
        RebuildScenes();
        SelectedDevice = Devices.FirstOrDefault(d => d.Host == _settings.SelectedHost) ?? Devices.FirstOrDefault();
        _loading = false;
        ApplyTheme();
        if (AutoDiscover) _ = DiscoveryLoopAsync(_cts.Token);
    }

    private async Task DiscoveryLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Scan();
            try { await Task.Delay(TimeSpan.FromMinutes(2), ct); } catch (OperationCanceledException) { return; }
            if (!AutoDiscover) return;
        }
    }

    [RelayCommand]
    private async Task Scan()
    {
        if (IsScanning) return;
        IsScanning = true;
        ScanStatus = "Scanning network…";
        var added = 0;
        try
        {
            var found = await WledDiscovery.ScanAsync(TimeSpan.FromSeconds(3), _cts.Token);
            foreach (var d in found) if (TryAdd(d.Host, d.Name, d.Mac)) added++;

            // Ask online devices for the WLED nodes they know about (UDP-sync peers).
            foreach (var dev in Devices.Where(d => d.IsOnline).ToList())
            {
                try
                {
                    var nodes = await dev.Device.Client.GetNodesAsync(_cts.Token);
                    foreach (var n in nodes) if (TryAdd(n.Ip, n.Name, null)) added++;
                }
                catch (Exception) { /* nodes endpoint is optional */ }
            }
            ScanStatus = added > 0 ? $"Found {added} new device(s)" : $"{found.Count} device(s) on network";
        }
        catch (Exception ex)
        {
            ScanStatus = $"Scan failed: {ex.Message}";
        }
        finally { IsScanning = false; }
    }

    private bool TryAdd(string host, string? name, string? mac)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var normMac = NormalizeMac(mac);
        if (Devices.Any(d => string.Equals(d.Host, host, StringComparison.OrdinalIgnoreCase)
                             || (normMac is not null && NormalizeMac(d.Mac) == normMac)))
            return false;
        AddDeviceInternal(host, name, mac);
        SaveSettings();
        return true;
    }

    private static string? NormalizeMac(string? mac) =>
        string.IsNullOrWhiteSpace(mac) ? null : new string(mac.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private DeviceViewModel AddDeviceInternal(string host, string? name, string? mac)
    {
        var vm = new DeviceViewModel(host, name, mac) { Mode = Mode };
        vm.AttachPrefs(Prefs);
        vm.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(DeviceViewModel.IsChecked): UpdateChecked(); break;
                case nameof(DeviceViewModel.Name): SaveSettings(); break;
                case nameof(DeviceViewModel.Room): RebuildRooms(); SaveSettings(); break;
                case nameof(DeviceViewModel.PreviewScene): SaveSettings(); break;
                case nameof(DeviceViewModel.IsTrying) when vm.IsTrying && !LivePreview: LivePreview = true; break; // trying needs a preview to see anything
                case nameof(DeviceViewModel.On) or nameof(DeviceViewModel.Status): UpdateRoomSummaries(); break;
            }
        };
        vm.Changed += _ => UpdateGroupPresets();
        Devices.Add(vm);
        OnPropertyChanged(nameof(HasDevices));
        if (!_loading) RebuildRooms();
        vm.Start();
        SelectedDevice ??= vm;
        return vm;
    }

    [RelayCommand]
    private void AddDevice()
    {
        var host = NewDeviceHost.Trim();
        if (host.Length == 0) return;
        if (host.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) host = host[7..];
        host = host.TrimEnd('/');
        if (TryAdd(host, null, null)) SelectedDevice = Devices[^1];
        NewDeviceHost = "";
    }

    [RelayCommand]
    private async Task RemoveDevice(DeviceViewModel? d)
    {
        d ??= SelectedDevice;
        if (d is null) return;
        Devices.Remove(d);
        if (SelectedDevice == d) SelectedDevice = Devices.FirstOrDefault();
        OnPropertyChanged(nameof(HasDevices));
        RebuildRooms();
        UpdateChecked();
        SaveSettings();
        await d.DisposeAsync();
    }

    partial void OnSelectedDeviceChanged(DeviceViewModel? oldValue, DeviceViewModel? newValue)
    {
        oldValue?.SetLiveView(false);
        newValue?.SetLiveView(LivePreview);
        OnPropertyChanged(nameof(ShowDevice));
        UpdateCurrent();
        if (!_loading) SaveSettings();
    }

    partial void OnPreviewChanged(PreviewStyle value)
    {
        if (value != PreviewStyle.Off) _lastShownPreview = value;
        SelectedDevice?.SetLiveView(value != PreviewStyle.Off);
        SaveSettings();
    }

    partial void OnAutoDiscoverChanged(bool value)
    {
        SaveSettings();
        if (value && !_loading) _ = DiscoveryLoopAsync(_cts.Token);
    }

    partial void OnThemeChanged(string value)
    {
        ApplyTheme();
        SaveSettings();
    }

    private void ApplyTheme()
    {
        if (Application.Current is null) return;
        Application.Current.RequestedThemeVariant = Theme switch
        {
            "Light" => ThemeVariant.Light,
            "Dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }

    // ---- multi-device group control ----
    private IEnumerable<DeviceViewModel> Targets => Devices.Where(d => d.IsChecked && d.IsOnline);

    private void UpdateChecked()
    {
        CheckedCount = Devices.Count(d => d.IsChecked);
        OnPropertyChanged(nameof(HasChecked));
        UpdateGroupPresets();
    }

    private void UpdateGroupPresets()
    {
        Dispatcher.UIThread.Post(() =>
        {
            var names = Devices.Where(d => d.IsChecked)
                .SelectMany(d => d.Presets.Select(p => p.Name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            if (names.SequenceEqual(GroupPresetNames)) return;
            var keep = SelectedGroupPreset;
            GroupPresetNames.Clear();
            foreach (var n in names) GroupPresetNames.Add(n);
            SelectedGroupPreset = keep is not null && names.Contains(keep) ? keep : null;
        });
    }

    [RelayCommand] private void CheckAll() { foreach (var d in Devices) d.IsChecked = true; }
    [RelayCommand] private void CheckNone() { foreach (var d in Devices) d.IsChecked = false; }

    [RelayCommand] private Task GroupOn() => ForTargets(d => d.SafeSend(new JsonObject { ["on"] = true }));
    [RelayCommand] private Task GroupOff() => ForTargets(d => d.SafeSend(new JsonObject { ["on"] = false }));

    partial void OnGroupBrightnessChanged(int value)
    {
        foreach (var d in Targets) d.PatchThrottled(new JsonObject { ["bri"] = value, ["on"] = value > 0 });
    }

    /// <summary>Applies, on every checked device, the preset whose name matches the chosen one.</summary>
    [RelayCommand]
    private Task ApplyGroupPreset() => ForTargets(d =>
    {
        var p = d.Presets.FirstOrDefault(x => string.Equals(x.Name, SelectedGroupPreset, StringComparison.OrdinalIgnoreCase));
        return p is null ? Task.CompletedTask : d.SafeSend(new JsonObject { ["ps"] = p.Id });
    });

    /// <summary>Copies the selected device's colors, effect, palette and effect parameters to every checked device.</summary>
    [RelayCommand]
    private Task CopyLookToChecked()
    {
        var src = SelectedDevice?.FocusSegment;
        if (src is null) return Task.CompletedTask;
        var srcFxName = SelectedDevice!.EffectName(src.Effect);
        var srcPalName = SelectedDevice.Device.Palettes.FirstOrDefault(p => p.Id == src.Palette)?.Name;
        return ForTargets(d =>
        {
            if (d == SelectedDevice) return Task.CompletedTask;
            // Map by name: effect/palette ids can differ between firmware builds.
            var fx = d.Device.Effects.FirstOrDefault(e => e.Name == srcFxName)?.Id ?? src.Effect;
            var pal = d.Device.Palettes.FirstOrDefault(p => p.Name == srcPalName)?.Id ?? src.Palette;
            var rgbw = d.HasWhite;
            var seg = new JsonObject
            {
                ["col"] = new JsonArray(src.Colors.Take(3).Select(c => (JsonNode)c.ToJson(rgbw)).ToArray()),
                ["fx"] = fx, ["pal"] = pal,
                ["sx"] = src.Speed, ["ix"] = src.Intensity,
                ["c1"] = src.Custom1, ["c2"] = src.Custom2, ["c3"] = src.Custom3,
                ["o1"] = src.Option1, ["o2"] = src.Option2, ["o3"] = src.Option3,
            };
            return d.SendLook(seg);
        });
    }

    private Task ForTargets(Func<DeviceViewModel, Task> action) => Task.WhenAll(Targets.ToList().Select(action));

    private void SaveSettings()
    {
        if (_loading) return;
        _settings.Devices = Devices.Select(d => new SavedDevice { Host = d.Host, Name = d.Name, Mac = d.Mac, Room = string.IsNullOrWhiteSpace(d.Room) ? null : d.Room.Trim(), PreviewScene = d.PreviewScene }).ToList();
        _settings.Mode = ShowModePicker ? _settings.Mode : Mode;
        Prefs.WriteTo(_settings);
        _settings.SelectedHost = SelectedDevice?.Host;
        _settings.AutoDiscover = AutoDiscover;
        _settings.LivePreview = LivePreview;
        _settings.Preview = Preview;
        _settings.Theme = Theme;
        try { _store.Save(_settings); } catch (Exception) { /* non-fatal */ }
    }

    public void Shutdown()
    {
        SaveSettings();
        _cts.Cancel();
        foreach (var d in Devices) _ = d.DisposeAsync();
    }
}
