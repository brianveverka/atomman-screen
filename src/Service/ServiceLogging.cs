using Microsoft.Extensions.Logging.EventLog;

namespace AtomManScreen.Service;

/// <summary>The service's logging: one sink, and only this program's own events at Information.</summary>
public static class ServiceLogging
{
    // One sink only: the event log as a service, the console otherwise. If the source is not
    // registered the provider fails quietly and the service runs on.
    public static void Configure(ILoggingBuilder logging, string sourceName, bool asService)
    {
        logging.ClearProviders();
        logging.SetMinimumLevel(LogLevel.Information);
        logging.AddFilter("Microsoft", LogLevel.Warning);
        if (asService)
        {
            logging.AddEventLog(new EventLogSettings { SourceName = sourceName, LogName = "Application" });
            // The host's defaults give the event log provider its own rule, warnings and above,
            // which outranks the minimum level. Without this the start, stop and link events
            // are dropped. The rule covers every AtomManScreen.* category, and takes that root
            // from the worker's namespace so a rename cannot leave it behind.
            logging.AddFilter<EventLogLoggerProvider>(typeof(Worker).Namespace!.Split('.')[0], LogLevel.Information);
        }
        else
        {
            logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; });
        }
    }
}
