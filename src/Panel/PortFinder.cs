using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AtomManScreen.Panel;

/// <summary>Finds the panel's COM port by its USB VID and PID, never by COM number.</summary>
public static class PortFinder
{
    public const string HardwareId = @"USB\VID_0416&PID_50A1";

    /// <summary>The COM port name of the panel, or null when it is not present.</summary>
    /// <remarks>
    /// Reads the registry and asks the configuration manager whether each instance is
    /// present, so it needs no elevation. Windows keeps an instance key for every USB socket
    /// the panel was ever seen on; one that is not present, or whose port is not in the
    /// current serial map, is stale and skipped.
    /// </remarks>
    public static string? Find()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            return FindOnWindows();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException
                                      or System.Security.SecurityException or DllNotFoundException
                                      or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static string? FindOnWindows()
    {
        using var device = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + HardwareId);
        if (device is null) return null;

        var mapped = MappedPorts();
        foreach (var instance in device.GetSubKeyNames().Order(StringComparer.OrdinalIgnoreCase))
        {
            using var parameters = device.OpenSubKey(instance + @"\Device Parameters");
            if (parameters?.GetValue("PortName") is not string port || port.Length == 0) continue;
            if (!mapped.Contains(port)) continue;
            if (!IsPresent(HardwareId + @"\" + instance)) continue;
            return port;
        }
        return null;
    }

    // HKLM\HARDWARE\DEVICEMAP\SERIALCOMM is volatile: it lists only the ports that exist now.
    [SupportedOSPlatform("windows")]
    private static HashSet<string> MappedPorts()
    {
        var ports = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var map = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
        if (map is null) return ports;
        foreach (var name in map.GetValueNames())
            if (map.GetValue(name) is string port) ports.Add(port);
        return ports;
    }

    private const uint CmLocateDevnodeNormal = 0; // succeeds only for a device that is present
    private const int CrSuccess = 0;

    private static bool IsPresent(string instanceId) =>
        NativeMethods.CM_Locate_DevNodeW(out _, instanceId, CmLocateDevnodeNormal) == CrSuccess;

    private static class NativeMethods
    {
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);
    }
}
