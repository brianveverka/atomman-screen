using System.Management;
using AtomManScreen.Protocol;

namespace AtomManScreen.Sensors;

/// <summary>
/// Disk tile for one drive letter. Size is read every call; the physical disk's name is
/// resolved once, and its temperature (storage reliability counters, which need admin) at
/// most every 30 s. Unelevated, the temperature is null.
/// </summary>
public sealed class DiskReader : ITileReader
{
    private const string StorageNamespace = @"\\.\root\Microsoft\Windows\Storage";
    private static readonly TimeSpan TempInterval = TimeSpan.FromSeconds(30);

    private readonly char _letter;
    private readonly Func<DateTime> _utcNow;
    private string? _name;
    private string? _physicalDeviceId;
    private int? _tempC;
    private DateTime _nextTempRead = DateTime.MinValue;

    public DiskReader(char? driveLetter = null, Func<DateTime>? utcNow = null)
    {
        string root = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        _letter = char.ToUpperInvariant(driveLetter ?? root[0]);
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public Tile Tile => Tile.Disk;

    public string? Read() => ReadValues() is { } r ? Payloads.Disk(r) : null;

    public DiskReading? ReadValues()
    {
        try
        {
            var drive = new DriveInfo(_letter.ToString());
            if (!drive.IsReady) return null;

            RefreshWmi();

            return Build(_name ?? $"{_letter}:", _tempC, drive.TotalSize, drive.AvailableFreeSpace);
        }
        catch
        {
            return null;
        }
    }

    internal static DiskReading Build(string name, int? tempC, long totalBytes, long freeBytes)
    {
        long used = Math.Max(0, totalBytes - freeBytes);
        int percent = totalBytes > 0
            ? Units.ClampPercent(used * 100.0 / totalBytes)
            : 0;
        return new DiskReading(name, tempC, (long)(used / Units.Gib), (long)(totalBytes / Units.Gib), percent);
    }

    // Name and temperature share one WMI trip, taken at most every 30 s (and so retried at
    // that pace while the name is still unresolved).
    private void RefreshWmi()
    {
        var now = _utcNow();
        if (now < _nextTempRead) return;
        _nextTempRead = now + TempInterval;

        try
        {
            if (_physicalDeviceId is null) ResolvePhysicalDisk();
            _tempC = _physicalDeviceId is null ? null : ReadTemperature(_physicalDeviceId);
        }
        catch
        {
            _tempC = null;
        }
    }

    // Takes MSFT_PhysicalDisk.DeviceId to be the disk number, which holds for plain disks
    // and not under Storage Spaces; there the name and temperature stay unresolved.
    private void ResolvePhysicalDisk()
    {
        var scope = Connect();
        string? diskNumber = null;
        using (var s = new ManagementObjectSearcher(scope,
            new ObjectQuery($"SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter = {(int)_letter}"), QueryOptions()))
        using (var results = s.Get())
        {
            foreach (ManagementBaseObject o in results)
            {
                using (o) { diskNumber ??= Convert.ToString(o["DiskNumber"]); }
            }
        }
        if (diskNumber is null) return;

        using var d = new ManagementObjectSearcher(scope,
            new ObjectQuery($"SELECT DeviceId, FriendlyName FROM MSFT_PhysicalDisk WHERE DeviceId = '{diskNumber}'"), QueryOptions());
        using var disks = d.Get();
        foreach (ManagementBaseObject o in disks)
        {
            using (o)
            {
                _name = (o["FriendlyName"] as string)?.Trim() is { Length: > 0 } n ? n : null;
                _physicalDeviceId = diskNumber;
            }
        }
    }

    private static int? ReadTemperature(string deviceId)
    {
        var scope = Connect();
        using var d = new ManagementObjectSearcher(scope,
            new ObjectQuery($"SELECT * FROM MSFT_PhysicalDisk WHERE DeviceId = '{deviceId}'"), QueryOptions());
        using var disks = d.Get();
        foreach (ManagementObject disk in disks)
        {
            using (disk)
            // The SMART read itself; it gets the same timeout as the queries.
            using (var counters = disk.GetRelated("MSFT_StorageReliabilityCounter", null, null, null, null, null, false, QueryOptions()))
            {
                foreach (ManagementBaseObject c in counters)
                {
                    using (c)
                    {
                        if (c["Temperature"] is { } t && Convert.ToInt32(t) is > 0 and < 150 and var v) return v;
                    }
                }
            }
        }
        return null;
    }

    // The readers run on the link's thread, so a WMI call that hangs would stop the screen.
    private static System.Management.EnumerationOptions QueryOptions() => new() { Timeout = TimeSpan.FromSeconds(5) };

    private static ManagementScope Connect()
    {
        var scope = new ManagementScope(StorageNamespace,
            new ConnectionOptions { Timeout = TimeSpan.FromSeconds(10) });
        scope.Connect();
        return scope;
    }
}
