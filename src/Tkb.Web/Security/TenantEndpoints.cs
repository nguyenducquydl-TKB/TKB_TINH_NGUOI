using Microsoft.AspNetCore.Antiforgery;
using Tkb.Security;
namespace Tkb.Web.Security;
public static class TenantEndpoints {
 public static void MapTenantResources(this WebApplication app){
  app.MapGet("/api/contest",(ContestOptions o)=>Results.Ok(new {o.Plan,o.ExpiresAt,o.DataIntegrationReviewed,o.Features,MaxUploadBytes=ContestOptions.MaxUploadBytes,MaxSearchSeconds=ContestOptions.MaxSearchSeconds,MaxSearchNodes=ContestOptions.MaxSearchNodes,MaxJobsPerDay=ContestOptions.MaxJobsPerDay,MaxConcurrentJobsPerTenant=1,MaxGlobalWorkerJobs=1,MaxQueuedSeconds=120,MaxSnapshotLessons=4000,MaxSnapshotClasses=160,MaxSnapshotTeachers=400,QuotaTimezone="UTC",OfficialExport=false}));
  app.MapGet("/api/schedules/{id:guid}",async(Guid id,HttpContext h,TenantResources r)=>Results.Ok(await r.Read(h.User,id,ResourceKind.Schedule)));
  app.MapGet("/api/wishes/{id:guid}",async(Guid id,HttpContext h,TenantResources r)=>Results.Ok(await r.Read(h.User,id,ResourceKind.Wish)));
  app.MapGet("/api/wishes/{id:guid}/private-reason",async(Guid id,HttpContext h,TenantResources r)=>Results.Ok(new{Reason=await r.PrivateReason(h.User,id)}));
  app.MapGet("/api/jobs/{id:guid}/progress",async(Guid id,HttpContext h,CommandSearch r)=>Results.Ok(await r.Progress(h.User,id)));
  app.MapPost("/api/jobs/{id:guid}/stop",async(Guid id,HttpContext h,CommandSearch r,IAntiforgery csrf)=>{await csrf.ValidateRequestAsync(h);await r.Stop(h.User,id);return Results.NoContent();});
  app.MapGet("/api/files/{id:guid}/download",async(Guid id,HttpContext h,TenantResources r,IConfiguration config)=>{
   await r.Read(h.User,id,ResourceKind.ReviewExcel);var grant=await r.Require(h.User,Feature.DownloadReview);
   // Neither directory nor file name is accepted from the client. Private root is never mapped as static assets.
   var root=config["Storage:PrivateRoot"]??throw new AccessDeniedException("Kho riêng chưa được cấu hình.");
   if(!Path.IsPathFullyQualified(root))throw new AccessDeniedException();
   var directory=Path.Combine(root,grant.TenantId.ToString("N"));var path=Path.Combine(directory,id.ToString("N")+".xlsx");
   if(!File.Exists(path))return Results.NotFound();
   foreach(var part in new[]{root,directory,path})if((File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0)throw new AccessDeniedException();
   var info=new FileInfo(path);if(info.Length>ContestOptions.MaxUploadBytes)throw new AccessDeniedException();
   var bytes=await File.ReadAllBytesAsync(path,h.RequestAborted);await r.Read(h.User,id,ResourceKind.ReviewExcel);
   return Results.File(bytes,"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet","TKB-ban-ra-soat.xlsx",enableRangeProcessing:false);
  });
 }
}
