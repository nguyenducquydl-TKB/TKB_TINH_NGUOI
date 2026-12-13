using Microsoft.Extensions.Hosting;

namespace Tkb.Web.Security;

// Optional user-private control file for the local Windows launcher. No HTTP
// endpoint, credentials or payload. The directory is accessible only to its owner.
public sealed class LocalStopSignal(IConfiguration config,IHostApplicationLifetime lifetime):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancellation)
    {
        string? signal=config["Lifetime:StopFile"];
        if(string.IsNullOrEmpty(signal))return;
        if(!Path.IsPathFullyQualified(signal))throw new InvalidOperationException("Local stop signal must use an absolute private path.");
        using var timer=new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        try{while(await timer.WaitForNextTickAsync(cancellation))if(File.Exists(signal)){lifetime.StopApplication();return;}}
        catch(OperationCanceledException)when(cancellation.IsCancellationRequested){}
    }
}
