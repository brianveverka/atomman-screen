using AtomManScreen.Protocol;

namespace AtomManScreen.Tests.Protocol;

public class HandshakeTests
{
    private static TimeSpan T(double s) => TimeSpan.FromSeconds(s);
    private static Handshake New() => new([Tile.Cpu, Tile.Gpu, Tile.Memory, Tile.Date]);

    [Fact]
    public void EmptySteadyTilesThrows() =>
        Assert.Throws<ArgumentException>(() => new Handshake([]));

    [Fact]
    public void StartsLockedAndCyclesBootTilesEchoingArg()
    {
        var h = New();
        Assert.False(h.Unlocked);
        Assert.Equal((Tile.Cpu, (byte)'1'), h.OnEnq((byte)'1', T(0)));
        Assert.Equal((Tile.Gpu, (byte)'2'), h.OnEnq((byte)'2', T(0.1)));
        Assert.Equal((Tile.Memory, (byte)'<'), h.OnEnq((byte)'<', T(0.2)));
        Assert.Equal((Tile.Cpu, (byte)'4'), h.OnEnq((byte)'4', T(0.3)));
        Assert.False(h.Unlocked);
    }

    [Fact]
    public void UnlocksAfterFiveEnqsWithinTwoSeconds()
    {
        var h = New();
        for (var i = 0; i < 4; i++) h.OnEnq((byte)'1', T(i * 0.4));
        Assert.False(h.Unlocked);
        var last = h.OnEnq((byte)'1', T(1.6));
        Assert.True(h.Unlocked);
        Assert.Equal((Tile.Gpu, (byte)'1'), last); // 5th answer is still boot style (index 4 -> GPU)
        Assert.Equal((Tile.Cpu, Frames.SteadySeq(Tile.Cpu)), h.OnEnq((byte)'1', T(2.0)));
    }

    [Fact]
    public void DoesNotUnlockWhenSpreadOverMoreThanTwoSeconds()
    {
        var h = New();
        for (var i = 0; i < 6; i++) h.OnEnq((byte)'1', T(i * 2.5));
        Assert.False(h.Unlocked);
    }

    [Fact]
    public void FirstNonBootEnqIsAnsweredButNotBoot()
    {
        var h = New();
        Assert.Equal((Tile.Cpu, (byte)0x53), h.OnEnq(0x53, T(0)));
        Assert.False(h.Unlocked);
        h.OnEnq((byte)'1', T(0.1));
        h.OnEnq((byte)'1', T(0.2));
        h.OnEnq((byte)'1', T(0.3));
        Assert.False(h.Unlocked); // 4 ENQs only
        h.OnEnq((byte)'1', T(0.4));
        Assert.True(h.Unlocked); // 5 ENQs, 4 boot answers
    }

    [Fact]
    public void AlreadyRunningShortcutNeedsAPriorAnswer()
    {
        var first = New();
        first.OnEnq(0x53, T(0));
        Assert.False(first.Unlocked);

        var h = New();
        h.OnEnq((byte)'1', T(0));
        var (tile, seq) = h.OnEnq(0x53, T(0.1));
        Assert.True(h.Unlocked);
        Assert.Equal((Tile.Gpu, (byte)0x53), (tile, seq)); // still boot style
        Assert.Equal((Tile.Cpu, (byte)'2'), h.OnEnq(0x00, T(0.2)));
    }

    [Fact]
    public void SteadyRotationWrapsAndIgnoresArg()
    {
        var h = New();
        h.OnEnq((byte)'1', T(0));
        h.OnEnq(0x53, T(0.1)); // unlock via shortcut
        Tile[] expected = [Tile.Cpu, Tile.Gpu, Tile.Memory, Tile.Date, Tile.Cpu, Tile.Gpu];
        foreach (var t in expected)
            Assert.Equal((t, Frames.SteadySeq(t)), h.OnEnq(0x99, T(1)));
    }

    [Fact]
    public void ANoiseByteDoesNotUnlock()
    {
        var h = New();
        h.OnEnq((byte)'1', T(0));
        h.OnEnq(0xFF, T(0.1)); // not a boot byte and not a tile id
        Assert.False(h.Unlocked);
    }

    [Fact]
    public void ATileIdFromARunningPanelUnlocks()
    {
        var h = New();
        h.OnEnq((byte)'1', T(0));
        h.OnEnq((byte)Tile.Cpu, T(0.1));
        Assert.True(h.Unlocked);
    }
}
