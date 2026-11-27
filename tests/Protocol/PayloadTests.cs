using AtomManScreen.Protocol;

namespace AtomManScreen.Tests.Protocol;

public class PayloadTests
{
    [Fact]
    public void TileIdsMatchThePanel()
    {
        Assert.Equal(0x53, (byte)Tile.Cpu);
        Assert.Equal(0x36, (byte)Tile.Gpu);
        Assert.Equal(0x49, (byte)Tile.Memory);
        Assert.Equal(0x4F, (byte)Tile.Disk);
        Assert.Equal(0x6B, (byte)Tile.Date);
        Assert.Equal(0x27, (byte)Tile.Network);
        Assert.Equal(0x10, (byte)Tile.Volume);
        Assert.Equal(0x1A, (byte)Tile.Battery);
    }

    [Fact]
    public void ARateJustUnderTheNextUnitRoundsIntoIt()
    {
        Assert.Contains("NETWORK:1.0M/s,", Payloads.Network(new NetworkReading(1, 1023.96 * 1024, 0)));
        Assert.Contains("NETWORK:1023.9K/s,", Payloads.Network(new NetworkReading(1, 1023.9 * 1024, 0)));
    }

    [Fact]
    public void Cpu() => Assert.Equal(
        "{CPU:Intel(R) Core(TM) Ultra 9 185H;Tempr:55;Useage:5;Freq:4364241;Tempr1:64;}",
        Payloads.Cpu(new CpuReading("Intel(R) Core(TM) Ultra 9 185H", 55, 5, 4364241, 64)));

    [Fact]
    public void Gpu() => Assert.Equal(
        "{GPU:NVIDIA GeForce RTX 4070;Tempr:1000;Useage:7}",
        Payloads.Gpu(new GpuReading("NVIDIA GeForce RTX 4070", 1000, 7)));

    [Fact]
    public void Memory() => Assert.Equal(
        "{Memory:Generic Memory;Used:14.1;Available:81.4;Total:95.5;Useage:14}",
        Payloads.Memory(new MemoryReading("Generic Memory", 14.1, 81.4, 95.5, 14)));

    [Fact]
    public void Disk() => Assert.Equal(
        "{DiskName:KINGSTON OM8PGP41024Q-A0;Tempr:41;UsageSpace:2363;AllSpace:2815;Usage:83}",
        Payloads.Disk(new DiskReading("KINGSTON OM8PGP41024Q-A0", 41, 2363, 2815, 83)));

    [Fact]
    public void Date()
    {
        var d = new DateTime(2026, 11, 26, 9, 44, 53);
        Assert.Equal(DayOfWeek.Thursday, d.DayOfWeek);
        Assert.Equal(
            "{Date:2026/11/26;Time:09:44:53;Week:4;Weather:255;TemprLo:,TemprHi:,Zone:,Desc:}",
            Payloads.Date(new DateReading(d)));
    }

    [Fact]
    public void DateWeekIsZeroOnSunday() =>
        Assert.Contains(";Week:0;", Payloads.Date(new DateReading(new DateTime(2026, 11, 29, 0, 0, 0))));

    [Fact]
    public void Network() => Assert.Equal(
        "{SPEED:2169;NETWORK:34.2K/s,23.4K/s}",
        Payloads.Network(new NetworkReading(2169, 34.2 * 1024, 23.4 * 1024)));

    [Theory]
    [InlineData(0, "0.0K/s")]
    [InlineData(1023.0 * 1024, "1023.0K/s")]
    [InlineData(1024.0 * 1024, "1.0M/s")]
    [InlineData(1536.0 * 1024, "1.5M/s")]
    [InlineData(1024.0 * 1024 * 1024, "1.0G/s")]
    public void NetworkRateUnits(double bytes, string expected) =>
        Assert.Equal("{SPEED:0;NETWORK:" + expected + ",0.0K/s}", Payloads.Network(new NetworkReading(0, bytes, 0)));

    [Fact]
    public void Volume() => Assert.Equal("{VOLUME:42}", Payloads.Volume(new VolumeReading(42)));

    [Fact]
    public void NullTemperatureAndFanAreEmptyFields()
    {
        Assert.Equal("{CPU:X;Tempr:;Useage:1;Freq:2;Tempr1:;}", Payloads.Cpu(new CpuReading("X", null, 1, 2, null)));
        Assert.Equal("{SPEED:;NETWORK:0.0K/s,0.0K/s}", Payloads.Network(new NetworkReading(null, 0, 0)));
        Assert.Contains("Tempr:;", Payloads.Gpu(new GpuReading("X", null, 1)));
        Assert.Contains("Tempr:;", Payloads.Disk(new DiskReading("X", null, 1, 2, 3)));
    }

    [Fact]
    public void NamesAreStrippedOfFrameBreakers() =>
        Assert.Equal("{GPU:ABCD;Tempr:1;Useage:2}",
            Payloads.Gpu(new GpuReading("A;B{C}€D中", 1, 2)));

    [Fact]
    public void PercentagesAreClamped()
    {
        Assert.Equal("{VOLUME:100}", Payloads.Volume(new VolumeReading(250)));
        Assert.Equal("{VOLUME:0}", Payloads.Volume(new VolumeReading(-5)));
        Assert.Contains("Useage:100}", Payloads.Gpu(new GpuReading("X", 1, 101)));
    }
}
