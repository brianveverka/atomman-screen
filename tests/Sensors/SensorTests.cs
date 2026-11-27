using System.Diagnostics;
using System.Runtime.Versioning;
using AtomManScreen.Protocol;
using AtomManScreen.Sensors;

[assembly: SupportedOSPlatform("windows")]

namespace AtomManScreen.Tests.Sensors;

public class SensorUnitTests
{
    [Fact]
    public void FrequencyIsNominalTimesPerformance()
    {
        Assert.Equal(4_200_000, CpuReader.ComputeFreqKhz(3000, 140));
        Assert.Equal(0, CpuReader.ComputeFreqKhz(0, 100));
        Assert.Equal(0, CpuReader.ComputeFreqKhz(3000, -1));
    }

    [Fact]
    public void MemoryBuildUsesGibToOneDecimal()
    {
        ulong gib = 1024UL * 1024 * 1024;
        var r = MemoryReader.Build((ulong)(95.5 * gib), (ulong)(81.4 * gib), 15);
        Assert.Equal("Generic Memory", r.Name);
        Assert.Equal(95.5, r.TotalGb);
        Assert.Equal(81.4, r.AvailableGb);
        Assert.Equal(14.1, r.UsedGb);
        Assert.Equal(15, r.UsagePercent);
    }

    [Fact]
    public void DiskBuildConvertsToWholeGibAndRoundsPercent()
    {
        long gib = 1024L * 1024 * 1024;
        var r = DiskReader.Build("X", 41, 2815 * gib, 452 * gib);
        Assert.Equal(2363, r.UsedGb);
        Assert.Equal(2815, r.TotalGb);
        Assert.Equal(84, r.UsagePercent);
        Assert.Equal(41, r.TempC);
    }

    [Fact]
    public void ClockIsInjected()
    {
        var t = new DateTime(2026, 11, 26, 9, 44, 53);
        Assert.Equal(t, new DateReader(() => t).ReadValues()!.LocalNow);
        Assert.Equal(Tile.Date, new DateReader().Tile);
    }

    [Fact]
    public void RateIsDeltaOverTimeAndSurvivesCounterReset()
    {
        Assert.Equal(500, NetworkReader.Rate(1000, 2000, 2.0));
        Assert.Equal(0, NetworkReader.Rate(2000, 1000, 1.0));
        Assert.Equal(0, NetworkReader.Rate(1000, 2000, 0));
    }

    private static NetworkReader.AdapterInfo A(string id, bool up = true, bool loop = false, bool tun = false,
        bool gw = true, ulong rx = 0, ulong tx = 0) => new(id, id, up, loop, tun, gw, rx, tx);

    [Fact]
    public void DefaultAdapterIsBusiestUpNonTunnelWithGateway()
    {
        var list = new[]
        {
            A("loop", loop: true, rx: 9999),
            A("tunnel", tun: true, rx: 9999),
            A("down", up: false, rx: 9999),
            A("nogw", gw: false, rx: 9999),
            A("wifi", rx: 10, tx: 10),
            A("eth", rx: 500, tx: 100),
        };
        Assert.Equal("eth", NetworkReader.Choose(list, null)!.Value.Id);
        Assert.Equal("wifi", NetworkReader.Choose(list, "WIFI")!.Value.Id);
        Assert.Null(NetworkReader.Choose(list, "missing"));
        Assert.Null(NetworkReader.Choose(Array.Empty<NetworkReader.AdapterInfo>(), null));
    }

    [Fact]
    public void NetworkReaderFirstCallIsZeroThenDelta()
    {
        ulong rx = 1000, tx = 5000;
        long ticks = Stopwatch.Frequency;
        var r = new NetworkReader(null, () => new[] { A("eth", rx: rx, tx: tx) }, () => ticks);
        var first = r.ReadValues()!;
        Assert.Equal(0, first.RxBytesPerSec);
        Assert.Null(first.FanRpm);
        rx += 2000; tx += 400; ticks += 2 * Stopwatch.Frequency;
        var second = r.ReadValues()!;
        Assert.Equal(1000, second.RxBytesPerSec, 3);
        Assert.Equal(200, second.TxBytesPerSec, 3);
    }

