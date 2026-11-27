using AtomManScreen.Protocol;

namespace AtomManScreen.Panel;

/// <summary>What the link reports; the host decides what to log.</summary>
public enum LinkEvent { PortNotFound, Opened, Unlocked, Lost }

/// <summary>
/// Owns the serial connection to the panel: finds the port, unlocks the panel, answers each
/// ENQ with the next tile, and reconnects when the device goes away.
/// </summary>
/// <remarks>
/// Events are raised on changes only: a port that stays missing or busy is reported once,
/// and a link that keeps dropping is reported three times and then nothing more is
/// reported, a missing or busy port included, until it has held for a minute or has been
/// missing or busy for a minute. A host can log every event without the log growing per
/// second.
/// </remarks>
public sealed class PanelLink
{
    internal static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan UnlockWindow = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan DtrLow = TimeSpan.FromMilliseconds(50);
    internal static readonly TimeSpan FirstBackoff = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(10);
    internal const int UnlockAttempts = 3;
    // A connection that holds this long is a working one: it resets the backoff and ends
    // the quiet period below.
    internal static readonly TimeSpan StableAfter = TimeSpan.FromSeconds(60);
    // After this many short-lived connections in a row the link stops reporting them, so a
    // device that drops every few seconds cannot fill the host's log.
    internal const int QuietAfterFlaps = 3;

    // Sent while locked when the reader for a boot tile has nothing yet: the unlock needs an
    // answer to every ENQ, and the panel only has to see a well-formed payload.
    private static readonly string CpuPlaceholder = Payloads.Cpu(new CpuReading("", null, 0, 0, null));
    private static readonly string GpuPlaceholder = Payloads.Gpu(new GpuReading("", null, 0));
    private static readonly string MemoryPlaceholder = Payloads.Memory(new MemoryReading("", 0, 0, 0, 0));

    private readonly Tile[] _tiles;
    private readonly Func<Tile, string?> _payloadFor;
    private readonly Action<LinkEvent, string>? _onEvent;
    private readonly Func<string?> _findPort;
    private readonly Func<string, ISerialTransport> _openPort;
    private readonly TimeProvider _time;
    private int _flaps;

    private bool Quiet => _flaps >= QuietAfterFlaps;

    /// <param name="tiles">The tiles to send once unlocked, in order.</param>
    /// <param name="payloadFor">Returns a tile's payload, or null to skip it this round.</param>
    /// <param name="onEvent">Called on link changes, with a short detail string.</param>
    public PanelLink(IReadOnlyList<Tile> tiles, Func<Tile, string?> payloadFor, Action<LinkEvent, string>? onEvent = null)
        : this(tiles, payloadFor, onEvent, PortFinder.Find, SerialPortTransport.Open, TimeProvider.System)
    {
    }

    internal PanelLink(
        IReadOnlyList<Tile> tiles,
        Func<Tile, string?> payloadFor,
        Action<LinkEvent, string>? onEvent,
        Func<string?> findPort,
        Func<string, ISerialTransport> openPort,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(payloadFor);
        ArgumentNullException.ThrowIfNull(findPort);
        ArgumentNullException.ThrowIfNull(openPort);
        ArgumentNullException.ThrowIfNull(time);
        if (tiles.Count == 0) throw new ArgumentException("At least one tile is required.", nameof(tiles));
        foreach (var t in tiles)
            if (!Enum.IsDefined(t)) throw new ArgumentException($"Unknown tile 0x{(byte)t:X2}.", nameof(tiles));
        _tiles = tiles.ToArray();
        _payloadFor = payloadFor;
        _onEvent = onEvent;
        _findPort = findPort;
        _openPort = openPort;
        _time = time;
    }

    /// <summary>
    /// Raised with the whole frame for every frame from the panel that is not an ENQ, on the
    /// link's own thread. An exception thrown by a handler is ignored.
    /// </summary>
    public event Action<byte[]>? FrameReceived;

    /// <summary>Runs until cancelled. Never throws for a missing or unplugged device.</summary>
    public Task RunAsync(CancellationToken stop) => Task.Run(() => RunLoopAsync(stop), CancellationToken.None);

