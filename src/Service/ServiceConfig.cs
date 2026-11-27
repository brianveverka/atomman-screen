using System.Text.Json;
using AtomManScreen.Protocol;

namespace AtomManScreen.Service;

/// <summary>
/// The service's whole configuration: the optional file <c>atomman-screen.json</c> beside the
/// executable. Comments and trailing commas are allowed in it. Settings (all optional):
/// <c>tiles</c> (array of cpu, gpu, mem, disk, date, net, vol; default all seven in that
/// order), <c>disk</c> (a drive letter; default the system drive), <c>networkAdapter</c> (an
/// adapter name; default automatic). A setting that is wrong falls back to its default and
/// produces one warning; nothing here throws.
/// </summary>
public sealed class ServiceConfig
{
    public const string FileName = "atomman-screen.json";

    public static readonly IReadOnlyList<Tile> DefaultTiles =
        [Tile.Cpu, Tile.Gpu, Tile.Memory, Tile.Disk, Tile.Date, Tile.Network, Tile.Volume];

    private static readonly Dictionary<string, Tile> TileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cpu"] = Tile.Cpu,
        ["gpu"] = Tile.Gpu,
        ["mem"] = Tile.Memory,
        ["disk"] = Tile.Disk,
        ["date"] = Tile.Date,
        ["net"] = Tile.Network,
        ["vol"] = Tile.Volume,
    };

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public IReadOnlyList<Tile> Tiles { get; private init; } = DefaultTiles;

    /// <summary>Upper-case drive letter, or null for the system drive.</summary>
    public char? DiskLetter { get; private init; }

    /// <summary>Adapter name, or null for automatic.</summary>
    public string? NetworkAdapter { get; private init; }

    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, FileName);

    /// <summary>Reads the file; a missing file gives the defaults without a warning.</summary>
    public static ServiceConfig Load(string path, Action<string> warn)
    {
        string text;
        try
        {
            if (!File.Exists(path)) return new ServiceConfig();
            text = File.ReadAllText(path);
        }
        catch (Exception e)
        {
            warn($"{path} could not be read ({e.Message}); using defaults");
            return new ServiceConfig();
        }
        return Parse(text, warn);
    }

    public static ServiceConfig Parse(string json, Action<string> warn)
    {
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(json, ReadOptions);
            root = doc.RootElement.Clone();
        }
        catch (JsonException e)
        {
            warn($"{FileName} is not valid JSON ({e.Message}); using defaults");
            return new ServiceConfig();
        }
        if (root.ValueKind != JsonValueKind.Object)
        {
            warn($"{FileName} must hold a JSON object; using defaults");
            return new ServiceConfig();
        }

        IReadOnlyList<Tile> tiles = DefaultTiles;
        char? disk = null;
        string? adapter = null;

        foreach (var p in root.EnumerateObject())
        {
            if (p.Name.Equals("tiles", StringComparison.OrdinalIgnoreCase))
                tiles = ParseTiles(p.Value, warn);
            else if (p.Name.Equals("disk", StringComparison.OrdinalIgnoreCase))
                disk = ParseDisk(p.Value, warn);
            else if (p.Name.Equals("networkAdapter", StringComparison.OrdinalIgnoreCase))
                adapter = ParseAdapter(p.Value, warn);
            else
                warn($"unknown setting \"{p.Name}\" ignored");
        }
        return new ServiceConfig { Tiles = tiles, DiskLetter = disk, NetworkAdapter = adapter };
    }

    private static IReadOnlyList<Tile> ParseTiles(JsonElement e, Action<string> warn)
    {
        if (e.ValueKind != JsonValueKind.Array)
        {
            warn("\"tiles\" must be an array of tile names; using all tiles");
            return DefaultTiles;
        }
        var result = new List<Tile>();
        var bad = new List<string>();
        foreach (var item in e.EnumerateArray())
        {
            var name = item.ValueKind == JsonValueKind.String ? item.GetString()?.Trim() : null;
            if (name is not null && TileNames.TryGetValue(name, out var tile))
            {
                if (!result.Contains(tile)) result.Add(tile);
            }
            else
            {
                bad.Add(name ?? item.ToString());
            }
        }
        if (bad.Count > 0)
        {
            warn($"\"tiles\" has unknown names ({string.Join(", ", bad)}); valid are cpu, gpu, mem, disk, date, net, vol; using all tiles");
            return DefaultTiles;
        }
        if (result.Count == 0)
        {
            warn("\"tiles\" is empty; using all tiles");
            return DefaultTiles;
        }
        return result;
    }

    private static char? ParseDisk(JsonElement e, Action<string> warn)
    {
        if (e.ValueKind == JsonValueKind.Null) return null;
        var s = e.ValueKind == JsonValueKind.String ? e.GetString()?.Trim() : null;
        if (s is not null && s.Length > 0 && s.Length <= 3 && char.IsAsciiLetter(s[0])
            && (s.Length == 1 || s[1] == ':') && (s.Length < 3 || s[2] == '\\' || s[2] == '/'))
            return char.ToUpperInvariant(s[0]);
        warn("\"disk\" must be a drive letter such as \"D\"; using the system drive");
        return null;
    }

    private static string? ParseAdapter(JsonElement e, Action<string> warn)
    {
        if (e.ValueKind == JsonValueKind.Null) return null;
        if (e.ValueKind != JsonValueKind.String)
        {
            warn("\"networkAdapter\" must be a name; using automatic selection");
            return null;
        }
        var s = e.GetString()?.Trim();
        return string.IsNullOrEmpty(s) ? null : s;
    }
}
