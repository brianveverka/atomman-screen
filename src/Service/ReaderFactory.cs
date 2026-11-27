using AtomManScreen.Protocol;
using AtomManScreen.Sensors;

namespace AtomManScreen.Service;

/// <summary>Maps a configured tile to its reader.</summary>
public static class ReaderFactory
{
    public static ITileReader Create(Tile tile, ServiceConfig config) => tile switch
    {
        Tile.Cpu => new CpuReader(),
        Tile.Gpu => new GpuReader(),
        Tile.Memory => new MemoryReader(),
        Tile.Disk => new DiskReader(config.DiskLetter),
        Tile.Date => new DateReader(),
        Tile.Network => new NetworkReader(config.NetworkAdapter),
        Tile.Volume => new VolumeReader(),
        _ => throw new ArgumentOutOfRangeException(nameof(tile), tile, "no reader for this tile"),
    };

    /// <summary>One reader per configured tile; disposes those already built if one throws.</summary>
    public static Dictionary<Tile, ITileReader> CreateAll(ServiceConfig config)
    {
        var readers = new Dictionary<Tile, ITileReader>();
        try
        {
            foreach (var tile in config.Tiles) readers[tile] = Create(tile, config);
            return readers;
        }
        catch
        {
            DisposeAll(readers.Values);
            throw;
        }
    }

    public static void DisposeAll(IEnumerable<ITileReader> readers)
    {
        foreach (var r in readers)
        {
            try { (r as IDisposable)?.Dispose(); } catch { /* shutting down */ }
        }
    }
}
