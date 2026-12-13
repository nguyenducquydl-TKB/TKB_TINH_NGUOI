using System.Net;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Tkb.Web.Components;
using Tkb.Web.Security;
using Tkb.Security;
if(args.Contains("--solve-job")){Environment.ExitCode=await SearchChild.MainPipe();return;}
var builder=WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();builder.Logging.AddSimpleConsole();
builder.Services.AddHostedService<LocalStopSignal>();
builder.Services.Configure<HostOptions>(o=>o.ShutdownTimeout=TimeSpan.FromSeconds(45));
// Read-only localhost check, no schema mutation or secret output.
if(args.Contains("--check-localhost")){
 try{await using var db=SchoolDatabase.Open(builder.Configuration);if(!await db.Database.CanConnectAsync())throw new InvalidOperationException();Console.WriteLine("DATABASE_OK "+db.Database.ProviderName);}
 catch(Npgsql.PostgresException e){Console.Error.WriteLine(e.SqlState switch{"28P01"=>"DB-PASSWORD: Kiem tra tai khoan/mat khau PostgreSQL trong local.settings.json. Khong gui secret.","3D000"=>"DB-MISSING: Database chua ton tai. Tao database rieng; khong xoa DB cu.",_=>"DB-ACCESS: PostgreSQL tu choi. SQLSTATE "+e.SqlState});Environment.ExitCode=1;}
 catch{Console.Error.WriteLine("DB-CONNECT: Kiem tra dich vu, host, cong PostgreSQL va cau hinh JSON.");Environment.ExitCode=1;}return;
}
// Operator-only bootstrap requires an existing verified Google identity.
if(args.Contains("--init-db")||args.Contains("--bootstrap-super")||args.Contains("--bootstrap-owner")){
 await using var db=SchoolDatabase.Open(builder.Configuration);
 if(args.Contains("--init-db")){await db.Database.EnsureCreatedAsync();if(db.Database.IsSqlite()){
 await using var schemaTx=await db.Database.BeginTransactionAsync();
 if(!await db.Database.SqlQueryRaw<int>("""SELECT COUNT(*) AS "Value" FROM pragma_table_info('SearchJobs') WHERE name='DeadlineUtcTicks'""").AnyAsync(v=>v>0))
   await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "SearchJobs" ADD COLUMN "DeadlineUtcTicks" INTEGER NOT NULL DEFAULT 0""");
 await schemaTx.CommitAsync();
 }
 if(db.Database.IsNpgsql())await db.Database.ExecuteSqlRawAsync("""
ALTER TABLE "SearchJobs" ADD COLUMN IF NOT EXISTS "DeadlineUtcTicks" bigint NOT NULL DEFAULT 0;
-- Additive and idempotent. Does not alter schedules, wishes or existing memberships.
CREATE TABLE IF NOT EXISTS "EmailAccesses" (
 "Email" varchar(1000) NOT NULL,
 "TenantId" uuid NOT NULL REFERENCES "Tenants"("Id") ON DELETE RESTRICT,
 "UserId" uuid NULL,
 "Enabled" boolean NOT NULL,
 "Revision" bigint NOT NULL,
 PRIMARY KEY ("Email", "TenantId")
);
""");Console.WriteLine("Initial schema ready. For upgrades use reviewed migrations, never EnsureDeleted.");return;}
 Guid id;
 if(args.Contains("--bootstrap-owner")){
  var email=builder.Configuration["Bootstrap:OwnerEmail"]??throw new InvalidOperationException("Configure Bootstrap:OwnerEmail.");
  var matches=await db.Users.Where(u=>u.Email.ToLower()==email.ToLower()).ToListAsync();
  if(matches.Count!=1)throw new InvalidOperationException("Owner must sign in with Google first; exactly one matching identity is required.");
  id=matches[0].Id;
 }else{
  var index=Array.IndexOf(args,"--bootstrap-super");if(index+1>=args.Length||!Guid.TryParse(args[index+1],out id))throw new InvalidOperationException("Usage: --bootstrap-super <verified-existing-user-uuid>");
 }
 await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
 if(await db.Users.AnyAsync(u=>u.IsSuperAdmin))throw new InvalidOperationException("Bootstrap already completed. No web endpoint can repeat bootstrap.");
 var user=await db.Users.SingleAsync(u=>u.Id==id);if(user.Locked||!user.EmailVerified)throw new InvalidOperationException("Require an unlocked, verified Google identity; verify issuer/subject operationally first.");
 BootstrapIdentity.Require(user,builder.Configuration["Bootstrap:OwnerEmail"]);
 user.IsSuperAdmin=true;db.AuditLogs.Add(new(){ActorId=id,Action="BOOTSTRAP_SUPER_ADMIN",Target=id.ToString(),Before="false",After="true",Reason="Operator command on secured host"});await db.SaveChangesAsync();await tx.CommitAsync();Console.WriteLine("Bootstrap recorded. No Google credentials printed.");return;
}
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.AddTkbSecurity();

builder.Services.Configure<ForwardedHeadersOptions>(o=>{o.ForwardedHeaders=ForwardedHeaders.XForwardedFor|ForwardedHeaders.XForwardedProto;o.ForwardLimit=1;o.KnownProxies.Add(IPAddress.Loopback);});
builder.Logging.AddFilter("Microsoft.AspNetCore.Authentication",LogLevel.None);
builder.Logging.AddFilter("Microsoft.IdentityModel",LogLevel.None);
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics",LogLevel.Warning);
var app=builder.Build();app.UseForwardedHeaders();
app.Use(async(h,next)=>{
 var origin=new Uri(app.Configuration["Auth:PublicOrigin"]!);
 if(!string.Equals(h.Request.Host.Value,origin.Authority,StringComparison.OrdinalIgnoreCase)){h.Response.StatusCode=400;return;}
 h.Response.Headers.CacheControl="no-store";h.Response.Headers["X-Content-Type-Options"]="nosniff";h.Response.Headers["Referrer-Policy"]="no-referrer";h.Response.Headers["Content-Security-Policy"]="frame-ancestors 'none'; object-src 'none'; base-uri 'self'";
 try{await next();}
 catch(AntiforgeryValidationException){h.Response.StatusCode=400;await h.Response.WriteAsync("Yêu cầu không hợp lệ. Tải lại trang.");}
 catch(Tkb.Engine.EngineInputException e){h.Response.StatusCode=422;await h.Response.WriteAsJsonAsync(new {issues=e.Issues});}
 catch(WorkflowConflict e){h.Response.StatusCode=409;await h.Response.WriteAsJsonAsync(new{code=e.Code,message=e.Message});}
 catch(InvalidDataException e){h.Response.StatusCode=400;await h.Response.WriteAsync(e.Message);}
 catch(AccessDeniedException e){h.Response.StatusCode=403;h.Response.ContentType="text/plain; charset=utf-8";await h.Response.WriteAsync(e.Message);}
 catch(Exception e)when(e is FormatException or ArgumentException or DbUpdateConcurrencyException){h.Response.StatusCode=409;await h.Response.WriteAsync("Dữ liệu không hợp lệ hoặc đã thay đổi. Tải lại trang.");}
 catch(Exception e) when(!h.Response.HasStarted){
  app.Logger.LogError("Yêu cầu thất bại. Loại lỗi {ErrorType}, mã {TraceId}.",e.GetType().Name,h.TraceIdentifier);
  h.Response.StatusCode=503;
  await h.Response.WriteAsync($"Dịch vụ tạm thời không sẵn sàng. Tải lại trang hoặc cung cấp mã {h.TraceIdentifier} cho quản trị viên.");
 }
});
if(!app.Environment.IsDevelopment())app.UseHsts();app.UseHttpsRedirection();app.UseAuthentication();app.UseAuthorization();app.UseAntiforgery();
app.MapStaticAssets().AllowAnonymous();app.MapTkbAuth();app.MapTenantResources();app.MapDataCommands();app.MapCommandContract();app.MapPlanWorkflow();app.MapTkbHealth();

app.Use(async(h,next)=>{if(h.Request.Path.StartsWithSegments("/design-demo")){h.Response.StatusCode=404;return;}await next();});
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();app.Run();
public partial class Program { }
