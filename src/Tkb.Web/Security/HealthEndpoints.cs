using Microsoft.EntityFrameworkCore;
using Tkb.Security;
namespace Tkb.Web.Security;
public static class HealthEndpoints
{
    public static void MapTkbHealth(this WebApplication app)
    {
        app.MapGet("/health/live",()=>Results.Json(new{status="alive"})).AllowAnonymous();
        app.MapGet("/api/health/ready",async(IDbContextFactory<SecurityDb> factory,CancellationToken ct)=>{
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(3));
            try{await using var db=await factory.CreateDbContextAsync(deadline.Token);if(await db.Database.CanConnectAsync(deadline.Token))return Results.Json(new{status="database-connected",scope="database-only"});}
            catch(Exception){ /* No exception/connection-string in public response. */ }
            return Results.Json(new{status="unavailable"},statusCode:503);
        }).RequireAuthorization();
    }
}
