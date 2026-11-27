namespace AtomManScreen.Protocol;

// One record per tile. A null field is a reading the host does not have; Payloads decides
// what goes on the wire for it.

public sealed record CpuReading(string Model, int? TempC, int UsagePercent, long FreqKhz, int? Temp1C);

public sealed record GpuReading(string Name, int? TempC, int UsagePercent);

public sealed record MemoryReading(string Name, double UsedGb, double AvailableGb, double TotalGb, int UsagePercent);

public sealed record DiskReading(string Name, int? TempC, long UsedGb, long TotalGb, int UsagePercent);

public sealed record DateReading(DateTime LocalNow);

public sealed record NetworkReading(int? FanRpm, double RxBytesPerSec, double TxBytesPerSec);

public sealed record VolumeReading(int Percent);
