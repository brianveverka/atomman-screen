using System.Diagnostics;
using System.Net.NetworkInformation;
using AtomManScreen.Protocol;

namespace AtomManScreen.Sensors;

/// <summary>
/// Network tile: bytes per second from interface byte counters (no socket is opened).
/// With no adapter name given, the up, non-loopback, non-tunnel interface that has a
/// gateway and the most traffic so far is used.
/// </summary>
public sealed class NetworkReader : ITileReader
{
    internal readonly record struct AdapterInfo(string Id, string Name, bool IsUp, bool IsLoopback, bool IsTunnel,
        bool HasGateway, ulong RxBytes, ulong TxBytes);

    private readonly string? _requestedName;
    private readonly Func<IReadOnlyList<AdapterInfo>> _snapshot;
    private readonly Func<long> _ticks;

    private string? _adapterId;
    private ulong _lastRx, _lastTx;
    private long _lastTicks;

    public NetworkReader(string? adapterName = null)
        : this(adapterName, Snapshot, () => Stopwatch.GetTimestamp())
    {
    }

    internal NetworkReader(string? adapterName, Func<IReadOnlyList<AdapterInfo>> snapshot, Func<long> ticks)
    {
        _requestedName = string.IsNullOrWhiteSpace(adapterName) ? null : adapterName;
        _snapshot = snapshot;
        _ticks = ticks;
    }

    internal const double RechooseSeconds = 60;
    private long _chosenTicks;

    public Tile Tile => Tile.Network;

    public string? Read() => ReadValues() is { } r ? Payloads.Network(r) : null;

    public NetworkReading? ReadValues()
    {
        try
        {
            var all = _snapshot();
            long now = _ticks();
            // The automatic choice is looked at again every minute: at boot the first
            // adapter up is often not the one that ends up carrying the traffic.
            if (_requestedName is null && _adapterId is not null
                && (now - _chosenTicks) / (double)Stopwatch.Frequency >= RechooseSeconds)
            {
                _chosenTicks = now;
                // Only for a clear winner (twice the traffic), so two adapters with similar
                // totals do not trade places, each switch costing one zero reading.
                var current = all.Cast<AdapterInfo?>().FirstOrDefault(a => a!.Value.Id == _adapterId);
                if (Choose(all, null) is { } better && better.Id != _adapterId
                    && (current is not { } c || better.RxBytes + better.TxBytes > 2 * (c.RxBytes + c.TxBytes)))
                {
                    _adapterId = null;
                }
            }
            AdapterInfo? chosen = _adapterId is null
                ? null
                : all.Cast<AdapterInfo?>().FirstOrDefault(a => a!.Value.Id == _adapterId && a.Value.IsUp);
            if (chosen is null)
            {
                chosen = Choose(all, _requestedName);
                _adapterId = chosen?.Id;
                _chosenTicks = now;
                _lastTicks = 0;
            }
            if (chosen is not { } a) return null;

            double rx = 0, tx = 0;
            if (_lastTicks != 0)
            {
                double seconds = (now - _lastTicks) / (double)Stopwatch.Frequency;
                rx = Rate(_lastRx, a.RxBytes, seconds);
                tx = Rate(_lastTx, a.TxBytes, seconds);
            }
            _lastRx = a.RxBytes;
            _lastTx = a.TxBytes;
            _lastTicks = now;
            return new NetworkReading(null, rx, tx);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Bytes per second between two counter samples; 0 for a reset counter or no elapsed time.</summary>
    internal static double Rate(ulong previous, ulong current, double seconds)
    {
        if (seconds <= 0 || current < previous) return 0;
        return (current - previous) / seconds;
    }

    internal static AdapterInfo? Choose(IReadOnlyList<AdapterInfo> adapters, string? requestedName)
    {
        if (requestedName is not null)
        {
            foreach (var a in adapters)
                if (a.IsUp && string.Equals(a.Name, requestedName, StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }
        AdapterInfo? best = null;
        foreach (var a in adapters)
        {
            if (!a.IsUp || a.IsLoopback || a.IsTunnel || !a.HasGateway) continue;
            if (best is null || a.RxBytes + a.TxBytes > best.Value.RxBytes + best.Value.TxBytes) best = a;
        }
        return best;
    }

    private static IReadOnlyList<AdapterInfo> Snapshot()
    {
        var list = new List<AdapterInfo>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                var stats = nic.GetIPStatistics();
                bool gateway = nic.GetIPProperties().GatewayAddresses
                    .Any(g => !g.Address.Equals(System.Net.IPAddress.Any) && !g.Address.Equals(System.Net.IPAddress.IPv6Any));
                list.Add(new AdapterInfo(nic.Id, nic.Name,
                    nic.OperationalStatus == OperationalStatus.Up,
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback,
                    nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel,
                    gateway, (ulong)stats.BytesReceived, (ulong)stats.BytesSent));
            }
            catch
            {
                // An adapter that cannot be read is skipped.
            }
        }
        return list;
    }
}
