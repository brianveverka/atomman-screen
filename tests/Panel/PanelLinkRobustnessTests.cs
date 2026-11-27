using AtomManScreen.Panel;
using AtomManScreen.Protocol;

namespace AtomManScreen.Tests.Panel;

/// <summary>What keeps the link alive and its event stream small when the device misbehaves.</summary>
public class PanelLinkRobustnessTests
{
    private const string Port = "COM9";

    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    private static string? A(Tile t) => "{A}";

    private static async Task Run(PanelLink link, CancellationTokenSource cts)
    {
        var run = link.RunAsync(cts.Token);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(20))));
        await run;
    }

    [Fact]
    public void UnknownTileIsRejectedAtConstruction() =>
        Assert.Throws<ArgumentException>(() => new PanelLink([Tile.Cpu, (Tile)0x99], A));

    [Fact]
    public async Task ALinkThatKeepsDroppingGoesQuietAfterThreeLosses()
    {
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        var log = new EventLog();
        var opens = 0;
        // Every connection answers one ENQ and then fails its next write.
        var link = new PanelLink([Tile.Cpu], A, log.Add, () => Port,
            _ =>
            {
                opens++;
                return new FakeTransport(time).Enqs(3, S(0.1), (byte)'1').FailWritesAfter(1);
            }, time);
        time.CancelAt(TimeSpan.FromHours(1), cts);

        await Run(link, cts);

        Assert.True(opens > 300, $"expected it to keep retrying, opened {opens} times");
        // Three reported connections (Opened, Lost each), then silence for the rest of the hour.
        Assert.Equal(6, log.All.Count);
        Assert.Equal(3, log.Kinds.Count(k => k == LinkEvent.Lost));
        Assert.Contains("keeps dropping", log.All[^1].Detail);
        // And the reopen pace is the maximum backoff, not once a second.
        Assert.True(opens < 3600 / PanelLink.MaxBackoff.TotalSeconds + 10, $"opened {opens} times in an hour");
    }

    [Fact]
    public async Task AQuietLinkReportsOnceWhenItHoldsAgain()
    {
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        var log = new EventLog();
        var opens = 0;
        var link = new PanelLink([Tile.Cpu], A, log.Add, () => Port,
            _ =>
            {
                if (++opens <= 3) return new FakeTransport(time).Enqs(3, S(0.1), (byte)'1').FailWritesAfter(1);
                // The fourth connection holds: an ENQ a second for two minutes.
                return new FakeTransport(time) { CancelWhenDrained = cts }.Enqs(120, S(1), (byte)'1');
            }, time);

        await Run(link, cts);

        Assert.Equal(7, log.All.Count);
        Assert.Equal(LinkEvent.Opened, log.All[^1].Event);
        Assert.Contains("holding again", log.All[^1].Detail);
    }

    [Fact]
    public async Task AnUnexpectedExceptionIsALostLinkNotTheEndOfTheRun()
    {
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        var log = new EventLog();
        var opens = 0;
        var link = new PanelLink([Tile.Cpu], A, log.Add, () => Port,
            _ => ++opens == 1
                ? new ThrowingTransport()
                : new FakeTransport(time) { CancelWhenDrained = cts }, time);

        await Run(link, cts);

        Assert.Equal([LinkEvent.Opened, LinkEvent.Lost, LinkEvent.Opened], log.Kinds);
        Assert.Contains("NullReferenceException", log.All[1].Detail);
    }

    [Fact]
    public async Task AQuietLinkStillReportsADeviceThatThenStaysAway()
    {
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        var log = new EventLog();
        var opens = 0;
        // Three short connections make the link quiet; then the device is gone for good.
        var link = new PanelLink([Tile.Cpu], A, log.Add, () => opens < 3 ? Port : null,
            _ =>
            {
                opens++;
                return new FakeTransport(time).Enqs(3, S(0.1), (byte)'1').FailWritesAfter(1);
            }, time);
        time.CancelAt(TimeSpan.FromHours(1), cts);

        await Run(link, cts);

        // Opened and Lost three times, then exactly one PortNotFound, a minute into the absence.
        Assert.Equal(7, log.All.Count);
        Assert.Equal(LinkEvent.PortNotFound, log.All[^1].Event);
    }

    [Fact]
    public async Task AQuietLinkStillReportsAPortThatThenStaysBusy()
    {
        var time = new FakeTime();
        var cts = new CancellationTokenSource();
        var log = new EventLog();
        var opens = 0;
        var link = new PanelLink([Tile.Cpu], A, log.Add, () => Port,
            _ => ++opens <= 3
                ? new FakeTransport(time).Enqs(3, S(0.1), (byte)'1').FailWritesAfter(1)
                : throw new UnauthorizedAccessException("busy"), time);
        time.CancelAt(TimeSpan.FromHours(1), cts);

        await Run(link, cts);

        Assert.Equal(7, log.All.Count);
        Assert.Equal(LinkEvent.Lost, log.All[^1].Event);
        Assert.Contains("in use", log.All[^1].Detail);
    }

    private sealed class ThrowingTransport : ISerialTransport
    {
        public int Read(byte[] buffer) => throw new NullReferenceException("boom");
        public void Write(byte[] data) { }
        public void SetDtr(bool high) { }
        public void Dispose() { }
    }
}
