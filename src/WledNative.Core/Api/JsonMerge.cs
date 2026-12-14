using System.Text.Json.Nodes;

namespace WledNative.Core.Api;

public static class JsonMerge
{
    /// <summary>Deep-merges <paramref name="patch"/> into <paramref name="target"/>. Objects merge, everything else replaces.</summary>
    public static void Into(JsonObject target, JsonObject patch)
    {
        foreach (var (key, value) in patch)
        {
            if (value is JsonObject po && target[key] is JsonObject to)
                Into(to, po);
            else
                target[key] = value?.DeepClone();
        }
    }
}