    private async Task RunLoopAsync(CancellationToken stop)
    {
        var backoff = FirstBackoff;
        var notFoundReported = false;
        string? openFailureReported = null;
        long? troubleSince = null; // when the port was first missing or refused, this time

        while (!stop.IsCancellationRequested)
        {
            var port = FindPort();
            if (port is null)
            {
                EndQuietIfTroubleHasLasted(ref troubleSince);
                if (!notFoundReported && !Quiet)
                {
                    Raise(LinkEvent.PortNotFound, $"no device {PortFinder.HardwareId}");
                    notFoundReported = true;
                }
                openFailureReported = null;
                if (!await DelayAsync(backoff, stop).ConfigureAwait(false)) break;
                backoff = Next(backoff);
                continue;
            }
            notFoundReported = false;

            ISerialTransport transport;
            try
            {
                transport = _openPort(port);
            }
            catch (Exception e) when (IsPortFault(e) || e is ArgumentException)
            {
                var detail = e is UnauthorizedAccessException
                    ? $"{port} in use by another program"
                    : $"{port} could not be opened: {e.Message}";
                EndQuietIfTroubleHasLasted(ref troubleSince);
                if (detail != openFailureReported && !Quiet)
                {
                    Raise(LinkEvent.Lost, detail);
                    openFailureReported = detail;
                }
                if (!await DelayAsync(backoff, stop).ConfigureAwait(false)) break;
                backoff = Next(backoff);
                continue;
            }
            openFailureReported = null;
            troubleSince = null;

            (string Reason, bool SawEnq) result;
            var started = _time.GetTimestamp();
            using (transport)
            using (stop.Register(static t => ((ISerialTransport)t!).Dispose(), transport))
            {
                result = await ServeAsync(port, transport, stop).ConfigureAwait(false);
            }
            if (stop.IsCancellationRequested) break;

            // Only a connection that held resets the backoff, so a port that opens and fails,
            // even after answering a few ENQs, is not reopened every second.
            if (_time.GetElapsedTime(started) >= StableAfter)
            {
                _flaps = 0;
                backoff = FirstBackoff;
            }
            else
            {
                _flaps++;
            }
            if (_flaps < QuietAfterFlaps)
                Raise(LinkEvent.Lost, $"{port}: {result.Reason}");
            else if (_flaps == QuietAfterFlaps)
                Raise(LinkEvent.Lost, $"{port}: {result.Reason}; the link keeps dropping, further changes are not reported until it holds for {StableAfter.TotalSeconds:0} s");
            if (!await DelayAsync(backoff, stop).ConfigureAwait(false)) break;
            backoff = Next(backoff);
        }
    }

    // A quiet link whose port then stays missing or busy is no longer dropping, it is gone:
    // after a minute of that the quiet period ends, so the state is reported once.
    private void EndQuietIfTroubleHasLasted(ref long? troubleSince)
    {
        troubleSince ??= _time.GetTimestamp();
        if (Quiet && _time.GetElapsedTime(troubleSince.Value) >= StableAfter) _flaps = 0;
    }

    private async Task<(string Reason, bool SawEnq)> ServeAsync(string port, ISerialTransport transport, CancellationToken stop)
    {
        var connection = new Connection(this, transport);
        try
        {
            if (!await PulseDtrAsync(transport, stop).ConfigureAwait(false)) return ("stopped", false);
            if (!Quiet) Raise(LinkEvent.Opened, port);

            var reader = new FrameReader();
            var buffer = new byte[256];
            var opened = _time.GetTimestamp();
            var lastEnq = TimeSpan.Zero;
            var attemptStart = TimeSpan.Zero;
            var attempt = 1;
            var unlockReported = false;

            while (!stop.IsCancellationRequested)
            {
                var n = transport.Read(buffer);
                var now = _time.GetElapsedTime(opened);

                if (n > 0)
                {
                    foreach (var frame in reader.Feed(buffer.AsSpan(0, n)))
                    {
                        if (!frame.IsEnq)
                        {
                            RaiseFrame(frame.Raw);
                            continue;
                        }
                        lastEnq = now;
                        connection.Answer(frame.Arg, now);
                        if (!unlockReported && connection.Unlocked)
                        {
                            if (!Quiet) Raise(LinkEvent.Unlocked, $"{port} unlocked on attempt {attempt}");
                            unlockReported = true;
                        }
                    }
                }

                if (Quiet && now >= StableAfter)
                {
                    _flaps = 0;
                    Raise(LinkEvent.Opened, $"{port} holding again");
                }

                if (now - lastEnq >= SilenceLimit)
                    return ($"no ENQ for {SilenceLimit.TotalSeconds:0} s", connection.SawEnq);

                if (!connection.Unlocked && now - attemptStart >= UnlockWindow)
                {
                    if (attempt < UnlockAttempts)
                    {
                        attempt++;
                        if (!await PulseDtrAsync(transport, stop).ConfigureAwait(false)) break;
                        connection.Restart();
                        attemptStart = _time.GetElapsedTime(opened);
                    }
                    else
                    {
                        // The reference project also carries on here: the panel may be running
                        // with ENQs too slow for the unlock rule.
                        connection.ForceSteady();
                        if (!Quiet)
                            Raise(LinkEvent.Unlocked,
                                $"{port} unlock not confirmed after {UnlockAttempts} attempts; sending tiles anyway");
                        unlockReported = true;
                    }
                }
            }
            return ("stopped", connection.SawEnq);
        }
        catch (Exception e) when (IsPortFault(e))
        {
            return (Describe(e), connection.SawEnq);
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            // Stopping disposes the port under a blocked read; whatever that throws is the stop.
            return ("stopped", connection.SawEnq);
        }
        catch (Exception e)
        {
            // Anything else is treated as a lost link and retried: the service must not end
            // because of one unexpected failure.
            // The whole exception goes into the detail: it is a bug, and the stack is the only
            // way to find it. The quiet rule keeps it to three reports.
            return ($"unexpected error: {e}", connection.SawEnq);
        }
    }

