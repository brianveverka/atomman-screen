using AtomManScreen.Panel;

namespace AtomManScreen.Tests.Panel;

/// <summary>
/// A clock that moves only when the link waits: a timer advances it by its due time and then
/// fires, and the fake transport advances it while "blocked" in a read. So a test runs
/// minutes of link time in milliseconds, in a fixed order.
/// </summary>
internal sealed class FakeTime : TimeProvider
{
    private readonly object _gate = new();
    private long _ticks;
    private TimeSpan _cancelAt = TimeSpan.MaxValue;
    private CancellationTokenSource? _cancel;

    public TimeSpan Now
    {
        get { lock (_gate) return TimeSpan.FromTicks(_ticks); }
    }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp()
    {
        lock (_gate) return _ticks;
    }

    public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) + Now;

    /// <summary>Cancels <paramref name="cts"/> the moment the clock reaches <paramref name="at"/>.</summary>
    public void CancelAt(TimeSpan at, CancellationTokenSource cts)
    {
        lock (_gate)
        {
            _cancelAt = at;
            _cancel = cts;
        }
    }

    public void Advance(TimeSpan by)
    {
        CancellationTokenSource? fire = null;
        lock (_gate)
        {
            _ticks += by.Ticks;
            if (_cancel is not null && TimeSpan.FromTicks(_ticks) >= _cancelAt)
            {
                fire = _cancel;
                _cancel = null;
            }
        }
        fire?.Cancel();
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new FakeTimer();
        if (dueTime == Timeout.InfiniteTimeSpan) return timer;
        Advance(dueTime);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (!timer.Disposed) callback(state);
        });
        return timer;
    }

    private sealed class FakeTimer : ITimer
    {
        public volatile bool Disposed;

        public bool Change(TimeSpan dueTime, TimeSpan period) => false;

        public void Dispose() => Disposed = true;

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A scripted serial port. Each step waits a while on the fake clock, then acts.</summary>
internal sealed class FakeTransport(FakeTime time) : ISerialTransport
{
    private readonly object _gate = new();
    private readonly Queue<(TimeSpan Wait, byte[] Data)> _script = new();
    private readonly List<byte[]> _writes = new();
    private readonly List<(TimeSpan At, bool High)> _dtr = new();
    private int _failWriteAfter = int.MaxValue;
    private volatile bool _disposed;

    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(1);

    public bool Disposed => _disposed;

    /// <summary>Cancelled when a read finds the script empty.</summary>
    public CancellationTokenSource? CancelWhenDrained { get; set; }

    public IReadOnlyList<byte[]> Writes
    {
        get { lock (_gate) return _writes.ToArray(); }
    }

    public IReadOnlyList<(TimeSpan At, bool High)> Dtr
    {
        get { lock (_gate) return _dtr.ToArray(); }
    }

    public static byte[] Enq(byte arg) => [0xAA, 0x05, arg, 0xCC, 0x33, 0xC3, 0x3C];

    public FakeTransport Then(TimeSpan wait, byte[] data)
    {
        lock (_gate) _script.Enqueue((wait, data));
        return this;
    }

    public FakeTransport Enqs(int count, TimeSpan every, byte arg)
    {
        for (var i = 0; i < count; i++) Then(every, Enq(arg));
        return this;
    }

    /// <summary>Writes after the first <paramref name="n"/> throw IOException.</summary>
    public FakeTransport FailWritesAfter(int n)
    {
        _failWriteAfter = n;
        return this;
    }

    public int Read(byte[] buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        (TimeSpan Wait, byte[] Data) step;
        lock (_gate)
        {
            if (!_script.TryDequeue(out step))
            {
                CancelWhenDrained?.Cancel();
                step = (ReadTimeout, []);
            }
        }
        time.Advance(step.Wait);
        ObjectDisposedException.ThrowIf(_disposed, this);
        step.Data.CopyTo(buffer, 0);
        return step.Data.Length;
    }

    public void Write(byte[] data)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            if (_writes.Count >= _failWriteAfter) throw new IOException("device gone");
            _writes.Add(data);
        }
    }

    public void SetDtr(bool high)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate) _dtr.Add((time.Now, high));
    }

    public void Dispose() => _disposed = true;
}

/// <summary>Collects link events in order.</summary>
internal sealed class EventLog
{
    private readonly List<(LinkEvent Event, string Detail)> _events = new();

    public void Add(LinkEvent e, string detail)
    {
        lock (_events) _events.Add((e, detail));
    }

    public IReadOnlyList<(LinkEvent Event, string Detail)> All
    {
        get { lock (_events) return _events.ToArray(); }
    }

    public IReadOnlyList<LinkEvent> Kinds => All.Select(x => x.Event).ToArray();
}
