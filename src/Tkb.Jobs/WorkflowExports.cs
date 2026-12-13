using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Tkb.Data;
using Tkb.Engine;
using Tkb.Security;
namespace Tkb.Web.Security;

public sealed record ExportWorkflow(Guid RequestId,long ExpectedRevision,string Kind);
public sealed record WorkflowFile(string Name,byte[] Bytes);
public sealed partial class PlanWorkflow
{
    string ExportPath(Guid tenant,Guid id)
    {
        var root=configuration["Storage:PrivateRoot"]??throw new AccessDeniedException("Chưa cấu hình kho tệp riêng.");if(!Path.IsPathFullyQualified(root))throw new AccessDeniedException();
        var folder=Path.Combine(root,tenant.ToString("N"),"workflow-exports");Directory.CreateDirectory(folder);
        for(var d=new DirectoryInfo(folder);d!=null;d=d.Parent)if(d.LinkTarget!=null)throw new AccessDeniedException();
        var file=Path.Combine(folder,id.ToString("N")+".xlsx");if(File.Exists(file)&&new FileInfo(file).LinkTarget!=null)throw new AccessDeniedException();return file;
    }
    async Task<WorkflowReceipt> ExportCore(ClaimsPrincipal p,Guid id,ExportWorkflow request)
    {
        if(request.Kind is not("REVIEW" or "OFFICIAL")||request.RequestId==Guid.Empty)throw new InvalidDataException("Loại xuất hoặc mã yêu cầu không hợp lệ.");
        var g=await resources.Require(p,Feature.ExportPlans);await schools.Load(p,Feature.ExportPlans);
        await using var db=await factory.CreateDbContextAsync();await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var live=await access.RequireInTransaction(db,p,Permission.ReadPlans);if(!SameGrant(g,live))throw new AccessDeniedException();
        var row=await db.WorkflowDrafts.SingleOrDefaultAsync(d=>d.Id==id&&d.TenantId==g.TenantId)??throw new AccessDeniedException();if(!CanRead(row,g))throw new AccessDeniedException();
        var payload=DataJson.Hash(DataJson.Write(request));var previous=await Repeated(db,row,g,request.RequestId,payload);if(previous!=null){await tx.CommitAsync();return previous;}
        if(row.Revision!=request.ExpectedRevision)throw Conflict("DRAFT_VERSION_CONFLICT","Bản nháp đã đổi; đồng bộ trước khi xuất.");
        if(row.State=="CANCELLED")throw Conflict("DRAFT_CANCELLED","Bản nháp đã hủy; không xuất thành phương án còn hiệu lực.");
        var e=Decode(row);var report=Verify(e);var history=await History(db,row);var current=await db.DataVersions.AsNoTracking().SingleAsync(d=>d.TenantId==g.TenantId);
        if(row.State!="APPLIED"&&(await LiveReasons(db,row,e)).Length>0)throw Conflict("STALE_DRAFT","Bản nháp đã hết hiệu lực. Không tạo tệp từ kết quả cũ.");
        if(request.Kind=="OFFICIAL"&&(row.State!="APPLIED"||OfficialReasons(e).Length>0||!await ApprovalLive(db,row,report)||!await AppliedCurrent(db,row,e)))throw Conflict("OFFICIAL_GATE_CLOSED","Chỉ xuất chính thức phiên bản đang dùng, đã áp dụng, có duyệt và cổng vận hành còn hiệu lực.");
        if(request.Kind=="REVIEW"&&row.State=="APPLIED")throw Conflict("PROPOSAL_ALREADY_APPLIED","Bản đề xuất chỉ xuất trước khi áp dụng. Chọn Xuất chính thức cho phiên bản đang dùng.");
        var file=new WorkflowExport{TenantId=g.TenantId,DraftId=row.Id,ActorId=g.UserId,Kind=request.Kind,DraftRevision=row.Revision,DataRevision=current.Revision,AppliedVersionId=row.AppliedVersionId};
        file.At=StoredTime(file.At);
        var schoolName=(await db.Tenants.SingleAsync(t=>t.Id==g.TenantId)).Name;var actorName=(await db.Users.SingleAsync(u=>u.Id==g.UserId)).Name;
        var baseVersion=await db.TimetableVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.Id==row.BaseActiveVersionId&&v.TenantId==g.TenantId);
        var targetVersion=await db.TimetableVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.Id==row.AppliedVersionId&&v.TenantId==g.TenantId);
        var projection=Projection(row,e,history,file,schoolName,actorName,baseVersion?.Number,targetVersion?.Number,await ApprovalLive(db,row,report));
        var bytes=WorkflowWorkbook.Write(projection);var first=WorkbookValidator.Check(bytes,Context(e),projection.Expectation!,false);
        if(!first.Valid)throw new InvalidDataException("Đọc/phát lại workbook chưa đạt: "+string.Join("; ",first.Checks.Where(c=>!c.Passed).Select(c=>c.Code+": "+c.Error)));
        projection=projection with{Sheets=projection.Sheets.Select(s=>s.Name=="KIEM_DINH"?Sheet("KIEM_DINH",WorkbookColumns.Checks,WorkbookValidator.CheckRows(first.Checks,first.Binding!).Select(r=>TextRow(r.Cast<object?>().ToArray()))):s).ToArray()};
        bytes=WorkflowWorkbook.Write(projection);CheckWorkbook(bytes,projection,e);
        file.FileHash=DataJson.Hash(bytes);file.FileName=$"TKB_{(e.Demo?"DEMO_":"")}{request.Kind}_{file.Id:N}.xlsx";file.ProjectionProtected=Protector(g.TenantId,row.Id).Protect(DataJson.Write(projection));
        var path=ExportPath(g.TenantId,file.Id);await using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){await stream.WriteAsync(bytes);await stream.FlushAsync();}
        if((await schools.Snapshot(g.TenantId)).Hash!=e.Input.School.Hash)throw Conflict("POLICY_CHANGED","Cấu hình đổi khi xuất. Không phát hành tệp.");
        await access.RequireInTransaction(db,p,Permission.ReadPlans);db.WorkflowExports.Add(file);var before=row.Revision;row.Revision++;await Append(db,row,g,"EXPORT_"+request.Kind,null,before,row.Cursor,row.State,"Mã xuất "+file.Id+"; SHA256 "+file.FileHash);
        var receipt=Receipt(row,file.Id);Remember(db,row,g,request.RequestId,payload,receipt);await db.SaveChangesAsync();await tx.CommitAsync();return receipt;
    }
    public async Task<WorkflowFile> Download(ClaimsPrincipal p,Guid draftId,Guid exportId)
    {
        var g=await resources.Require(p,Feature.ExportPlans);await schools.Load(p,Feature.ExportPlans);
        await using var db=await factory.CreateDbContextAsync();
        var row=await db.WorkflowDrafts.AsNoTracking().SingleOrDefaultAsync(d=>d.Id==draftId&&d.TenantId==g.TenantId)??throw new AccessDeniedException();if(!CanRead(row,g))throw new AccessDeniedException();
        var file=await db.WorkflowExports.AsNoTracking().SingleOrDefaultAsync(f=>f.Id==exportId&&f.DraftId==row.Id&&f.TenantId==g.TenantId)??throw new AccessDeniedException();
        var e=Decode(row);var report=Verify(e);await History(db,row);
        async Task Gate(){
            var current=await db.DataVersions.AsNoTracking().SingleAsync(v=>v.TenantId==g.TenantId);
            if(current.Revision!=file.DataRevision||(await schools.Snapshot(g.TenantId)).Hash!=e.Input.School.Hash)throw Conflict("EXPORT_STALE","Dữ liệu/cấu hình đã đổi sau khi xuất. Phải tạo bản xuất mới.");
            if(file.Kind=="OFFICIAL"&&(OfficialReasons(e).Length>0||!await ApprovalLive(db,row,report)||!await AppliedCurrent(db,row,e)))throw Conflict("OFFICIAL_GATE_CLOSED","Quyền duyệt hoặc phiên bản chính thức không còn hiệu lực.");
            await resources.Require(p,Feature.ExportPlans);
        }
        await Gate();var path=ExportPath(g.TenantId,file.Id);if(!File.Exists(path)||new FileInfo(path).Length>8*1024*1024)throw new InvalidDataException("Thiếu tệp hoặc vượt kích thước.");
        var bytes=await File.ReadAllBytesAsync(path);if(DataJson.Hash(bytes)!=file.FileHash)throw new InvalidDataException("Hash tệp xuất không khớp.");
        var projection=DataJson.Read<WorkbookProjection>(Protector(g.TenantId,row.Id).Unprotect(file.ProjectionProtected));if(projection.ExportId!=file.Id||projection.TenantId!=g.TenantId||projection.DraftId!=row.Id||projection.Kind!=file.Kind)throw new InvalidDataException("Ngữ cảnh xuất không khớp.");
        if(projection.Schema!="tkb.workbook.v2"||projection.Expectation==null)throw Conflict("EXPORT_SCHEMA_OBSOLETE","Tệp theo cấu trúc cũ được giữ làm lịch sử. Tạo bản xuất mới để đọc và kiểm định theo cấu trúc hiện hành.");
        CheckWorkbook(bytes,projection,e);await Gate();return new(file.FileName,bytes);
    }
}
