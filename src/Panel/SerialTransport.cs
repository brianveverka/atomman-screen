using System.IO.Ports;

namespace AtomManScreen.Panel;

/// <summary>The open serial port, as the link uses it. Replaced by a fake in tests.</summary>
internal interface ISerialTransport : IDisposable
{
    /// <summary>Blocks up to the read timeout; returns 0 when nothing arrived.</summary>
    int Read(byte[] buffer);

    void Write(byte[] data);

    void SetDtr(bool high);
}

/// <summary>System.IO.Ports implementation: 115200 8N1, DTR asserted, no RTS/CTS.</summary>
internal sealed class SerialPortTransport : ISerialTransport
{
    private static readonly int TimeoutMs = 1000;

    private readonly SerialPort _port;
    private int _disposed;

    private SerialPortTransport(SerialPort port) => _port = port;

    /// <summary>Opens the port and discards anything already buffered.</summary>
    /// <exception cref="UnauthorizedAccessException">Another program holds the port.</exception>
    /// <exception cref="IOException">The port does not exist or cannot be opened.</exception>
    public static ISerialTransport Open(string portName)
    {
        // SerialPort has no DSR/DTR output flow control (pyserial's dsrdtr). DTR is held high
        // as a host-present signal, which is what the device side sees either way, and the
        // link drives it for the unlock pulse.
        var port = new SerialPort(portName, 115200, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            DtrEnable = true,
            RtsEnable = false,
            ReadTimeout = TimeoutMs,
            WriteTimeout = TimeoutMs,
        };
        try
        {
            port.Open();
            port.DiscardInBuffer();
            port.DiscardOutBuffer();
            return new SerialPortTransport(port);
        }
        catch
        {
            port.Dispose();
            throw;
        }
    }

    public int Read(byte[] buffer)
    {
        try
        {
            return _port.Read(buffer, 0, buffer.Length);
        }
        catch (TimeoutException)
        {
            return 0;
        }
    }

    public void Write(byte[] data) => _port.Write(data, 0, data.Length);

    public void SetDtr(bool high) => _port.DtrEnable = high;

    // Called from the link's thread and from the cancellation callback; closes once.
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try
        {
            _port.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // An unplugged device can fail its close; the handle is released regardless.
        }
    }
}
