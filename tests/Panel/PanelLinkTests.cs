using AtomManScreen.Panel;
using AtomManScreen.Protocol;

namespace AtomManScreen.Tests.Panel;

public class PanelLinkTests
{
    private const string Port = "COM9";
    private static readonly string MemPlaceholder = Payloads.Memory(new MemoryReading("", 0, 0, 0, 0));
    private static readonly string CpuPlaceholder = Payloads.Cpu(new CpuReading("", null, 0, 0, null));
    private static readonly string GpuPlaceholder = Payloads.Gpu(new GpuReading("", null, 0));

    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    private static string? AB(Tile t) => t switch { Tile.Cpu => "{A}", Tile.Gpu => "{B}", _ => null };

    private static byte[] Reply(Tile tile, char seq, string payload) => Frames.EncodeReply(tile, (byte)seq, payload);

    private static async Task RunToEnd(PanelLink link, CancellationTokenSource cts)
    {
        var run = link.RunAsync(cts.Token);
        var first = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(20)));
        Assert.Same(run, first); // finished, not hung
        await run; // and threw nothing
    }

    /// <summary>A link on one fake transport that cancels when its script runs out.</summary>
    private static (PanelLink Link, FakeTransport Port, EventLog Log, CancellationTokenSource Cts) OneConnection(
        Tile[] tiles, Func<Tile, string?> payloadFor, Action<FakeTransport> script)
    {
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        var transport = new FakeTransport(time) { CancelWhenDrained = cts };
        script(transport);
        var log = new EventLog();
        var opens = 0;
        var link = new PanelLink(tiles, payloadFor, log.Add, () => Port,
            _ => ++opens == 1 ? transport : throw new InvalidOperationException("opened twice"), time);
        return (link, transport, log, cts);
    }

    [Fact]
    public async Task UnlockEchoesSeqThenRotatesWithFixedSeqs()
    {
        var (link, port, log, cts) = OneConnection([Tile.Cpu, Tile.Gpu], AB,
            t => t.Enqs(5, S(0.1), (byte)'1').Enqs(3, S(0.5), (byte)'1'));

        await RunToEnd(link, cts);

        Assert.Equal(new[]
        {
            Reply(Tile.Cpu, '1', "{A}"),
            Reply(Tile.Gpu, '1', "{B}"),
            Reply(Tile.Memory, '1', MemPlaceholder),
            Reply(Tile.Cpu, '1', "{A}"),
            Reply(Tile.Gpu, '1', "{B}"), // this answer unlocks it
            Reply(Tile.Cpu, '2', "{A}"),
            Reply(Tile.Gpu, '3', "{B}"),
            Reply(Tile.Cpu, '2', "{A}"),
        }, port.Writes);
        Assert.Equal(new byte[] { 0xAA, 0x53, 0x00, 0x32, 0x7B, 0x41, 0x7D, 0xCC, 0x33, 0xC3, 0x3C }, port.Writes[5]);
        Assert.Equal([LinkEvent.Opened, LinkEvent.Unlocked], log.Kinds);
        Assert.Equal(Port, log.All[0].Detail);
        Assert.Equal([false, true], port.Dtr.Select(d => d.High));
        Assert.True(port.Disposed);
    }

    [Fact]
    public async Task NullPayloadSkipsToNextTileOnceUnlocked()
    {
        var (link, port, _, cts) = OneConnection([Tile.Cpu, Tile.Gpu, Tile.Memory],
            t => t == Tile.Gpu ? null : $"{{{t}}}",
            t => t.Enqs(5, S(0.1), (byte)'1').Enqs(3, S(0.5), (byte)'1'));

        await RunToEnd(link, cts);

        Assert.Equal(new[]
        {
            Reply(Tile.Cpu, '1', "{Cpu}"),
            Reply(Tile.Gpu, '1', GpuPlaceholder), // locked: placeholder instead of a skip
            Reply(Tile.Memory, '1', "{Memory}"),
            Reply(Tile.Cpu, '1', "{Cpu}"),
            Reply(Tile.Gpu, '1', GpuPlaceholder),
            Reply(Tile.Cpu, '2', "{Cpu}"),
            Reply(Tile.Memory, '4', "{Memory}"),
            Reply(Tile.Cpu, '2', "{Cpu}"),
        }, port.Writes);
    }

    [Fact]
    public async Task PlaceholdersWhileLockedAndNothingSentWhenAllNull()
    {
        var calls = new Dictionary<Tile, int>();
        string? Count(Tile t)
        {
            lock (calls) calls[t] = calls.GetValueOrDefault(t) + 1;
            return null;
        }
        var (link, port, log, cts) = OneConnection([Tile.Disk, Tile.Date], Count,
            t => t.Enqs(5, S(0.1), (byte)'<').Enqs(3, S(0.5), (byte)'1'));

        await RunToEnd(link, cts);

        Assert.Equal(new[]
        {
            Reply(Tile.Cpu, '<', CpuPlaceholder),
            Reply(Tile.Gpu, '<', GpuPlaceholder),
            Reply(Tile.Memory, '<', MemPlaceholder),
            Reply(Tile.Cpu, '<', CpuPlaceholder),
            Reply(Tile.Gpu, '<', GpuPlaceholder),
        }, port.Writes);
        // Each steady ENQ tried each tile once, no more.
        Assert.Equal(3, calls[Tile.Disk]);
        Assert.Equal(3, calls[Tile.Date]);
        Assert.Equal([LinkEvent.Opened, LinkEvent.Unlocked], log.Kinds);
    }

    [Fact]
    public async Task ThrowingPayloadIsTreatedAsNull()
    {
        var (link, port, log, cts) = OneConnection([Tile.Cpu, Tile.Gpu],
            t => t == Tile.Cpu ? throw new InvalidOperationException("reader broke") : AB(t),
            t => t.Enqs(5, S(0.1), (byte)'1').Enqs(3, S(0.5), (byte)'1'));

        await RunToEnd(link, cts);

        var w = port.Writes;
        Assert.Equal(8, w.Count);
        Assert.Equal(Reply(Tile.Cpu, '1', CpuPlaceholder), w[0]);
        Assert.Equal(Reply(Tile.Gpu, '3', "{B}"), w[5]);
        Assert.Equal(Reply(Tile.Gpu, '3', "{B}"), w[6]);
        Assert.Equal(Reply(Tile.Gpu, '3', "{B}"), w[7]);
        Assert.Equal([LinkEvent.Opened, LinkEvent.Unlocked], log.Kinds);
    }

    [Fact]
    public async Task FifteenSecondsWithoutEnqLosesAndReopens()
    {
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        var log = new EventLog();
        var first = new FakeTransport(time).Enqs(5, S(0.1), (byte)'1');
        var opens = new List<TimeSpan>();
        var link = new PanelLink([Tile.Cpu], AB, log.Add, () => Port, _ =>
        {
            opens.Add(time.Now);
            if (opens.Count == 1) return first;
            cts.Cancel();
            return new FakeTransport(time);
        }, time);

        await RunToEnd(link, cts);

        Assert.Equal([LinkEvent.Opened, LinkEvent.Unlocked, LinkEvent.Lost], log.Kinds);
        Assert.Contains("no ENQ for 15 s", log.All[2].Detail);
        Assert.True(first.Disposed);
        Assert.Equal(2, opens.Count);
        // Last ENQ at 0.55 s, lost at 15.55 s, reopened after the 1 s backoff.
        Assert.Equal(S(16.55), opens[1]);
    }

    [Fact]
    public async Task WriteFailureLosesAndReopens()
    {
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        var log = new EventLog();
        var first = new FakeTransport(time).Enqs(5, S(0.1), (byte)'1').FailWritesAfter(2);
        var second = new FakeTransport(time) { CancelWhenDrained = cts };
        var opens = 0;
        var link = new PanelLink([Tile.Cpu], AB, log.Add, () => Port,
            _ => ++opens == 1 ? first : second, time);

        await RunToEnd(link, cts);

        Assert.Equal([LinkEvent.Opened, LinkEvent.Lost, LinkEvent.Opened], log.Kinds);
        Assert.Equal("COM9: I/O error: device gone", log.All[1].Detail);
        Assert.Equal(2, first.Writes.Count);
        Assert.True(first.Disposed);
        Assert.True(second.Disposed);
    }

    [Fact]
    public async Task PortNotFoundIsReportedOnceThenOpensWhenItAppears()
    {
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        var log = new EventLog();
        var finds = 0;
        var transport = new FakeTransport(time) { CancelWhenDrained = cts };
        TimeSpan? openedAt = null;
        var link = new PanelLink([Tile.Cpu], AB, log.Add, () => ++finds <= 3 ? null : Port, _ =>
        {
            openedAt = time.Now;
            return transport;
        }, time);

        await RunToEnd(link, cts);

        Assert.Equal([LinkEvent.PortNotFound, LinkEvent.Opened], log.Kinds);
        Assert.Equal(4, finds);
        Assert.Equal(S(1 + 2 + 4), openedAt); // backoff 1, 2, 4 s
    }

    [Fact]
    public async Task BusyPortIsReportedOnceAndBacksOff()
    {
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        time.CancelAt(S(60), cts);
        var log = new EventLog();
        var attempts = new List<TimeSpan>();
        var link = new PanelLink([Tile.Cpu], AB, log.Add, () => Port, _ =>
        {
            attempts.Add(time.Now);
            throw new UnauthorizedAccessException("Access to the path 'COM9' is denied.");
        }, time);

        await RunToEnd(link, cts);

        // 1, 2, 4, 8, then every 10 s: nine attempts in a minute, not a tight loop.
        Assert.Equal(new[] { 0, 1, 3, 7, 15, 25, 35, 45, 55 }.Select(s => S(s)), attempts);
        Assert.Equal([LinkEvent.Lost], log.Kinds);
        Assert.Equal("COM9 in use by another program", log.All[0].Detail);
    }

    [Fact]
    public async Task UnlockIsRetriedWithDtrPulseThenGivenUpAfterThreeAttempts()
    {
        // One ENQ a second never meets "5 within 2 s", so no attempt unlocks.
        var (link, port, log, cts) = OneConnection([Tile.Cpu, Tile.Gpu], AB,
            t => t.Enqs(20, S(1), (byte)'1'));

        await RunToEnd(link, cts);

        Assert.Equal([false, true, false, true, false, true], port.Dtr.Select(d => d.High));
        Assert.Equal(new[] { 0, 0.05, 5.05, 5.1, 10.1, 10.15 }.Select(s => S(s)), port.Dtr.Select(d => d.At));
        Assert.Equal([LinkEvent.Opened, LinkEvent.Unlocked], log.Kinds);
        Assert.Contains("not confirmed after 3 attempts", log.All[1].Detail);

        var w = port.Writes;
        Assert.Equal(20, w.Count);
        // Each attempt is a fresh handshake, starting again from CPU.
        foreach (var start in new[] { 0, 5, 10 })
        {
            Assert.Equal(Reply(Tile.Cpu, '1', "{A}"), w[start]);
            Assert.Equal(Reply(Tile.Gpu, '1', "{B}"), w[start + 1]);
            Assert.Equal(Reply(Tile.Memory, '1', MemPlaceholder), w[start + 2]);
        }
        Assert.Equal(Reply(Tile.Cpu, '2', "{A}"), w[15]);
        Assert.Equal(Reply(Tile.Gpu, '3', "{B}"), w[16]);
        Assert.Equal(Reply(Tile.Cpu, '2', "{A}"), w[17]);
    }

    [Fact]
    public async Task CancellationEndsRunAndClosesThePort()
    {
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        time.CancelAt(S(3), cts);
        var log = new EventLog();
        var transport = new FakeTransport(time).Enqs(20, S(0.2), (byte)'1');
        var link = new PanelLink([Tile.Cpu], AB, log.Add, () => Port, _ => transport, time);

        await RunToEnd(link, cts);

        Assert.True(transport.Disposed);
        Assert.Equal([LinkEvent.Opened, LinkEvent.Unlocked], log.Kinds); // no Lost on a stop
    }

    [Fact]
    public async Task CancellationFromAnotherThreadIsPrompt()
    {
        // The link spins through fake minutes of reconnects; a real-time cancel still stops it.
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        var transports = new List<FakeTransport>();
        var link = new PanelLink([Tile.Cpu], AB, null, () => Port, _ =>
        {
            var t = new FakeTransport(time);
            lock (transports) transports.Add(t);
            return t;
        }, time);

        var run = link.RunAsync(cts.Token);
        await Task.Delay(50);
        cts.Cancel();
        var first = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(run, first);
        await run;
        lock (transports) Assert.All(transports, t => Assert.True(t.Disposed));
    }

    [Fact]
    public async Task EventsAreRaisedOncePerChange()
    {
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        var log = new EventLog();
        var finds = 0;
        string? Find()
        {
            finds++;
            if (finds <= 3 || finds >= 8) // absent, then present for four rounds, then absent
            {
                if (finds == 10) cts.Cancel();
                return null;
            }
            return Port;
        }
        var opens = 0;
        var good = new FakeTransport(time).Enqs(6, S(0.1), (byte)'1').FailWritesAfter(5);
        var link = new PanelLink([Tile.Cpu], AB, log.Add, Find,
            _ => ++opens <= 3 ? throw new UnauthorizedAccessException() : good, time);

        await RunToEnd(link, cts);

        Assert.Equal(
            [LinkEvent.PortNotFound, LinkEvent.Lost, LinkEvent.Opened, LinkEvent.Unlocked, LinkEvent.Lost, LinkEvent.PortNotFound],
            log.Kinds);
        Assert.Equal("COM9 in use by another program", log.All[1].Detail);
        Assert.StartsWith("COM9: I/O error", log.All[4].Detail);
    }

    [Fact]
    public async Task NonEnqFramesGoToFrameReceived()
    {
        byte[] other = [0xAA, 0x77, 0x01, 0xCC, 0x33, 0xC3, 0x3C];
        var (link, port, _, cts) = OneConnection([Tile.Cpu], AB,
            t => t.Then(S(0.1), other).Then(S(0.1), FakeTransport.Enq((byte)'1')));
        var received = new List<byte[]>();
        link.FrameReceived += f => received.Add(f);
        link.FrameReceived += _ => throw new InvalidOperationException("handler broke");

        await RunToEnd(link, cts);

        Assert.Equal([other], received);
        Assert.Single(port.Writes); // the ENQ after it was still answered
    }

    [Fact]
    public async Task ThrowingEventHandlerDoesNotStopTheLink()
    {
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        var transport = new FakeTransport(time) { CancelWhenDrained = cts }.Enqs(2, S(0.1), (byte)'1');
        var link = new PanelLink([Tile.Cpu], AB, (_, _) => throw new InvalidOperationException("log full"),
            () => Port, _ => transport, time);

        await RunToEnd(link, cts);

        Assert.Equal(2, transport.Writes.Count);
    }

    [Fact]
    public void EmptyTilesThrows() =>
        Assert.Throws<ArgumentException>(() => new PanelLink([], AB));
}
