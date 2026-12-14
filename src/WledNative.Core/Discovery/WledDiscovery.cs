using Zeroconf;

namespace WledNative.Core.Discovery;

public sealed record DiscoveredDevice(string Name, string Host, string? Mac);

/// <summary>Finds WLED devices on the local network via mDNS (<c>_wled._tcp</c>).</summary>
public static class WledDiscovery
{
    public const string ServiceType = "_wled._tcp.local.";

    public static async Task<IReadOnlyList<DiscoveredDevice>> ScanAsync(TimeSpan duration, CancellationToken ct = default)
    {
        var hosts = await ZeroconfResolver.ResolveAsync(ServiceType, duration, cancellationToken: ct);
        var list = new List<DiscoveredDevice>();
        foreach (var h in hosts)
        {
            var ip = h.IPAddresses.FirstOrDefault(a => !a.Contains(':')) ?? h.IPAddress;
            if (string.IsNullOrEmpty(ip)) continue;
            string? mac = null;
            var port = 80;
            foreach (var svc in h.Services.Values)
            {
                if (svc.Port > 0) port = svc.Port;
                foreach (var props in svc.Properties)
                    if (props.TryGetValue("mac", out var m)) mac = m;
            }
            var host = port == 80 ? ip : $"{ip}:{port}";
            list.Add(new DiscoveredDevice(h.DisplayName ?? ip, host, mac));
        }
        return list;
    }
}
