using AtomManScreen.Protocol;

namespace AtomManScreen.Sensors;

/// <summary>Reads one tile's values. Implementations are called from one thread.</summary>
public interface ITileReader
{
    Tile Tile { get; }

    /// <summary>The tile's payload, or null when there is nothing to send this time.</summary>
    string? Read();
}
