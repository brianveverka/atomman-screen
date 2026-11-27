using AtomManScreen.Protocol;
using AtomManScreen.Sensors;
using AtomManScreen.Service;

namespace AtomManScreen.Tests.Service;

public class ServiceConfigTests
{
    private static (ServiceConfig Config, List<string> Warnings) Parse(string json)
    {
        var warnings = new List<string>();
        return (ServiceConfig.Parse(json, warnings.Add), warnings);
    }

    [Fact]
    public void MissingFileGivesDefaultsWithoutWarning()
    {
        var warnings = new List<string>();
        var c = ServiceConfig.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"), warnings.Add);
        Assert.Equal(ServiceConfig.DefaultTiles, c.Tiles);
        Assert.Null(c.DiskLetter);
        Assert.Null(c.NetworkAdapter);
        Assert.Empty(warnings);
    }

    [Fact]
    public void DefaultTilesAreAllSevenInOrder()
    {
        Assert.Equal(
            new[] { Tile.Cpu, Tile.Gpu, Tile.Memory, Tile.Disk, Tile.Date, Tile.Network, Tile.Volume },
            ServiceConfig.DefaultTiles);
    }

    [Fact]
    public void LoadReadsAFile()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        File.WriteAllText(path, """{ "tiles": ["net", "cpu"], "disk": "d" }""");
        try
        {
            var warnings = new List<string>();
            var c = ServiceConfig.Load(path, warnings.Add);
            Assert.Equal(new[] { Tile.Network, Tile.Cpu }, c.Tiles);
            Assert.Equal('D', c.DiskLetter);
            Assert.Empty(warnings);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void EmptyObjectGivesDefaults()
    {
        var (c, w) = Parse("{}");
        Assert.Equal(ServiceConfig.DefaultTiles, c.Tiles);
        Assert.Null(c.DiskLetter);
        Assert.Null(c.NetworkAdapter);
        Assert.Empty(w);
    }

    [Fact]
    public void TilesKeepConfiguredOrder()
    {
        var (c, w) = Parse("""{ "tiles": ["vol", "cpu", "date"] }""");
        Assert.Equal(new[] { Tile.Volume, Tile.Cpu, Tile.Date }, c.Tiles);
        Assert.Empty(w);
    }

    [Fact]
    public void TileNamesAreCaseInsensitive()
    {
        var (c, w) = Parse("""{ "tiles": ["CPU", "Gpu", "MeM", "DISK", "Date", "NET", "Vol"] }""");
        Assert.Equal(ServiceConfig.DefaultTiles, c.Tiles);
        Assert.Empty(w);
    }

    [Fact]
    public void DuplicateTilesAreRemoved()
    {
        var (c, w) = Parse("""{ "tiles": ["cpu", "gpu", "CPU", "cpu"] }""");
        Assert.Equal(new[] { Tile.Cpu, Tile.Gpu }, c.Tiles);
        Assert.Empty(w);
    }

    [Fact]
    public void UnknownTileWarnsOnceAndFallsBackToDefault()
    {
        var (c, w) = Parse("""{ "tiles": ["cpu", "weather", "battery"] }""");
        Assert.Equal(ServiceConfig.DefaultTiles, c.Tiles);
        var one = Assert.Single(w);
        Assert.Contains("weather", one);
    }

    [Fact]
    public void EmptyTileListFallsBackToDefault()
    {
        var (c, w) = Parse("""{ "tiles": [] }""");
        Assert.Equal(ServiceConfig.DefaultTiles, c.Tiles);
        Assert.Single(w);
    }

    [Theory]
    [InlineData("\"cpu\"")]
    [InlineData("5")]
    [InlineData("[1, 2]")]
    public void TilesOfTheWrongShapeFallBack(string value)
    {
        var (c, w) = Parse("{ \"tiles\": " + value + " }");
        Assert.Equal(ServiceConfig.DefaultTiles, c.Tiles);
        Assert.Single(w);
    }

    [Theory]
    [InlineData("C", 'C')]
    [InlineData("d", 'D')]
    [InlineData("E:", 'E')]
    [InlineData("f:\\", 'F')]
    [InlineData(" g ", 'G')]
    public void DiskLetterIsAccepted(string value, char expected)
    {
        var (c, w) = Parse("{ \"disk\": \"" + value.Replace("\\", "\\\\") + "\" }");
        Assert.Equal(expected, c.DiskLetter);
        Assert.Empty(w);
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"CD\"")]
    [InlineData("\"1\"")]
    [InlineData("\"C:x\"")]
    [InlineData("\"C:\\\\x\"")]
    [InlineData("3")]
    [InlineData("true")]
    public void BadDiskFallsBackToSystemDrive(string value)
    {
        var (c, w) = Parse("{ \"disk\": " + value + " }");
        Assert.Null(c.DiskLetter);
        Assert.Single(w);
    }

