using System.Runtime.InteropServices;
using System.Text;
using AtomManScreen.Protocol;

namespace AtomManScreen.Sensors;

/// <summary>GPU tile from nvml.dll, which the NVIDIA driver installs. No nvml, no tile.</summary>
public sealed class GpuReader : ITileReader, IDisposable
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(60);

    // Loaded from System32 only, where the NVIDIA driver installs it: a service running as
    // LocalSystem must not pick up a DLL of that name from anywhere else.
    private const string Nvml = "nvml.dll";

    [StructLayout(LayoutKind.Sequential)]
    private struct Utilization { public uint Gpu; public uint Memory; }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Nvml, EntryPoint = "nvmlInit_v2")]
    private static extern int NvmlInit();

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Nvml, EntryPoint = "nvmlShutdown")]
    private static extern int NvmlShutdown();

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Nvml, EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
    private static extern int NvmlDeviceGetHandleByIndex(uint index, out IntPtr device);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Nvml, EntryPoint = "nvmlDeviceGetName")]
    private static extern int NvmlDeviceGetName(IntPtr device, [Out] byte[] name, uint length);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Nvml, EntryPoint = "nvmlDeviceGetTemperature")]
    private static extern int NvmlDeviceGetTemperature(IntPtr device, int sensor, out uint temp);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Nvml, EntryPoint = "nvmlDeviceGetUtilizationRates")]
    private static extern int NvmlDeviceGetUtilizationRates(IntPtr device, out Utilization util);

    private bool _initialised;
    private IntPtr _device;
    private string _name = "";
    private DateTime _nextAttempt = DateTime.MinValue;

    public Tile Tile => Tile.Gpu;

    public string? Read() => ReadValues() is { } r ? Payloads.Gpu(r) : null;

    public GpuReading? ReadValues()
    {
        try
        {
            if (!_initialised && !TryInit()) return null;

            int? temp = NvmlDeviceGetTemperature(_device, 0, out uint t) == 0 ? (int)t : null;
            if (NvmlDeviceGetUtilizationRates(_device, out var u) != 0)
            {
                // The device may have gone (driver reset): start over on a later call.
                Shutdown();
                return null;
            }
            return new GpuReading(_name, temp, Units.ClampPercent(u.Gpu));
        }
        catch
        {
            // DllNotFoundException, EntryPointNotFoundException and the like.
            Shutdown();
            return null;
        }
    }

    public void Dispose() => Shutdown();

    private bool TryInit()
    {
        var now = DateTime.UtcNow;
        if (now < _nextAttempt) return false;
        _nextAttempt = now + RetryInterval;
        try
        {
            if (NvmlInit() != 0) return false;
            if (NvmlDeviceGetHandleByIndex(0, out _device) != 0)
            {
                NvmlShutdown();
                return false;
            }
            var buf = new byte[96];
            if (NvmlDeviceGetName(_device, buf, (uint)buf.Length) == 0)
            {
                int end = Array.IndexOf(buf, (byte)0);
                _name = Encoding.ASCII.GetString(buf, 0, end >= 0 ? end : buf.Length).Trim();
            }
            if (_name.Length == 0) _name = "NVIDIA GPU";
            _initialised = true;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void Shutdown()
    {
        if (!_initialised) return;
        _initialised = false;
        try { NvmlShutdown(); } catch { }
    }
}
