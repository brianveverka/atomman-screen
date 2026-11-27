using System.Text;
using AtomManScreen.Protocol;

namespace AtomManScreen.Tests.Protocol;

public class FrameTests
{
    private static byte[] Enq(byte x) => [0xAA, 0x05, x, 0xCC, 0x33, 0xC3, 0x3C];

    [Fact]
    public void EncodeReplyLayout()
    {
        var f = Frames.EncodeReply(Tile.Cpu, (byte)'2', "{A}");
        Assert.Equal(new byte[] { 0xAA, 0x53, 0x00, 0x32, 0x7B, 0x41, 0x7D, 0xCC, 0x33, 0xC3, 0x3C }, f);
    }

    [Fact]
    public void EncodeReplyUsesLatin1() =>
        Assert.Equal(0xE9, Frames.EncodeReply(Tile.Gpu, 0x33, "é")[4]);

    [Theory]
    [InlineData(Tile.Cpu, '2')]
    [InlineData(Tile.Gpu, '3')]
    [InlineData(Tile.Memory, '4')]
    [InlineData(Tile.Disk, '5')]
    [InlineData(Tile.Date, '6')]
    [InlineData(Tile.Network, '7')]
    [InlineData(Tile.Volume, '9')]
    [InlineData(Tile.Battery, '2')]
    public void SteadySeqTable(Tile tile, char expected) =>
        Assert.Equal((byte)expected, Frames.SteadySeq(tile));

    [Fact]
    public void DecodesWholeEnq()
    {
        var frames = new FrameReader().Feed(Enq(0x31));
        var f = Assert.Single(frames);
        Assert.True(f.IsEnq);
        Assert.Equal(0x31, f.Arg);
        Assert.Equal(Enq(0x31), f.Raw);
    }

    [Fact]
    public void DecodesEnqByteByByte()
    {
        var r = new FrameReader();
        var all = new List<PanelFrame>();
        foreach (var b in Enq(0x3C)) all.AddRange(r.Feed([b]));
        var f = Assert.Single(all);
        Assert.True(f.IsEnq);
        Assert.Equal(0x3C, f.Arg);
    }

    [Fact]
    public void DropsGarbageBeforeHeader()
    {
        byte[] data = [0x00, 0x11, 0xCC, 0x33, .. Enq(0x35)];
        var f = Assert.Single(new FrameReader().Feed(data));
        Assert.True(f.IsEnq);
        Assert.Equal(0x35, f.Arg);
    }

    [Fact]
    public void DecodesTwoBackToBack()
    {
        byte[] data = [.. Enq(0x30), .. Enq(0x31)];
        var frames = new FrameReader().Feed(data);
        Assert.Equal(2, frames.Count);
        Assert.Equal(0x30, frames[0].Arg);
        Assert.Equal(0x31, frames[1].Arg);
    }

    [Theory]
    [InlineData(0xAA)]
    [InlineData(0xCC)]
    [InlineData(0x33)]
    public void ArgMayBeAnyByte(byte x)
    {
        byte[] data = [.. Enq(x), .. Enq(0x31)];
        var frames = new FrameReader().Feed(data);
        Assert.Equal(2, frames.Count);
        Assert.True(frames[0].IsEnq);
        Assert.Equal(x, frames[0].Arg);
        Assert.Equal(0x31, frames[1].Arg);
    }

    [Fact]
    public void NonEnqFrameIsRawWithArgZero()
    {
        byte[] raw = [0xAA, 0x07, 0x01, 0x02, 0x03, 0xCC, 0x33, 0xC3, 0x3C];
        var f = Assert.Single(new FrameReader().Feed(raw));
        Assert.False(f.IsEnq);
        Assert.Equal(0, f.Arg);
        Assert.Equal(raw, f.Raw);
    }

    [Fact]
    public void OverflowGuardDiscardsAndResynchronises()
    {
        var r = new FrameReader();
        var junk = new byte[300];
        junk[0] = 0xAA; // header with no trailer ever following
        Assert.Empty(r.Feed(junk));
        var f = Assert.Single(r.Feed(Enq(0x32)));
        Assert.True(f.IsEnq);
        Assert.Equal(0x32, f.Arg);
    }

    [Fact]
    public void AnEnqAfterAnyAmountOfJunkIsStillAnEnq()
    {
        var r = new FrameReader();
        for (var i = 0; i < 100; i++)
        {
            var chunk = new byte[100];
            chunk[0] = 0xAA;
            Assert.Empty(r.Feed(chunk));
        }
        var f = Assert.Single(r.Feed(Enq(0x31)));
        Assert.True(f.IsEnq);
        Assert.Equal(0x31, f.Arg);
        Assert.Equal(Enq(0x31), f.Raw);
    }

    [Theory]
    [InlineData(new byte[] { 0xAA })]                         // a stray header
    [InlineData(new byte[] { 0xAA, 0x05 })]                   // an ENQ cut after its code
    [InlineData(new byte[] { 0xAA, 0x05, 0xCC, 0x33, 0xC3 })] // an ENQ that lost a byte
    [InlineData(new byte[] { 0xAA, 0x10, 0x01, 0x02 })]       // another frame, cut off
    public void AnEnqBehindAPartialFrameIsNotSwallowed(byte[] partial)
    {
        var r = new FrameReader();
        Assert.Empty(r.Feed(partial));
        var f = Assert.Single(r.Feed(Enq(0x32)));
        Assert.True(f.IsEnq);
        Assert.Equal(0x32, f.Arg);
        // and the reader is clean afterwards
        Assert.True(Assert.Single(r.Feed(Enq(0x33))).IsEnq);
    }

    [Fact]
    public void TheByteThatOverflowsTheBufferCanStartTheNextFrame()
    {
        var r = new FrameReader();
        var junk = new byte[257];
        junk[0] = 0xAA;
        junk[256] = 0xAA; // the header of the ENQ below lands exactly on the overflow
        Assert.Empty(r.Feed(junk));
        var f = Assert.Single(r.Feed(Enq(0x34).AsSpan(1)));
        Assert.True(f.IsEnq);
        Assert.Equal(0x34, f.Arg);
    }
}
