using System.Reflection;
using System.Runtime.InteropServices;
using WledNative.Core.Models;

namespace WledNative.Core.Simulation;

/// <summary>
/// WLED's own effect engine (FX.cpp from the firmware, compiled for the desktop; see native/wledfx), so the app can show
/// exactly what a light would do without sending anything to it. The engine keeps one strip in a global, so there is
/// one shared instance; calls are serialised with a lock.
/// </summary>
public sealed class WledEngine
{
    private const string Lib = "wledfx";
    private static readonly object Gate = new();
    private static readonly Lazy<WledEngine?> Shared = new(Load);

    /// <summary>The engine, or null when the native library isn't available on this platform.</summary>
    public static WledEngine? Instance => Shared.Value;

    /// <summary>Effect names by engine id (WLED 0.15.3).</summary>
    public IReadOnlyList<string> EffectNames { get; }

    private int _width, _height = -1, _ledCount;
    private uint _lastTime;
    private uint[] _buffer = [];
    private object? _owner;

    private WledEngine(IReadOnlyList<string> names) => EffectNames = names;

    private static WledEngine? Load()
    {
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(WledEngine).Assembly, Resolve);
            lock (Gate)
            {
                Native.fx_init(1, 1, 1);
                var names = new string[Native.fx_mode_count()];
                for (var i = 0; i < names.Length; i++)
                    names[i] = (Marshal.PtrToStringAnsi(Native.fx_mode_data(i)) ?? "").Split('@')[0];
                return new WledEngine(names);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or InvalidOperationException)
        {
            return null;
        }
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Lib) return IntPtr.Zero;
        var file = OperatingSystem.IsWindows() ? "wledfx.dll" : OperatingSystem.IsMacOS() ? "libwledfx.dylib" : "libwledfx.so";
        var arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        var rid = OperatingSystem.IsWindows() ? $"win-{arch}" : OperatingSystem.IsMacOS() ? "osx" : $"linux-{arch}";
        foreach (var dir in new[] { Path.Combine(AppContext.BaseDirectory, "runtimes", rid, "native"), AppContext.BaseDirectory })
        {
            var full = Path.Combine(dir, file);
            if (File.Exists(full) && NativeLibrary.TryLoad(full, out var h)) return h;
        }
        return IntPtr.Zero; // fall back to the default search
    }

    /// <summary>Forgets the current strip so the next <see cref="Render"/> starts the engine afresh.</summary>
    public void Restart() { lock (Gate) _owner = null; }

    /// <summary>
    /// Renders one frame of <paramref name="state"/> on a strip (<paramref name="height"/> 1) or matrix at
    /// <paramref name="timeMs"/>. <paramref name="owner"/> identifies the caller: switching owner or size restarts the effects.
    /// </summary>
    public WledColor[] Render(object owner, int width, int height, WledState state, uint timeMs, Func<int, int>? mapEffect = null)
    {
        lock (Gate)
        {
            height = Math.Max(1, height);
            width = Math.Max(1, width);
            if (!ReferenceEquals(owner, _owner) || width != _width || height != _height || timeMs < _lastTime)
            {
                _ledCount = Native.fx_init(width, height, 1);
                _buffer = new uint[Math.Max(1, _ledCount)];
                (_owner, _width, _height) = (owner, width, height);
            }
            var segs = state.Segments.Where(s => s.Stop > s.Start).Select(s => ToNative(s, height > 1, mapEffect)).ToArray();
            if (segs.Length == 0) segs = [new FxSegment { stop = width, stopY = height, grouping = 1, on = 0 }];
            Native.fx_set_master(state.On ? 1 : 0, state.Brightness, Math.Max(0, state.Transition) * 100);
            Native.fx_set_segments(segs, segs.Length);
            _lastTime = timeMs;
            var n = Native.fx_render(timeMs, _buffer, _buffer.Length);
            var px = new WledColor[n];
            for (var i = 0; i < n; i++)
            {
                var c = _buffer[i];
                px[i] = new WledColor((byte)(c >> 16), (byte)(c >> 8), (byte)c);
            }
            return px;
        }
    }

    private static FxSegment ToNative(Segment s, bool matrix, Func<int, int>? mapEffect)
    {
        uint Col(int i) => i < s.Colors.Count ? (uint)(s.Colors[i].W << 24 | s.Colors[i].R << 16 | s.Colors[i].G << 8 | s.Colors[i].B) : 0;
        return new FxSegment
        {
            start = s.Start, stop = s.Stop,
            startY = matrix ? s.StartY ?? 0 : 0, stopY = matrix ? s.StopY ?? 1 : 1,
            grouping = Math.Max(1, s.Grouping), spacing = s.Spacing, offset = s.Offset,
            on = s.On ? 1 : 0, opacity = s.Brightness, mode = mapEffect?.Invoke(s.Effect) ?? s.Effect,
            speed = s.Speed, intensity = s.Intensity, palette = s.Palette,
            col0 = Col(0), col1 = Col(1), col2 = Col(2),
            custom1 = s.Custom1, custom2 = s.Custom2, custom3 = s.Custom3,
            check1 = s.Option1 ? 1 : 0, check2 = s.Option2 ? 1 : 0, check3 = s.Option3 ? 1 : 0,
            reverse = s.Reverse ? 1 : 0, mirror = s.Mirror ? 1 : 0, reverseY = s.ReverseY ? 1 : 0, mirrorY = s.MirrorY ? 1 : 0,
            transpose = s.Transpose ? 1 : 0, map1D2D = s.Map1DTo2D, soundSim = s.SoundSim, freeze = s.Freeze ? 1 : 0,
        };
    }

#pragma warning disable IDE1006, CS0649 // names mirror the C struct
    [StructLayout(LayoutKind.Sequential)]
    private struct FxSegment
    {
        public int start, stop, startY, stopY, grouping, spacing, offset;
        public int on, opacity, mode, speed, intensity, palette;
        public uint col0, col1, col2;
        public int custom1, custom2, custom3, check1, check2, check3;
        public int reverse, mirror, reverseY, mirrorY, transpose, map1D2D, soundSim, freeze;
    }

    private static class Native
    {
        [DllImport(Lib)] public static extern int fx_init(int width, int height, uint seed);
        [DllImport(Lib)] public static extern int fx_mode_count();
        [DllImport(Lib)] public static extern IntPtr fx_mode_data(int id);
        [DllImport(Lib)] public static extern void fx_set_master(int on, int brightness, int transitionMs);
        [DllImport(Lib)] public static extern void fx_set_segments([In] FxSegment[] segs, int count);
        [DllImport(Lib)] public static extern int fx_render(uint nowMs, [Out] uint[] buffer, int max);
    }
#pragma warning restore IDE1006, CS0649
}
