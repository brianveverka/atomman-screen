using System.Runtime.InteropServices;
using AtomManScreen.Protocol;

namespace AtomManScreen.Sensors;

public sealed class MemoryReader : ITileReader
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    public Tile Tile => Tile.Memory;

    public string? Read() => ReadValues() is { } r ? Payloads.Memory(r) : null;

    public MemoryReading? ReadValues()
    {
        try
        {
            var s = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (!GlobalMemoryStatusEx(ref s)) return null;
            return Build(s.ullTotalPhys, s.ullAvailPhys, (int)s.dwMemoryLoad);
        }
        catch
        {
            return null;
        }
    }

    internal static MemoryReading Build(ulong totalBytes, ulong availableBytes, int loadPercent)
    {
        ulong used = totalBytes > availableBytes ? totalBytes - availableBytes : 0;
        return new MemoryReading("Generic Memory", Units.ToGibRounded1(used), Units.ToGibRounded1(availableBytes),
            Units.ToGibRounded1(totalBytes), Math.Clamp(loadPercent, 0, 100));
    }
}
