using AtomManScreen.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AtomManScreen.Tests.Service;

/// <summary>
/// As a service the only sink is the event log, so a logger's IsEnabled is that sink's rule.
/// Nothing is written: the tests only ask.
/// </summary>
public class ServiceLoggingTests
{
    // An unregistered source name, so nothing here could reach a real log.
    private static ILoggerFactory AsService()
    {
        var builder = Host.CreateApplicationBuilder();
        ServiceLogging.Configure(builder.Logging, "AtomManScreenTests", asService: true);
        return builder.Services.BuildServiceProvider().GetRequiredService<ILoggerFactory>();
    }

    [Fact]
    public void TheWorkersStartStopAndLinkEventsReachTheEventLog()
    {
        using var factory = AsService();
        Assert.True(factory.CreateLogger<Worker>().IsEnabled(LogLevel.Information));
        // Any part of the program, not only the service host's namespace.
        Assert.True(factory.CreateLogger("AtomManScreen.Panel.PanelLink").IsEnabled(LogLevel.Information));
    }

    [Fact]
    public void TheHostsOwnInformationDoesNot()
    {
        using var factory = AsService();
        var host = factory.CreateLogger("Microsoft.Hosting.Lifetime");
        Assert.False(host.IsEnabled(LogLevel.Information));
        Assert.True(host.IsEnabled(LogLevel.Warning));
    }
}
