using System.Data;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Tkb.Data;
using Tkb.Engine;
using Tkb.Security;
namespace Tkb.Web.Security;

public sealed partial class PlanWorkflow
{
    // Restore is a new proposal, never an in-place rewind. Current confirmed requirements remain in force.
    async Task<WorkflowView> RestoreCore(ClaimsPrincipal p,Guid targetId,RestoreWorkflow request)
    {
        Note(request.Reason);if(request.RequestId==Guid.Empty)throw new InvalidDataException("Thiếu mã yêu cầu.");
        var g=await resources.Require(p,Feature.EditPlans);var school=await schools.Load(p,Feature.EditPlans);
        await using var db=await factory.CreateDbContextAsync();await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var live=await access.RequireInTransaction(db,p,Permission.SubmitPlan);if(!SameGrant(g,live))throw new AccessDeniedException();
        string payload=DataJson.Hash(DataJson.Write(new{TargetId=targetId,Request=request}));
        var old=await db.WorkflowDrafts.AsNoTracking().SingleOrDefaultAsync(d=>d.TenantId==g.TenantId&&d.OwnerId==g.UserId&&d.CreateRequestId==request.RequestId);
        if(old!=null){if(old.CreatePayloadHash!=payload)throw Conflict("IDEMPOTENCY_CONFLICT","Mã yêu cầu đã dùng cho nội dung khác.");await tx.CommitAsync();return await Get(p,old.Id);}
        var target=await db.TimetableVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.Id==targetId&&v.TenantId==g.TenantId)??throw new AccessDeniedException();
        var head=await db.TimetableHeads.SingleAsync(h=>h.TenantId==g.TenantId);var dv=await db.DataVersions.SingleAsync(v=>v.TenantId==g.TenantId);
        if(head.Revision!=request.ExpectedHeadRevision||dv.Revision!=request.ExpectedDataRevision||head.CurrentVersionId==null||head.CurrentVersionId==targetId)throw Conflict("RESTORE_BASE_CONFLICT","Lịch hiện hành đã đổi hoặc đã là phiên bản được chọn. Đồng bộ lại.");
        var current=await db.TimetableVersions.AsNoTracking().SingleAsync(v=>v.Id==head.CurrentVersionId&&v.TenantId==g.TenantId);
        var currentDraft=await db.WorkflowDrafts.AsNoTracking().SingleAsync(d=>d.Id==current.DraftId&&d.TenantId==g.TenantId);var accepted=Decode(currentDraft);Verify(accepted);
        if(!await AppliedCurrent(db,currentDraft,accepted)||!await ApprovalLive(db,currentDraft,accepted.Validation))throw Conflict("RESTORE_STALE","Phiên bản đang dùng hoặc quyền duyệt đã thay đổi.");
        var source=await db.Datasets.AsNoTracking().SingleAsync(d=>d.Id==dv.ActiveDatasetId&&d.TenantId==g.TenantId);
        var targetData=await db.Datasets.AsNoTracking().SingleAsync(d=>d.Id==target.DatasetId&&d.TenantId==g.TenantId);
        var data=DataJson.Read<NormalizedData>(source.Json);var desired=DataJson.Read<NormalizedData>(targetData.Json);
        if(SnapshotIntegrity.Check(data).Length>0||SnapshotIntegrity.Check(desired).Length>0)throw new InvalidDataException("Snapshot không toàn vẹn.");
        int week=accepted.Input.Command.Draft.Scope.Weeks.Single();
        var before=SchoolVerifier.Original(data,week);var after=SchoolVerifier.Original(desired,week);
        if(!data.Lessons.Select(l=>(l.LessonId,l.TeacherId,l.ClassId,l.SubjectId,l.Week)).OrderBy(l=>l.LessonId).SequenceEqual(desired.Lessons.Select(l=>(l.LessonId,l.TeacherId,l.ClassId,l.SubjectId,l.Week)).OrderBy(l=>l.LessonId))||
           !data.Lessons.Where(l=>l.Week!=week).OrderBy(l=>l.LessonId).SequenceEqual(desired.Lessons.Where(l=>l.Week!=week).OrderBy(l=>l.LessonId)))
            throw Conflict("RESTORE_SCOPE","Chỉ khôi phục cùng tập tiết/phân công, trong đúng tuần hiện hành. Chưa hỗ trợ khôi phục khác phạm vi.");
        var oldCommand=accepted.Input.Command;
        var draft=oldCommand.Draft with{CommandId=Guid.NewGuid(),ParentCommandId=oldCommand.Draft.CommandId,DatasetVersion=new(source.Id,dv.Revision,data.NormalizedHash)};
        var command=new ConfirmedCommand(Guid.NewGuid(),draft,g.UserId,DateTimeOffset.UtcNow,""){Compiled=WishCompiler.Compile(draft)};command=command with{ContentHash=DataJson.Hash(DataJson.Write(command))};
        var changed=before.Where(l=>l!=after.Single(a=>a.LessonId==l.LessonId)).OrderBy(l=>l.LessonId,StringComparer.Ordinal).ToArray();
        if(changed.Length==0)throw Conflict("RESTORE_NO_CHANGE","Phiên bản được chọn không đổi vị trí tiết trong tuần này.");
        var input=new EngineInput(g.TenantId,data,command,school,school.Hash);var context=new ValidationContext(g.TenantId,data,command,school);
        var steps=PlanOperationCompiler.Compile(before,after,context);
        var plan=PlanValidator.Document(context,steps.ToArray(),after);var report=PlanValidator.Check(context,plan);
        if(!report.Valid)throw Conflict("RESTORE_REQUIREMENTS", "Khôi phục không đạt yêu cầu/quy tắc đang có: "+string.Join("; ",report.Findings.Take(6).Select(e=>e.Message)));
        var e=new WorkflowEnvelope(input,plan,report,"FOUND_FEASIBLE","ROLLBACK",target.Id,accepted.Demo);
        var row=await Insert(db,g,e,null);row.CreateRequestId=request.RequestId;row.CreatePayloadHash=payload;
        // The creation event includes a separate operator reason without changing the confirmed constraints.
        row.Revision++;await Append(db,row,g,"RESTORE_INTENT",null,0,0,"DRAFT",request.Reason.Trim());
        await access.RequireInTransaction(db,p,Permission.SubmitPlan);await db.SaveChangesAsync();await tx.CommitAsync();return await Get(p,row.Id);
    }
}
