using Microsoft.AspNetCore.Antiforgery;
using Tkb.Data;
namespace Tkb.Web.Security;

public static class WorkflowEndpoints
{
    static async Task<T> Body<T>(HttpContext h){using var memory=new MemoryStream();var buffer=new byte[2048];int n;while((n=await h.Request.Body.ReadAsync(buffer,h.RequestAborted))>0){if(memory.Length+n>16*1024)throw new InvalidDataException("Yêu cầu vượt 16 KiB.");memory.Write(buffer,0,n);}try{return DataJson.Read<T>(System.Text.Encoding.UTF8.GetString(memory.ToArray()));}catch(System.Text.Json.JsonException){throw new InvalidDataException("JSON thao tác sai schema.");}}
    public static void MapPlanWorkflow(this WebApplication app)
    {
        var api=app.MapGroup("/api/workflow").RequireAuthorization();
        api.MapGet("/drafts",async(HttpContext h,PlanWorkflow service)=>Results.Ok(await service.List(h.User)));
        api.MapPost("/drafts",async(HttpContext h,IAntiforgery csrf,PlanWorkflow service)=>{await csrf.ValidateRequestAsync(h);return Results.Ok(await service.Create(h.User,await Body<CreateWorkflow>(h)));});
        api.MapGet("/drafts/{id:guid}",async(Guid id,HttpContext h,PlanWorkflow service)=>Results.Ok(await service.Get(h.User,id)));
        foreach(var action in new[]{"EXECUTE","UNDO","SUBMIT","APPROVE","RETURN","APPLY","RESET_GROUP","CANCEL"}){
            var captured=action;
            api.MapPost("/drafts/{id:guid}/"+action.ToLowerInvariant(),async(Guid id,HttpContext h,IAntiforgery csrf,PlanWorkflow service)=>{await csrf.ValidateRequestAsync(h);return Results.Ok(await service.Change(h.User,id,captured,await Body<ChangeWorkflow>(h)));});
        }
        api.MapPost("/drafts/{id:guid}/exports",async(Guid id,HttpContext h,IAntiforgery csrf,PlanWorkflow service)=>{await csrf.ValidateRequestAsync(h);return Results.Ok(await service.Export(h.User,id,await Body<ExportWorkflow>(h)));});
        api.MapGet("/drafts/{id:guid}/exports/{export:guid}",async(Guid id,Guid export,HttpContext h,PlanWorkflow service)=>{var file=await service.Download(h.User,id,export);h.Response.Headers.CacheControl="no-store, private";return Results.File(file.Bytes,"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",file.Name);});
        api.MapGet("/versions",async(HttpContext h,PlanWorkflow service)=>Results.Ok(await service.Versions(h.User)));
        api.MapPost("/versions/{id:guid}/restore",async(Guid id,HttpContext h,IAntiforgery csrf,PlanWorkflow service)=>{await csrf.ValidateRequestAsync(h);return Results.Ok(await service.Restore(h.User,id,await Body<RestoreWorkflow>(h)));});
    }
}
