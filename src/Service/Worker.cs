using AtomManScreen.Panel;
using AtomManScreen.Protocol;
using AtomManScreen.Sensors;

namespace AtomManScreen.Service;

public sealed class Worker(ILogger<Worker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Off the host's startup path: reader construction and the link's blocking serial
        // reads must not delay "service started".
        return Task.Factory.StartNew(() => Run(stoppingToken), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
    }

    private async Task Run(CancellationToken stop)
    {
        var path = ServiceConfig.DefaultPath;
        var config = ServiceConfig.Load(path, m => logger.LogWarning("Configuration: {Message}", m));

        var failed = false;
        Dictionary<Tile, ITileReader> readers;
        try
        {
            readers = ReaderFactory.CreateAll(config);
        }
        catch (Exception e)
        {
            logger.LogError(e, "A sensor reader could not be created");
            Fail();
            return;
        }

        try
        {
            logger.LogInformation("AtomMan Screen started. Tiles: {Tiles}. Configuration file: {Path} ({State})",
                string.Join(", ", config.Tiles), path, File.Exists(path) ? "present" : "absent, defaults");

            var link = new PanelLink(config.Tiles,
                tile => readers.TryGetValue(tile, out var r) ? r.Read() : null,
                OnLinkEvent);
            await link.RunAsync(stop).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            logger.LogError(e, "The panel link stopped unexpectedly");
            failed = true;
        }
        finally
        {
            ReaderFactory.DisposeAll(readers.Values);
            logger.LogInformation("AtomMan Screen stopped");
        }
        if (failed) Fail();
    }

    // A worker that has given up must not leave a service that says Running and sends
    // nothing. Ending the process without a clean stop is what the service manager counts
    // as a failure, and its recovery setting (scripts/install.ps1) starts it again.
    private static void Fail()
    {
        Thread.Sleep(250); // the console logger writes from a queue; let the error out
        Environment.Exit(1);
    }

    private void OnLinkEvent(LinkEvent e, string detail)
    {
        var level = e is LinkEvent.PortNotFound or LinkEvent.Lost ? LogLevel.Warning : LogLevel.Information;
        logger.Log(level, "Panel link {Event}: {Detail}", e, detail);
    }
}
