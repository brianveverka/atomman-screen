using System.Text;

namespace AtomManScreen.Protocol;

/// <summary>A complete frame received from the panel.</summary>
/// <param name="IsEnq">True for <c>AA 05 x CC 33 C3 3C</c>.</param>
/// <param name="Arg">The x byte of an ENQ; 0 otherwise.</param>
/// <param name="Raw">The whole frame, header to trailer.</param>
public readonly record struct PanelFrame(bool IsEnq, byte Arg, byte[] Raw);

public static class Frames
{
    public const byte Header = 0xAA;
    public const byte EnqCode = 0x05;
    public static ReadOnlySpan<byte> Trailer => [0xCC, 0x33, 0xC3, 0x3C];

    /// <summary>The fixed sequence byte a tile is sent with once the panel is unlocked.</summary>
    public static byte SteadySeq(Tile tile) => tile switch
    {
        Tile.Cpu => (byte)'2',
        Tile.Gpu => (byte)'3',
        Tile.Memory => (byte)'4',
        Tile.Disk => (byte)'5',
        Tile.Date => (byte)'6',
        Tile.Network => (byte)'7',
        Tile.Volume => (byte)'9',
        Tile.Battery => (byte)'2',
        _ => throw new ArgumentOutOfRangeException(nameof(tile)),
    };

    /// <summary><c>AA tile 00 seq payload CC 33 C3 3C</c>, payload encoded as Latin-1.</summary>
    public static byte[] EncodeReply(Tile tile, byte seq, string payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var body = Encoding.Latin1.GetBytes(payload);
        var frame = new byte[4 + body.Length + 4];
        frame[0] = Header;
        frame[1] = (byte)tile;
        frame[2] = 0x00;
        frame[3] = seq;
        body.CopyTo(frame, 4);
        Trailer.CopyTo(frame.AsSpan(4 + body.Length));
        return frame;
    }
}

/// <summary>
/// Reassembles frames from a serial byte stream. Bytes before a header are dropped; a frame
/// ends at the trailer. Not thread-safe.
/// </summary>
public sealed class FrameReader
{
    private const int MaxFrameBytes = 256;
    private const int EnqLength = 7;

    private readonly List<byte> _buf = new();

    /// <summary>Feeds received bytes; returns the frames they complete, in order.</summary>
    public IReadOnlyList<PanelFrame> Feed(ReadOnlySpan<byte> data)
    {
        var frames = new List<PanelFrame>();
        foreach (var b in data)
        {
            if (_buf.Count == 0)
            {
                if (b == Frames.Header) _buf.Add(b);
                continue;
            }

            _buf.Add(b);
            var n = _buf.Count;

            // An ENQ is exactly 7 bytes and its x byte may be anything (even AA or CC), so it
            // is recognised by length, never by scanning for the trailer.
            if (_buf[1] == Frames.EnqCode && n < EnqLength) continue;

            if (EndsWithTrailer())
            {
                // The last seven bytes decide: a stray header or a cut-off frame in front of
                // an ENQ must not swallow it, because every ENQ needs an answer.
                var isEnq = n >= EnqLength
                    && _buf[n - EnqLength] == Frames.Header && _buf[n - EnqLength + 1] == Frames.EnqCode;
                var raw = isEnq ? _buf.GetRange(n - EnqLength, EnqLength).ToArray() : _buf.ToArray();
                _buf.Clear();
                frames.Add(new PanelFrame(isEnq, isEnq ? raw[2] : (byte)0, raw));
            }
            else if (n > MaxFrameBytes)
            {
                _buf.Clear(); // resynchronise on the next header, which this byte may be
                if (b == Frames.Header) _buf.Add(b);
            }
        }
        return frames;
    }

    private bool EndsWithTrailer()
    {
        var n = _buf.Count;
        if (n < 5) return false;
        var t = Frames.Trailer;
        return _buf[n - 4] == t[0] && _buf[n - 3] == t[1] && _buf[n - 2] == t[2] && _buf[n - 1] == t[3];
    }
}
