// PanelProbe: drives the panel with fixed, recognisable payloads so what it draws can be
// read off the screen, and prints every link event and every non-ENQ frame from the panel.
//
//   PanelProbe --find                      print the panel's COM port and exit
//   PanelProbe [--tiles cpu,gpu,...] [--raw <tile>=<payload>]... [--trace]
//
// --raw replaces a tile's payload verbatim, braces included, e.g. --raw "gpu={GPU:X;Tempr:;Useage:-1}".
// Ctrl+C stops it.

using System.Globalization;
using AtomManScreen.Panel;
using AtomManScreen.Protocol;

var tileNames = new Dictionary<string, Tile>(StringComparer.OrdinalIgnoreCase)
{
    ["cpu"] = Tile.Cpu, ["gpu"] = Tile.Gpu, ["mem"] = Tile.Memory, ["memory"] = Tile.Memory,
    ["disk"] = Tile.Disk, ["date"] = Tile.Date, ["net"] = Tile.Network, ["network"] = Tile.Network,
    ["vol"] = Tile.Volume, ["volume"] = Tile.Volume, ["bat"] = Tile.Battery, ["battery"] = Tile.Battery,
};

List<Tile> tiles = [Tile.Cpu, Tile.Gpu, Tile.Memory, Tile.Disk, Tile.Date, Tile.Network, Tile.Volume];
var raw = new Dictionary<Tile, string>();
var trace = false;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--find":
            Console.WriteLine(PortFinder.Find() ?? "not found");
            return 0;
        case "--trace":
            trace = true;
            break;
        case "--tiles" when i + 1 < args.Length:
            tiles = [];
            foreach (var name in args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!tileNames.TryGetValue(name, out var t)) return Usage($"unknown tile '{name}'");
                tiles.Add(t);
            }
            if (tiles.Count == 0) return Usage("--tiles needs at least one tile");
            break;
        case "--raw" when i + 1 < args.Length:
            var spec = args[++i];
            var eq = spec.IndexOf('=');
            if (eq <= 0 || !tileNames.TryGetValue(spec[..eq], out var rawTile)) return Usage($"bad --raw '{spec}'");
            raw[rawTile] = spec[(eq + 1)..];
            break;
        default:
            return Usage($"unknown argument '{args[i]}'");
    }
}

string? PayloadFor(Tile tile)
{
    var payload = raw.TryGetValue(tile, out var r) ? r : tile switch
    {
        Tile.Cpu => Payloads.Cpu(new CpuReading("PROBE", 12, 42, 1234567, 12)),
        Tile.Gpu => Payloads.Gpu(new GpuReading("PROBE", 12, 42)),
        Tile.Memory => Payloads.Memory(new MemoryReading("PROBE", 4.2, 12.3, 16.5, 42)),
        Tile.Disk => Payloads.Disk(new DiskReading("PROBE", 12, 42, 100, 42)),
        Tile.Date => Payloads.Date(new DateReading(DateTime.Now)),
        Tile.Network => Payloads.Network(new NetworkReading(1234, 42 * 1024, 12 * 1024)),
        Tile.Volume => Payloads.Volume(new VolumeReading(42)),
        _ => null,
    };
    if (trace) Log($"send {tile} {payload ?? "(skipped)"}");
    return payload;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

var link = new PanelLink(tiles, PayloadFor, (e, detail) => Log($"{e} {detail}"));
link.FrameReceived += frame => Log($"frame {Convert.ToHexString(frame)}");

Log($"start, tiles {string.Join(",", tiles)}, port {PortFinder.Find() ?? "not found"}");
await link.RunAsync(stop.Token);
Log("stopped");
return 0;

static void Log(string message) =>
    Console.WriteLine($"{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)} {message}");

static int Usage(string error)
{
    Console.Error.WriteLine(error);
    Console.Error.WriteLine("usage: PanelProbe --find | [--tiles cpu,gpu,mem,disk,date,net,vol,bat] [--raw <tile>=<payload>]... [--trace]");
    return 2;
}
