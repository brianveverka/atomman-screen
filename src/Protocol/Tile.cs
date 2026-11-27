namespace AtomManScreen.Protocol;

/// <summary>Tile ids the panel accepts, as the byte that follows the frame header.</summary>
public enum Tile : byte
{
    Cpu = 0x53,
    Gpu = 0x36,
    Memory = 0x49,
    Disk = 0x4F,
    Date = 0x6B,
    Network = 0x27,
    Volume = 0x10,
    Battery = 0x1A,
}
