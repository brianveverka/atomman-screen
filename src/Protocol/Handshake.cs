namespace AtomManScreen.Protocol;

/// <summary>
/// The unlock handshake and the steady-state tile rotation, with no I/O and no clock of its
/// own: the caller passes the time of each event. One instance per connection attempt.
/// </summary>
public sealed class Handshake
{
    private static readonly Tile[] BootTiles = [Tile.Cpu, Tile.Gpu, Tile.Memory];
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(2.0);
    private const int MinBootAnswers = 3;
    private const int MinEnqsInWindow = 5;

    private readonly Tile[] _steady;
    private readonly Queue<TimeSpan> _recent = new();
    private int _answers;
    private int _bootAnswers;
    private int _steadyIndex;

    /// <param name="steadyTiles">The tiles to rotate through once unlocked, in order.</param>
    public Handshake(IReadOnlyList<Tile> steadyTiles)
    {
        ArgumentNullException.ThrowIfNull(steadyTiles);
        if (steadyTiles.Count == 0)
            throw new ArgumentException("At least one steady tile is required.", nameof(steadyTiles));
        _steady = steadyTiles.ToArray();
    }

    public bool Unlocked { get; private set; }

    /// <summary>
    /// Called for each ENQ. Returns the tile to answer with and the sequence byte to send.
    /// While locked that is the next of CPU, GPU, MEM with the ENQ's own byte echoed; once
    /// unlocked it is the next steady tile with its fixed sequence byte.
    /// </summary>
    public (Tile Tile, byte Seq) OnEnq(byte arg, TimeSpan now)
    {
        if (Unlocked)
        {
            var tile = _steady[_steadyIndex];
            _steadyIndex = (_steadyIndex + 1) % _steady.Length;
            return (tile, Frames.SteadySeq(tile));
        }

        var isBoot = (arg >= 0x30 && arg <= 0x39) || arg == 0x3C;

        _recent.Enqueue(now);
        while (now - _recent.Peek() > Window) _recent.Dequeue();

        var answer = (BootTiles[_answers % BootTiles.Length], arg);
        // A panel that is already running sends a tile id here, not a boot byte; any other
        // value is noise and must not unlock.
        var alreadyRunning = !isBoot && _answers >= 1 && Enum.IsDefined((Tile)arg);
        _answers++;
        if (isBoot) _bootAnswers++;

        if (alreadyRunning || (_bootAnswers >= MinBootAnswers && _recent.Count >= MinEnqsInWindow))
            Unlocked = true;

        return answer;
    }
}
