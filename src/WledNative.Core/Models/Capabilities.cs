using WledNative.Core.Models;

namespace WledNative.Core.Models;

public static class Capabilities
{
    /// <summary>Whether an effect can show anything meaningful on this device (2D-only needs a matrix, audio needs a mic).</summary>
    public static bool Supports(this WledInfo? info, EffectInfo fx)
    {
        var m = fx.Metadata;
        if (m.Is2D && !m.Is1D && info is { Is2D: false }) return false;
        if ((m.VolumeReactive || m.FrequencyReactive) && info is { HasAudio: false }) return false;
        return true;
    }
}
