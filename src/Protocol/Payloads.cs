using System.Globalization;
using System.Text;

namespace AtomManScreen.Protocol;

/// <summary>Builds the text payload of each tile, braces included.</summary>
public static class Payloads
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // A reading the host does not have is sent as an empty field: the panel then draws no
    // number there, where a 0 would read as a real value (plan.md, "Spike findings").
    private const string MissingValue = "";

    public static string Cpu(CpuReading r) =>
        $"{{CPU:{Clean(r.Model)};Tempr:{Num(r.TempC)};Useage:{Pct(r.UsagePercent)};Freq:{r.FreqKhz.ToString(Inv)};Tempr1:{Num(r.Temp1C)};}}";

    public static string Gpu(GpuReading r) =>
        $"{{GPU:{Clean(r.Name)};Tempr:{Num(r.TempC)};Useage:{Pct(r.UsagePercent)}}}";

    public static string Memory(MemoryReading r) =>
        $"{{Memory:{Clean(r.Name)};Used:{Gb(r.UsedGb)};Available:{Gb(r.AvailableGb)};Total:{Gb(r.TotalGb)};Useage:{Pct(r.UsagePercent)}}}";

    public static string Disk(DiskReading r) =>
        $"{{DiskName:{Clean(r.Name)};Tempr:{Num(r.TempC)};UsageSpace:{r.UsedGb.ToString(Inv)};AllSpace:{r.TotalGb.ToString(Inv)};Usage:{Pct(r.UsagePercent)}}}";

    public static string Date(DateReading r)
    {
        var t = r.LocalNow;
        var week = (int)t.DayOfWeek; // 0 = Sunday
        return $"{{Date:{t.ToString("yyyy/MM/dd", Inv)};Time:{t.ToString("HH:mm:ss", Inv)};Week:{week.ToString(Inv)};Weather:255;TemprLo:,TemprHi:,Zone:,Desc:}}";
    }

    public static string Network(NetworkReading r) =>
        $"{{SPEED:{Num(r.FanRpm)};NETWORK:{Rate(r.RxBytesPerSec)},{Rate(r.TxBytesPerSec)}}}";

    public static string Volume(VolumeReading r) => $"{{VOLUME:{Pct(r.Percent)}}}";

    private static string Num(int? v) => v is { } n ? n.ToString(Inv) : MissingValue;

    private static string Pct(int v) => Math.Clamp(v, 0, 100).ToString(Inv);

    private static string Gb(double v) => v.ToString("0.0", Inv);

    private static string Rate(double bytesPerSec)
    {
        var v = double.IsNaN(bytesPerSec) || bytesPerSec < 0 ? 0 : bytesPerSec / 1024.0;
        var unit = 'K';
        // Compared after rounding, so 1023.96 K is written as 1.0M and never as 1024.0K.
        if (Math.Round(v, 1) >= 1024) { v /= 1024; unit = 'M'; }
        if (Math.Round(v, 1) >= 1024) { v /= 1024; unit = 'G'; }
        return $"{v.ToString("0.0", Inv)}{unit}/s";
    }

    // Removes what would break the frame: payload delimiters and anything Latin-1 cannot carry.
    private static string Clean(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
            if (c <= 0xFF && c != ';' && c != '{' && c != '}') sb.Append(c);
        return sb.ToString();
    }
}
