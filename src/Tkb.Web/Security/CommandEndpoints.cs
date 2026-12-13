using Microsoft.AspNetCore.Antiforgery;
using Tkb.Data;
namespace Tkb.Web.Security;
public static class CommandEndpoints {
 public sealed record AnalyzeRequest(Guid DatasetId,string SourceText,int[] Weeks,bool UseAi);
 public sealed record ConfirmRequest(Guid CommandId,string Hash);
 public sealed record BatchRequest(Guid PrimaryCommandId,Guid[] CommandIds,string BudgetProfile="BACKGROUND",string SolverMode="HYBRID");
 public sealed record SearchRequest(Guid ConfirmedCommandId,string BudgetProfile="BACKGROUND",string SolverMode="HYBRID");
 static async Task<T> Body<T>(HttpContext h){if(h.Request.ContentLength>64*1024)throw new InvalidDataException("Lệnh vượt 64 KiB.");using var memory=new MemoryStream();var buffer=new byte[4096];int n;while((n=await h.Request.Body.ReadAsync(buffer,h.RequestAborted))>0){if(memory.Length+n>64*1024)throw new InvalidDataException("Lệnh vượt 64 KiB.");memory.Write(buffer,0,n);}try{var json=System.Text.Encoding.UTF8.GetString(memory.ToArray());if(typeof(T)==typeof(CommandSubmission))CommandSchema.ValidateSubmission(json);return DataJson.Read<T>(json);}catch(System.Text.Json.JsonException){throw new InvalidDataException("JSON sai schema lệnh.");}}
 public static void MapCommandContract(this WebApplication app){
  app.MapPost("/api/command-drafts/analyze",async(HttpContext h,IAntiforgery csrf,CommandService service)=>{await csrf.ValidateRequestAsync(h);var r=await Body<AnalyzeRequest>(h);return Results.Ok(await service.Analyze(h.User,r.DatasetId,r.SourceText,r.Weeks,r.UseAi,h.RequestAborted));});
  app.MapPost("/api/command-drafts/manual",async(HttpContext h,IAntiforgery csrf,CommandService service)=>{await csrf.ValidateRequestAsync(h);return Results.Ok(await service.Manual(h.User,await Body<CommandSubmission>(h)));});
  app.MapGet("/api/command-drafts/{id:guid}",async(Guid id,HttpContext h,CommandService service)=>Results.Ok(await service.LoadDraft(h.User,id)));
  app.MapPost("/api/command-drafts/confirm",async(HttpContext h,IAntiforgery csrf,CommandService service)=>{await csrf.ValidateRequestAsync(h);var r=await Body<ConfirmRequest>(h);return Results.Ok(await service.Confirm(h.User,r.CommandId,r.Hash));});
  app.MapGet("/api/confirmed-commands/{id:guid}",async(Guid id,HttpContext h,CommandService service)=>Results.Ok(await service.LoadConfirmed(h.User,id)));
  app.MapPost("/api/search/jobs",async(HttpContext h,IAntiforgery csrf,CommandSearch search)=>{await csrf.ValidateRequestAsync(h);var r=await Body<SearchRequest>(h);var accepted=await search.Enqueue(h.User,r.ConfirmedCommandId,r.BudgetProfile,solverMode:r.SolverMode);return Results.Accepted($"/api/jobs/{accepted.JobId}/progress",accepted);});
  app.MapPost("/api/search/feedback",async(HttpContext h,IAntiforgery csrf,CommandSearch search)=>{await csrf.ValidateRequestAsync(h);await search.Feedback(h.User,await Body<QualityFeedback>(h));return Results.Ok();});
  app.MapGet("/api/jobs/{id:guid}/feedback",async(Guid id,HttpContext h,CommandSearch search)=>Results.Ok(await search.FeedbackHistory(h.User,id)));
  app.MapPost("/api/search/batch",async(HttpContext h,IAntiforgery csrf,CommandSearch search)=>{await csrf.ValidateRequestAsync(h);var r=await Body<BatchRequest>(h);var accepted=await search.Enqueue(h.User,r.PrimaryCommandId,r.BudgetProfile,r.CommandIds,true,r.SolverMode);return Results.Accepted($"/api/jobs/{accepted.JobId}/progress",accepted);});
  app.MapPost("/api/search/expand",async(HttpContext h,IAntiforgery csrf,CommandSearch search)=>{await csrf.ValidateRequestAsync(h);var r=await Body<SearchRequest>(h);var accepted=await search.Enqueue(h.User,r.ConfirmedCommandId,"BACKGROUND",freshAttempt:true,solverMode:r.SolverMode);return Results.Accepted($"/api/jobs/{accepted.JobId}/progress",accepted);});
  app.MapGet("/api/jobs/{id:guid}/result",async(Guid id,HttpContext h,CommandSearch search)=>Results.Ok(await search.Result(h.User,id)));
  app.MapGet("/api/jobs/{id:guid}/plans/{planId}/validation",async(Guid id,string planId,HttpContext h,CommandSearch search)=>Results.Ok(await search.ValidatePlan(h.User,id,planId)));
  app.MapGet("/api/jobs/{id:guid}/plans/{planId}/official-gate",async(Guid id,string planId,HttpContext h,CommandSearch search)=>Results.Ok(await search.OfficialGate(h.User,id,planId)));
  // Closed server gates: these routes never mutate a timetable or emit an official file in RC6.
  app.MapPost("/api/jobs/{id:guid}/plans/{planId}/apply",async(Guid id,string planId,HttpContext h,IAntiforgery csrf,CommandSearch search)=>{await csrf.ValidateRequestAsync(h);return Results.Conflict(await search.OfficialGate(h.User,id,planId));});
  app.MapPost("/api/jobs/{id:guid}/plans/{planId}/export",async(Guid id,string planId,HttpContext h,IAntiforgery csrf,CommandSearch search)=>{await csrf.ValidateRequestAsync(h);return Results.Conflict(await search.OfficialGate(h.User,id,planId));});
  app.MapPost("/api/search",async(HttpContext h,IAntiforgery csrf,CommandSearch search)=>{await csrf.ValidateRequestAsync(h);var r=await Body<SearchRequest>(h);return Results.Ok(await search.Run(h.User,r.ConfirmedCommandId,h.RequestAborted));});
 }
}
