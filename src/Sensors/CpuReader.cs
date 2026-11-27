using System.Diagnostics;
using AtomManScreen.Protocol;
using Microsoft.Win32;

namespace AtomManScreen.Sensors;

/// <summary>
/// CPU tile. Usage matches Task Manager (% Processor Utility); frequency is the nominal
/// frequency scaled by % Processor Performance. Temperatures have no driverless source here.
/// </summary>
public sealed class CpuReader : ITileReader, IDisposable
{
    private const string Category = "Processor Information";
    private const string Instance = "_Total";

    private readonly string _model;
    private PerformanceCounter? _utility;
    private PerformanceCounter? _nominalMhz;
    private PerformanceCounter? _performance;
    private long _nextReopen;

    public CpuReader()
    {
        _model = ReadModel();
        _utility = Open("% Processor Utility");
        _nominalMhz = Open("Processor Frequency");
        _performance = Open("% Processor Performance");
        // Counters need two samples; this is the first one.
        Next(_utility);
        Next(_nominalMhz);
        Next(_performance);
    }

    public Tile Tile => Tile.Cpu;

    public string? Read() => ReadValues() is { } r ? Payloads.Cpu(r) : null;

    public CpuReading? ReadValues()
    {
        try
        {
            // A counter's first sample is always 0, so the round that reopens one sends
            // nothing rather than a zero that looks like a reading.
            if (ReopenMissing()) return null;
            float? usage = Next(_utility);
            if (usage is null) return null;
            float? mhz = Next(_nominalMhz);
            float? perf = Next(_performance);
            long freq = mhz is { } m && perf is { } p ? ComputeFreqKhz(m, p) : 0;
            return new CpuReading(_model, null, Units.ClampPercent(usage.Value), freq, null);
        }
        catch
        {
            return null;
        }
    }

    internal static long ComputeFreqKhz(double nominalMhz, double performancePercent)
    {
        if (nominalMhz <= 0 || performancePercent <= 0) return 0;
        return (long)Math.Round(nominalMhz * performancePercent / 100.0 * 1000.0);
    }

    public void Dispose()
    {
        _utility?.Dispose();
        _nominalMhz?.Dispose();
        _performance?.Dispose();
        _utility = _nominalMhz = _performance = null;
    }

    // A counter that could not be opened (performance data is briefly unavailable now and
    // then) is tried again once a minute, so the tile does not stay empty until a restart.
    // Returns true when it opened one, having taken that counter's first sample.
    private bool ReopenMissing()
    {
        if (_utility is not null && _nominalMhz is not null && _performance is not null) return false;
        var now = Environment.TickCount64;
        if (now < _nextReopen) return false;
        _nextReopen = now + 60_000;
        var opened = false;
        if (_utility is null && (_utility = Open("% Processor Utility")) is not null) { Next(_utility); opened = true; }
        if (_nominalMhz is null && (_nominalMhz = Open("Processor Frequency")) is not null) { Next(_nominalMhz); opened = true; }
        if (_performance is null && (_performance = Open("% Processor Performance")) is not null) { Next(_performance); opened = true; }
        return opened;
    }

    private static PerformanceCounter? Open(string counter)
    {
        try { return new PerformanceCounter(Category, counter, Instance, readOnly: true); }
        catch { return null; }
    }

    private static float? Next(PerformanceCounter? c)
    {
        try { return c?.NextValue(); }
        catch { return null; }
    }

    private static string ReadModel()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (key?.GetValue("ProcessorNameString") is string s && s.Trim().Length > 0) return s.Trim();
        }
        catch { }
        return "CPU";
    }
}
