using System.Runtime.InteropServices;
using AtomManScreen.Protocol;

namespace AtomManScreen.Sensors;

/// <summary>
/// Volume tile: the default render endpoint's master volume, 0 when muted. The endpoint is
/// resolved on every call, so a changed default device is followed.
/// </summary>
public sealed class VolumeReader : ITileReader, IDisposable
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorCoClass { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object endpoint);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float db, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    private const uint ClsCtxAll = 23;
    private static readonly Guid EndpointVolumeIid = new("5CDF2C82-841E-4546-9722-0CF74078229A");

    private IMMDeviceEnumerator? _enumerator;

    public Tile Tile => Tile.Volume;

    public string? Read() => ReadValues() is { } r ? Payloads.Volume(r) : null;

    public VolumeReading? ReadValues()
    {
        // A second attempt re-creates the enumerator, in case the first one went stale.
        return TryRead() ?? (ResetEnumerator() ? TryRead() : null);
    }

    private VolumeReading? TryRead()
    {
        IMMDevice? device = null;
        object? raw = null;
        try
        {
            _enumerator ??= (IMMDeviceEnumerator)new MMDeviceEnumeratorCoClass();
            if (_enumerator.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device is null) return null;
            var iid = EndpointVolumeIid;
            if (device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out raw) != 0) return null;
            var volume = (IAudioEndpointVolume)raw;
            if (volume.GetMute(out bool muted) != 0) return null;
            if (volume.GetMasterVolumeLevelScalar(out float level) != 0) return null;
            return new VolumeReading(ToPercent(level, muted));
        }
        catch
        {
            return null;
        }
        finally
        {
            Release(raw);
            Release(device);
        }
    }

    internal static int ToPercent(float scalar, bool muted) =>
        muted ? 0 : (int)Math.Round(Math.Clamp(scalar, 0f, 1f) * 100.0, MidpointRounding.AwayFromZero);

    public void Dispose() => ResetEnumerator();

    private bool ResetEnumerator()
    {
        Release(_enumerator);
        _enumerator = null;
        return true;
    }

    private static void Release(object? com)
    {
        if (com is not null && Marshal.IsComObject(com))
        {
            try { Marshal.ReleaseComObject(com); } catch { }
        }
    }
}