    [Fact]
    public void AutomaticAdapterChangesOnlyForAClearWinnerAfterAMinute()
    {
        ulong ethTotal = 1000, wifiTotal = 10;
        long ticks = Stopwatch.Frequency;
        string? reading = null;
        var r = new NetworkReader(null, () =>
        {
            // Tell the two apart by the rate: each call adds 100 bytes to eth, 300 to wifi.
            ethTotal += 100; wifiTotal += 300;
            return new[] { A("eth", rx: ethTotal), A("wifi", rx: wifiTotal) };
        }, () => ticks);

        string Step(double seconds)
        {
            ticks += (long)(seconds * Stopwatch.Frequency);
            var v = r.ReadValues()!;
            reading = v.RxBytesPerSec switch { 100 => "eth", 300 => "wifi", 0 => "switch", _ => "?" };
            return reading;
        }

        Assert.Equal("switch", Step(1)); // first call: eth chosen, no rate yet
        Assert.Equal("eth", Step(1));
        // wifi overtakes eth but is not twice it: after a minute eth is kept
        wifiTotal = ethTotal + 500;
        Assert.Equal("eth", Step(1));
        ticks += 61 * Stopwatch.Frequency;
        Assert.NotEqual("switch", Step(1));
        Assert.Equal("eth", Step(1));
        // wifi at more than twice eth: at the next minute it takes over, with one zero reading
        wifiTotal = ethTotal * 3;
        Assert.Equal("eth", Step(1)); // the minute has not passed
        ticks += 61 * Stopwatch.Frequency;
        Assert.Equal("switch", Step(1));
        Assert.Equal("wifi", Step(1));
    }

    [Fact]
    public void VolumeMuteReportsZeroAndScalarRounds()
    {
        Assert.Equal(0, VolumeReader.ToPercent(0.5f, true));
        Assert.Equal(26, VolumeReader.ToPercent(0.26f, false));
        Assert.Equal(100, VolumeReader.ToPercent(1.5f, false));
    }
}

public class SensorLiveTests
{
    private static T? Twice<T>(Func<T?> read) where T : class
    {
        read();
        Thread.Sleep(1000);
        return read();
    }

    [Fact]
    public void Cpu()
    {
        using var reader = new CpuReader();
        var r = Twice(reader.ReadValues);
        Assert.NotNull(r);
        Assert.InRange(r.UsagePercent, 0, 100);
        Assert.False(string.IsNullOrWhiteSpace(r.Model));
        Assert.InRange(r.FreqKhz, 400_000, 7_000_000);
        Assert.Null(r.TempC);
        Assert.Null(r.Temp1C);
    }

    [Fact]
    public void Gpu()
    {
        using var reader = new GpuReader();
        var r = Twice(reader.ReadValues); // null is valid without an NVIDIA driver
        if (r is null) return;
        Assert.InRange(r.UsagePercent, 0, 100);
        Assert.False(string.IsNullOrWhiteSpace(r.Name));
        if (r.TempC is { } t) Assert.InRange(t, 1, 120);
    }

    [Fact]
    public void Memory()
    {
        var r = Twice(new MemoryReader().ReadValues);
        Assert.NotNull(r);
        Assert.True(r.TotalGb > 1);
        Assert.InRange(r.UsagePercent, 0, 100);
        Assert.InRange(r.UsedGb + r.AvailableGb - r.TotalGb, -0.2, 0.2);
    }

    [Fact]
    public void Disk()
    {
        var r = Twice(new DiskReader().ReadValues);
        Assert.NotNull(r);
        Assert.True(r.TotalGb > 1);
        Assert.InRange(r.UsedGb, 0, r.TotalGb);
        Assert.InRange(r.UsagePercent, 0, 100);
        Assert.False(string.IsNullOrWhiteSpace(r.Name));
        if (r.TempC is { } t) Assert.InRange(t, 1, 120);
    }

    [Fact]
    public void Date()
    {
        var r = new DateReader().ReadValues();
        Assert.NotNull(r);
        Assert.InRange((DateTime.Now - r.LocalNow).TotalSeconds, -5, 5);
    }

    [Fact]
    public void Network()
    {
        var reader = new NetworkReader();
        var r = Twice(reader.ReadValues); // null is valid on a machine with no connected adapter
        if (r is null) return;
        Assert.True(r.RxBytesPerSec >= 0);
        Assert.True(r.TxBytesPerSec >= 0);
        Assert.Null(r.FanRpm);
    }

    [Fact]
    public void Volume()
    {
        using var reader = new VolumeReader();
        var r = Twice(reader.ReadValues); // null is valid with no audio endpoint
        if (r is null) return;
        Assert.InRange(r.Percent, 0, 100);
    }
}
