using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
namespace Tkb.Web.Security;
public sealed partial class PlanWorkflow
{
    static async Task<T> Concurrent<T>(Func<Task<T>> work)
    {
        try{return await work();}
        catch(DbUpdateConcurrencyException){throw Conflict("CONCURRENT_WRITE","Dữ liệu đã đổi đồng thời. Đồng bộ lại; không áp dụng thêm lần nữa.");}
        catch(Npgsql.PostgresException e)when(e.SqlState is "40001" or "40P01" or "23505"){throw Conflict("CONCURRENT_WRITE","Có giao dịch đồng thời. Đồng bộ lại và kiểm tra mã yêu cầu cũ trước khi thử tiếp.");}
        catch(DbUpdateException e)when(e.InnerException is Npgsql.PostgresException {SqlState:"40001" or "40P01" or "23505"}){throw Conflict("CONCURRENT_WRITE","Có giao dịch đồng thời. Đồng bộ lại bằng cùng mã yêu cầu.");}
    }
    public Task<WorkflowView> Create(ClaimsPrincipal p,CreateWorkflow r)=>Concurrent(()=>CreateCore(p,r));
    void RequireEditingMode(){
        if(contest.SuggestionsOnly)throw Conflict("SUGGESTIONS_ONLY","Chế độ gợi ý dành cho việc điều chỉnh trong phần mềm xếp lịch của trường.");
    }
    public Task<WorkflowReceipt> Change(ClaimsPrincipal p,Guid id,string action,ChangeWorkflow r){
        RequireEditingMode();
        return Concurrent(()=>ChangeCore(p,id,action,r));
    }
    public Task<WorkflowView> Restore(ClaimsPrincipal p,Guid target,RestoreWorkflow r){RequireEditingMode();return Concurrent(()=>RestoreCore(p,target,r));}
    public Task<WorkflowReceipt> Export(ClaimsPrincipal p,Guid id,ExportWorkflow r){if(r.Kind!="REVIEW")RequireEditingMode();return Concurrent(()=>ExportCore(p,id,r));}
}
