using Microsoft.AspNetCore.Antiforgery;
using Tkb.Data;
namespace Tkb.Web.Security;
public static class DataEndpoints {
 public sealed record AnalyzeBody(Guid DatasetId,string Text,int[] ConfirmedWeeks,bool UseAi);
 public sealed record ConfirmBody(Guid CommandId,long Revision,string Hash);
 static async Task<T> Body<T>(HttpContext h){if(h.Request.ContentLength>8192)throw new InvalidDataException("Yêu cầu vượt 8 KiB.");using var m=new MemoryStream();var buffer=new byte[1024];int n;while((n=await h.Request.Body.ReadAsync(buffer,h.RequestAborted))>0){if(m.Length+n>8192)throw new InvalidDataException("Yêu cầu vượt 8 KiB.");m.Write(buffer,0,n);}try{return DataJson.Read<T>(System.Text.Encoding.UTF8.GetString(m.ToArray()));}catch(System.Text.Json.JsonException){throw new InvalidDataException("JSON không khớp schema.");}}
 public static void MapDataCommands(this WebApplication app){
  app.MapGet("/api/datasets/{id:guid}/package",async(Guid id,HttpContext h,DataPipeline p)=>Results.File(await p.Package(h.User,id),"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet","TKB-goi-du-lieu-khong-phai-ban-chinh-thuc.xlsx"));
  app.MapGet("/api/datasets/{id:guid}/canonical",async(Guid id,HttpContext h,DataPipeline p)=>Results.Ok(await p.Canonical(h.User,id)));
  app.MapGet("/api/datasets/{id:guid}",async(Guid id,HttpContext h,DataPipeline p)=>Results.Ok(await p.Load(h.User,id)));
  app.MapGet("/api/datasets/{id:guid}/original",async(Guid id,HttpContext h,DataPipeline p)=>Results.File(await p.Original(h.User,id),"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet","TKB-goc.xlsx"));
  app.MapPost("/api/commands/analyze",async(HttpContext h,CommandService p,IAntiforgery csrf)=>{await csrf.ValidateRequestAsync(h);var b=await Body<AnalyzeBody>(h);return Results.Ok(await p.Analyze(h.User,b.DatasetId,b.Text,b.ConfirmedWeeks,b.UseAi,h.RequestAborted));});
  app.MapPost("/api/commands/confirm",async(HttpContext h,CommandService p,IAntiforgery csrf)=>{await csrf.ValidateRequestAsync(h);var b=await Body<ConfirmBody>(h);return Results.Ok(await p.Confirm(h.User,b.CommandId,b.Hash));});
 }
}