    private async Task<bool> PulseDtrAsync(ISerialTransport transport, CancellationToken stop)
    {
        transport.SetDtr(false);
        var completed = await DelayAsync(DtrLow, stop).ConfigureAwait(false);
        if (completed) transport.SetDtr(true);
        return completed;
    }

    private async Task<bool> DelayAsync(TimeSpan delay, CancellationToken stop)
    {
        try
        {
            await Task.Delay(delay, _time, stop).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private static TimeSpan Next(TimeSpan backoff) =>
        backoff * 2 < MaxBackoff ? backoff * 2 : MaxBackoff;

    private static bool IsPortFault(Exception e) =>
        e is IOException or UnauthorizedAccessException or TimeoutException or InvalidOperationException;

    private static string Describe(Exception e) => e switch
    {
        TimeoutException => "write timed out",
        UnauthorizedAccessException => $"access denied: {e.Message}",
        IOException => $"I/O error: {e.Message}",
        _ => $"port closed: {e.Message}",
    };

    private string? FindPort()
    {
        try
        {
            return _findPort();
        }
        catch (Exception)
        {
            return null; // a failed lookup is the same as no device; the next round retries
        }
    }

    private string? PayloadFor(Tile tile)
    {
        try
        {
            return _payloadFor(tile);
        }
        catch (Exception)
        {
            return null; // a broken reader skips its tile; it must not take the link down
        }
    }

    private void Raise(LinkEvent e, string detail)
    {
        try
        {
            _onEvent?.Invoke(e, detail);
        }
        catch (Exception)
        {
            // The host's handler is not allowed to stop the link.
        }
    }

    private void RaiseFrame(byte[] raw)
    {
        try
        {
            FrameReceived?.Invoke(raw);
        }
        catch (Exception)
        {
            // As for Raise.
        }
    }

    private static string Placeholder(Tile tile) => tile switch
    {
        Tile.Cpu => CpuPlaceholder,
        Tile.Gpu => GpuPlaceholder,
        Tile.Memory => MemoryPlaceholder,
        _ => "{}",
    };

    /// <summary>The answering state of one open port.</summary>
    private sealed class Connection(PanelLink link, ISerialTransport transport)
    {
        private Handshake _handshake = new(link._tiles);
        private bool _forced;
        private int _forcedIndex;

        public bool SawEnq { get; private set; }

        public bool Unlocked => _forced || _handshake.Unlocked;

        /// <summary>A fresh handshake for the next unlock attempt.</summary>
        public void Restart() => _handshake = new Handshake(link._tiles);

        /// <summary>Sends the steady rotation without a confirmed unlock.</summary>
        public void ForceSteady() => _forced = true;

        public void Answer(byte arg, TimeSpan now)
        {
            SawEnq = true;
            if (!Unlocked)
            {
                var (tile, seq) = _handshake.OnEnq(arg, now);
                Send(tile, seq, link.PayloadFor(tile) ?? Placeholder(tile));
                return;
            }

            // Skip tiles with nothing to show, trying each tile at most once per ENQ, so the
            // rotation stays where it was when every reader is empty.
            for (var i = 0; i < link._tiles.Length; i++)
            {
                var (tile, seq) = NextSteady(arg, now);
                var payload = link.PayloadFor(tile);
                if (payload is null) continue;
                Send(tile, seq, payload);
                return;
            }
        }

        private (Tile Tile, byte Seq) NextSteady(byte arg, TimeSpan now)
        {
            if (!_forced) return _handshake.OnEnq(arg, now);
            var tile = link._tiles[_forcedIndex];
            _forcedIndex = (_forcedIndex + 1) % link._tiles.Length;
            return (tile, Frames.SteadySeq(tile));
        }

        private void Send(Tile tile, byte seq, string payload) =>
            transport.Write(Frames.EncodeReply(tile, seq, payload));
    }
}
