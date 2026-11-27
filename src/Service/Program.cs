using AtomManScreen.Service;
using Microsoft.Extensions.Hosting.WindowsServices;

const string ServiceName = "AtomManScreen";

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(o => o.ServiceName = ServiceName);
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(5));

ServiceLogging.Configure(builder.Logging, ServiceName, WindowsServiceHelpers.IsWindowsService());

builder.Services.AddHostedService<Worker>();

builder.Build().Run();
