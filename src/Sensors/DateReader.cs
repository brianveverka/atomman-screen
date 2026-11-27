using AtomManScreen.Protocol;

namespace AtomManScreen.Sensors;

public sealed class DateReader : ITileReader
{
    private readonly Func<DateTime> _clock;

    public DateReader(Func<DateTime>? clock = null) => _clock = clock ?? (() => DateTime.Now);

    public Tile Tile => Tile.Date;

    public string? Read() => ReadValues() is { } r ? Payloads.Date(r) : null;

    public DateReading? ReadValues()
    {
        try { return new DateReading(_clock()); }
        catch { return null; }
    }
}
