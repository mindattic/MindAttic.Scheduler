using MindAttic.Components.Electron.Host;
using MindAttic.Scheduler.Contract;
using MindAttic.Scheduler.Core;
using MindAttic.Scheduler.UiHost;

var builder = WebApplication.CreateBuilder(args);
builder.AddElectronHost(host =>
{
    // The discovery file joins the Scheduler's other files in %LOCALAPPDATA%\MindAttic\Scheduler.
    host.AppName = "Scheduler";
    host.SingleInstance = true;
});
builder.AddContract<IMindAtticSchedulerMethods, AppMethods>();
builder.Services.AddSingleton<IJobProvider>(_ => new LocalTaskSchedulerProvider());
builder.Services.AddSingleton<SerialDispatcher>();
builder.Services.AddSingleton<HostDialogs>();
builder.Services.AddSingleton<JobsModel>();
builder.Services.AddHostedService(services => services.GetRequiredService<JobsModel>());

var app = builder.Build();
app.MapElectronHost();
app.Run();