    [Fact]
    public void NetworkAdapterIsTrimmedAndEmptyMeansAutomatic()
    {
        Assert.Equal("Ethernet 2", Parse("""{ "networkAdapter": " Ethernet 2 " }""").Config.NetworkAdapter);
        var (c, w) = Parse("""{ "networkAdapter": "" }""");
        Assert.Null(c.NetworkAdapter);
        Assert.Empty(w);
    }

    [Fact]
    public void NetworkAdapterOfTheWrongTypeFallsBack()
    {
        var (c, w) = Parse("""{ "networkAdapter": 7 }""");
        Assert.Null(c.NetworkAdapter);
        Assert.Single(w);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"tiles\": [")]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("\"cpu\"")]
    public void MalformedFileGivesDefaultsWithOneWarning(string text)
    {
        var (c, w) = Parse(text);
        Assert.Equal(ServiceConfig.DefaultTiles, c.Tiles);
        Assert.Null(c.DiskLetter);
        Assert.Null(c.NetworkAdapter);
        Assert.Single(w);
    }

    [Fact]
    public void BadSettingDoesNotSpoilTheGoodOnes()
    {
        var (c, w) = Parse("""{ "tiles": ["bogus"], "disk": "zz", "networkAdapter": "Wi-Fi" }""");
        Assert.Equal(ServiceConfig.DefaultTiles, c.Tiles);
        Assert.Null(c.DiskLetter);
        Assert.Equal("Wi-Fi", c.NetworkAdapter);
        Assert.Equal(2, w.Count);
    }

    [Fact]
    public void UnknownSettingIsIgnoredWithAWarning()
    {
        var (c, w) = Parse("""{ "weather": true, "disk": "D" }""");
        Assert.Equal('D', c.DiskLetter);
        Assert.Single(w);
    }

    [Fact]
    public void CommentsAndTrailingCommasAreAllowed()
    {
        var (c, w) = Parse("""
            // a comment
            {
              "tiles": ["cpu", "mem",], // trailing comma
              /* block */ "disk": "D",
            }
            """);
        Assert.Equal(new[] { Tile.Cpu, Tile.Memory }, c.Tiles);
        Assert.Equal('D', c.DiskLetter);
        Assert.Empty(w);
    }

    [Fact]
    public void ShippedExampleParsesCleanly()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "atomman-screen.example.json");
        Assert.True(File.Exists(path), path);
        var warnings = new List<string>();
        var c = ServiceConfig.Load(path, warnings.Add);
        Assert.Empty(warnings);
        Assert.Equal(ServiceConfig.DefaultTiles, c.Tiles);
    }
}

public class ReaderFactoryTests
{
    [Theory]
    [InlineData(Tile.Cpu)]
    [InlineData(Tile.Gpu)]
    [InlineData(Tile.Memory)]
    [InlineData(Tile.Disk)]
    [InlineData(Tile.Date)]
    [InlineData(Tile.Network)]
    [InlineData(Tile.Volume)]
    public void EachTileGetsItsOwnReader(Tile tile)
    {
        var reader = ReaderFactory.Create(tile, ServiceConfig.Parse("{}", _ => { }));
        try { Assert.Equal(tile, reader.Tile); }
        finally { ReaderFactory.DisposeAll([reader]); }
    }

    [Fact]
    public void BatteryHasNoReader()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ReaderFactory.Create(Tile.Battery, ServiceConfig.Parse("{}", _ => { })));
    }

    [Fact]
    public void CreateAllBuildsOneReaderPerConfiguredTile()
    {
        var config = ServiceConfig.Parse("""{ "tiles": ["date", "mem"] }""", _ => { });
        var readers = ReaderFactory.CreateAll(config);
        try
        {
            Assert.Equal(2, readers.Count);
            Assert.IsType<DateReader>(readers[Tile.Date]);
            Assert.IsType<MemoryReader>(readers[Tile.Memory]);
        }
        finally { ReaderFactory.DisposeAll(readers.Values); }
    }
}
