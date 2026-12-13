using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tkb.Web.Security;
if(args.Contains("--solve-job")){Environment.ExitCode=await SearchChild.MainPipe();return;}
var builder=Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();builder.Logging.AddSimpleConsole();
builder.Services.Configure<HostOptions>(o=>o.ShutdownTimeout=TimeSpan.FromSeconds(45));
builder.Services.AddHostedService<LocalStopSignal>();
builder.Services.AddWorkerStorage(builder.Configuration);
await builder.Build().RunAsync();
