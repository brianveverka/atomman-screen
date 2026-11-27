param([string]$Out)
# Read-only sensor probe for the atomman-screen spike. Run once elevated and once as SYSTEM.
$ErrorActionPreference = 'Continue'
$lines = New-Object System.Collections.Generic.List[string]
function Say($s) { $lines.Add([string]$s) }

Say (Get-Date -Format o)
Say ("whoami: " + [Security.Principal.WindowsIdentity]::GetCurrent().Name)
Say ("session: " + [Diagnostics.Process]::GetCurrentProcess().SessionId)

Say '--- MSAcpi_ThermalZoneTemperature'
try {
  $z = @(Get-CimInstance -Namespace root/wmi -ClassName MSAcpi_ThermalZoneTemperature -ErrorAction Stop)
  Say ("count " + $z.Count)
  foreach ($i in $z) { Say ("{0} raw={1} C={2:N1}" -f $i.InstanceName, $i.CurrentTemperature, ($i.CurrentTemperature / 10 - 273.15)) }
} catch { Say ("ERR " + $_.Exception.Message) }

Say '--- Thermal Zone Information counters'
try {
  foreach ($s in (Get-Counter '\Thermal Zone Information(*)\*' -ErrorAction Stop).CounterSamples) { Say ("{0} = {1}" -f $s.Path, $s.CookedValue) }
} catch { Say ("ERR " + $_.Exception.Message) }

Say '--- Storage reliability (SMART temperature)'
try {
  foreach ($d in Get-PhysicalDisk) {
    try { $r = $d | Get-StorageReliabilityCounter -ErrorAction Stop; Say ("{0} | {1} | temp={2} max={3}" -f $d.DeviceId, $d.FriendlyName, $r.Temperature, $r.TemperatureMax) }
    catch { Say ("{0} | {1} | ERR {2}" -f $d.DeviceId, $d.FriendlyName, $_.Exception.Message) }
  }
} catch { Say ("ERR " + $_.Exception.Message) }

Say '--- Default render endpoint volume (Core Audio)'
try {
  Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
[Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioEndpointVolume {
  int f0(); int f1(); int f2(); int f3(); int f4(); int f5();
  int GetMasterVolumeLevelScalar(out float level);
  int f7(); int f8(); int f9(); int f10(); int f11();
  int GetMute(out bool mute);
}
[Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice { int Activate(ref Guid id, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator { int f0(); int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice dev); }
[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
public static class AtomSpikeAudio {
  public static string Read() {
    var en = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
    IMMDevice dev; int hr = en.GetDefaultAudioEndpoint(0, 1, out dev);
    if (hr != 0) return "GetDefaultAudioEndpoint hr=0x" + hr.ToString("X8");
    Guid iid = typeof(IAudioEndpointVolume).GUID; object o;
    hr = dev.Activate(ref iid, 23, IntPtr.Zero, out o);
    if (hr != 0) return "Activate hr=0x" + hr.ToString("X8");
    var v = (IAudioEndpointVolume)o; float lvl; bool mute;
    v.GetMasterVolumeLevelScalar(out lvl); v.GetMute(out mute);
    return "volume=" + Math.Round(lvl * 100) + " mute=" + mute;
  }
}
'@ -ErrorAction Stop
  Say ([AtomSpikeAudio]::Read())
} catch { Say ("ERR " + $_.Exception.Message) }

[IO.File]::WriteAllLines($Out, $lines)
