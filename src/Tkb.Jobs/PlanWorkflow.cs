using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Tkb.Data;
using Tkb.Engine;
using Tkb.Security;
namespace Tkb.Web.Security;

public sealed partial class PlanWorkflow(IDbContextFactory<SecurityDb> factory,AccessService access,TenantResources resources,ContestOptions contest,
    CommandSearch search,SchoolConfigurations schools,IDataProtectionProvider protection,IConfiguration configuration)
{
    IDataProtector Protector(Guid tenant,Guid draft)=>protection.CreateProtector("TKB.Workflow.v1",tenant.ToString(),draft.ToString());
    internal WorkflowEnvelope Decode(WorkflowDraft row){var json=Protector(row.TenantId,row.Id).Unprotect(row.EnvelopeProtected);if(DataJson.Hash(json)!=row.EnvelopeHash)throw new InvalidDataException("Hash bản nháp không khớp.");var e=DataJson.Read<WorkflowEnvelope>(json);if(e.Input.TenantId!=row.TenantId||e.Plan.TenantId!=row.TenantId||e.Plan.DatasetVersion.DatasetId!=row.SourceDatasetId||e.Plan.DatasetVersion.Revision!=row.DataRevision||e.Validation.Binding.PlanHash!=row.PlanHash)throw new InvalidDataException("Ngữ cảnh bản nháp sai.");return e;}
    internal static ValidationContext Context(WorkflowEnvelope e)=>new(e.Input.TenantId,e.Input.Snapshot,e.Input.Command,e.Input.School);
    internal static PlanValidationReport Verify(WorkflowEnvelope e){var fresh=ValidationReceipt.Recheck(Context(e),e.Plan,e.Validation,e.Validation.Binding.PlanHash);if(e.Input.BatchCommands.Length>0){
            var composite=BatchWishOptimizer.Composite(e.Input,e.Input.BatchCommands);
            if(composite.ContentHash!=e.Input.Command.ContentHash || e.Input.BatchCommands.Any(c=>
                !IndependentVerifier.Check(new(e.Input.TenantId,e.Input.Snapshot,c,e.Input.School),e.Plan.Placements).Acceptable))
                throw new InvalidDataException("Phương án chưa đạt tất cả nguyện vọng trong nhóm.");
        }
        if(e.Certificate!=null&&e.Certificate.Hash!=Certify(e,fresh).Hash)throw new InvalidDataException("Chứng nhận không khớp.");return fresh;}
    static WorkflowConflict Conflict(string code,string reason)=>new(code,reason);
    static void Note(string text){if(string.IsNullOrWhiteSpace(text)||text.Length>500)throw Conflict("REASON_REQUIRED","Cần lý do thao tác từ 1 đến 500 ký tự.");}
    static bool Editing(string state)=>state is "DRAFT" or "RETURNED";
    static bool SameGrant(AccessGrant a,AccessGrant b)=>a.TenantId==b.TenantId&&a.UserId==b.UserId&&a.MembershipId==b.MembershipId&&a.Revision==b.Revision;
    static bool CanRead(WorkflowDraft row,AccessGrant g)=>row.TenantId==g.TenantId&&((g.Role==SchoolRole.BGH_MANAGER||g.Role==SchoolRole.FULL_OPERATOR)||row.OwnerId==g.UserId);
    static WorkflowReceipt Receipt(WorkflowDraft row,Guid? export=null)=>new(row.Id,row.Revision,row.Cursor,row.State,row.AppliedVersionId,export);
    static string EventHash(WorkflowEvent e)=>DataJson.Hash(DataJson.Write(new{e.Id,e.TenantId,e.DraftId,e.ActorId,e.ActorName,e.At,e.Action,e.StepId,e.BeforeRevision,e.AfterRevision,e.BeforeCursor,e.AfterCursor,e.BeforeState,e.AfterState,e.Reason,e.PreviousHash}));
    // PostgreSQL timestamptz persists microseconds, .NET clocks expose 100ns ticks.
    // Normalize BEFORE hashing/writing, never relax verification after readback.
    static DateTimeOffset StoredTime(DateTimeOffset time)=>new(time.UtcTicks-time.UtcTicks%10,TimeSpan.Zero);
    static async Task<WorkflowEvent> Append(SecurityDb db,WorkflowDraft row,AccessGrant g,string action,Guid? step,long before,int cursor,string state,string reason)
    {
        var ev=new WorkflowEvent{TenantId=row.TenantId,DraftId=row.Id,ActorId=g.UserId,ActorName=(await db.Users.SingleAsync(u=>u.Id==g.UserId)).Name,Action=action,StepId=step,BeforeRevision=before,AfterRevision=row.Revision,BeforeCursor=cursor,AfterCursor=row.Cursor,BeforeState=state,AfterState=row.State,Reason=reason,PreviousHash=row.LastEventHash};
        ev.At=StoredTime(ev.At);ev.Hash=EventHash(ev);row.LastEventHash=ev.Hash;db.WorkflowEvents.Add(ev);
        db.AuditLogs.Add(new(){ActorId=g.UserId,TenantId=g.TenantId,Action="WORKFLOW_"+action,Target=row.Id.ToString(),Before=$"r{before}/s{cursor}/{state}",After=$"r{row.Revision}/s{row.Cursor}/{row.State}/{row.PlanHash}",Reason=reason});return ev;
    }
    static async Task<WorkflowEvent[]> History(SecurityDb db,WorkflowDraft row)
    {
        var events=await db.WorkflowEvents.AsNoTracking().Where(e=>e.TenantId==row.TenantId&&e.DraftId==row.Id).OrderBy(e=>e.AfterRevision).ToArrayAsync();
        string previous="";long revision=-1;
        foreach(var e in events){if(e.BeforeRevision!=revision||e.AfterRevision!=revision+1||e.PreviousHash!=previous||EventHash(e)!=e.Hash)throw new InvalidDataException("Chuỗi nhật ký không khớp.");previous=e.Hash;revision=e.AfterRevision;}
        if(previous!=row.LastEventHash||revision!=row.Revision)throw new InvalidDataException("Nhật ký bản nháp bị thiếu hoặc sai phiên bản.");return events;
    }
    internal async Task<string[]> LiveReasons(SecurityDb db,WorkflowDraft row,WorkflowEnvelope e)
    {
        var reasons=new List<string>();var version=await db.DataVersions.AsNoTracking().SingleAsync(v=>v.TenantId==row.TenantId);
        foreach(var draftId in e.Input.BatchCommands.Select(c=>c.Draft.CommandId).Append(e.Input.Command.Draft.CommandId).Distinct()){
            if(await CommandService.Superseded(db,row.TenantId,draftId)){reasons.Add("Một nguyện vọng đã sửa. Lập phương án từ danh sách mới.");break;}
        }
        var policy=await schools.Snapshot(row.TenantId);
        if(version.Revision!=row.DataRevision||version.ActiveDatasetId!=row.SourceDatasetId)reasons.Add("Dữ liệu hoặc lệnh đã đổi. Tạo bản chốt và phương án mới.");
        if(version.PolicyHash!=e.Input.School.Hash||policy.Hash!=e.Input.School.Hash)reasons.Add("Cấu hình trường đã đổi. Phải kiểm định và chốt lại.");
        var member=await db.Memberships.AsNoTracking().SingleOrDefaultAsync(m=>m.Id==row.OwnerMembershipId&&m.TenantId==row.TenantId&&m.UserId==row.OwnerId);
        if(member==null||member.State!=MembershipState.ACTIVE||!AccessService.Allows(member.Role,Permission.SubmitPlan)||member.Revision!=row.OwnerMembershipRevision||await db.Users.AnyAsync(u=>u.Id==row.OwnerId&&u.Locked))reasons.Add("Quyền của người đề xuất đã đổi hoặc bị khóa.");
        var head=await db.TimetableHeads.AsNoTracking().SingleAsync(h=>h.TenantId==row.TenantId);
        if(head.Revision!=row.BaseHeadRevision||head.CurrentVersionId!=row.BaseActiveVersionId)reasons.Add("Lịch đang dùng đã có phiên bản khác. Không thể áp dụng đè.");
        return reasons.ToArray();
    }
    static string[] EffectiveReasons(WorkflowEnvelope e){
        if(e.Demo)return [];
        var dates=e.Input.School.CalendarDates;var weeks=e.Input.Command.Draft.Scope.Weeks;var days=e.Input.School.AllowedSlots.Select(s=>s.Day).Distinct();
        if(weeks.Any(w=>days.Any(d=>!dates.Any(x=>x.Week==w&&x.Day==d))))return ["Cần ngày ISO đầy đủ của tuần hiệu lực trước khi duyệt/áp dụng."];
        var today=DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);var old=e.Input.Snapshot.Lessons.ToDictionary(l=>l.LessonId);
        if(e.Plan.Placements.Any(l=>{var a=old[l.LessonId];bool moved=a.Day!=l.Day||a.Session!=l.Session||a.Period!=l.Period;return moved&&dates.Any(d=>d.Week==l.Week&&(d.Day==a.Day||d.Day==l.Day)&&d.Date<today);}))return ["Không sửa tiết thuộc ngày đã qua; cần phạm vi hiệu lực mới."];return [];
    }
    string[] OfficialReasons(WorkflowEnvelope e)
    {
        var reasons=EffectiveReasons(e).ToList();if(e.Input.BatchCommands.Length>0)reasons.Add("Phương án ghép dùng để đối chiếu và chỉnh thủ công trong phần mềm của trường.");if(!contest.OfficialWorkflowReviewed)reasons.Add("Chưa mở cổng vận hành: cần nghiệm thu triển khai và dữ liệu trường trước.");
        var s=e.Input.School;var scope=s.ReviewedScope;var data=e.Input.Snapshot;
        if(s.ReviewedSourceHash!=data.SourceHash||scope is not {CompleteAcknowledged:true}||!scope.TeacherIds.ToHashSet().SetEquals(data.Scope.TeacherIds)||!scope.ClassIds.ToHashSet().SetEquals(data.Scope.ClassIds)||!scope.Weeks.ToHashSet().SetEquals(data.Scope.Weeks))reasons.Add("Quản trị chưa xác nhận hash nguồn và danh mục GV/lớp/tuần đầy đủ cho bản xuất chính thức.");
        if(!s.RoomsNotRequired&&!(s.RoomMappingComplete&&s.Rooms.Length>0))reasons.Add("Chưa xác nhận đầy đủ phòng hoặc trường không dùng ràng buộc phòng.");
        if(!s.ResourcesNotRequired&&!(s.ResourceMappingComplete&&s.Resources.Length>0&&s.LessonResources.Select(r=>r.LessonId).ToHashSet().SetEquals(e.Input.Snapshot.Lessons.Select(l=>l.LessonId))))reasons.Add("Chưa xác nhận đầy đủ tài nguyên hoặc trường không dùng tài nguyên chung.");
        if(e.Validation.Independent?.Coverage.Any(c=>c.Status=="NOT_CHECKED")==true)reasons.Add("Còn phạm vi chưa kiểm chứng; cần xác nhận dữ liệu/không áp dụng trước khi phát hành chính thức.");
        return reasons.ToArray();
    }
    async Task<bool> ApprovalLive(SecurityDb db,WorkflowDraft row,PlanValidationReport report)
    {
        var a=await db.PlanApprovals.AsNoTracking().SingleOrDefaultAsync(a=>a.Id==row.ApprovalId&&a.TenantId==row.TenantId&&a.DraftId==row.Id);
        return a!=null&&a.Decision=="APPROVED"&&a.ActorId!=row.OwnerId&&a.PlanHash==row.PlanHash&&a.ReportHash==report.ReportHash&&a.ValidatorVersion==PlanValidator.Version&&await access.IsSchoolApprovalAuthority(db,row.TenantId,a.ActorId)&&
            await db.Memberships.AnyAsync(m=>m.Id==a.MembershipId&&m.TenantId==row.TenantId&&m.UserId==a.ActorId&&m.State==MembershipState.ACTIVE&&(m.Role==SchoolRole.BGH_MANAGER||m.Role==SchoolRole.FULL_OPERATOR)&&m.Revision==a.MembershipRevision)&&!await db.Users.AnyAsync(u=>u.Id==a.ActorId&&u.Locked);
    }
    async Task<WorkflowView> CreateCore(ClaimsPrincipal p,CreateWorkflow request)
    {
        var g=await resources.Require(p,Feature.EditPlans);var result=await search.Result(p,request.JobId);
        if(result.Search?.Conclusion!="FOUND_FEASIBLE"||result.Status is "RUNNING" or "QUEUED" or "STOPPED" or "ERROR" or "INTERRUPTED")throw Conflict("SEARCH_NOT_READY","Lượt tìm chưa có phương án kết thúc hợp lệ để tạo bản nháp. Lượt dừng cần bản chốt mới.");
        var candidate=result.Search.Alternatives.SingleOrDefault(c=>c.Id==request.PlanId)??throw new AccessDeniedException();
        var job=await search.Authorized(p,request.JobId);var input=search.LoadInput(job);
        if(input.BatchCommands.Length>0){
            if(result.Search.Batch is not {AllWeeksValid:true,Weeks.Length:1})throw Conflict("BATCH_INCOMPLETE","Chưa kiểm đủ các yêu cầu của cả nhóm.");
            input=input with{Command=BatchWishOptimizer.Composite(input,input.BatchCommands),Canonical=null};
        }
        var e=new WorkflowEnvelope(input,PlanValidator.Document(new(input.TenantId,input.Snapshot,input.Command,input.School),candidate.Steps,candidate.Placements),candidate.Validation!,result.Conclusion,"SEARCH",null,configuration.GetValue<bool>("Workflow:DemoData"));Verify(e);
        await using var db=await factory.CreateDbContextAsync();await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var live=await access.RequireInTransaction(db,p,Permission.SubmitPlan);if(!SameGrant(g,live))throw new AccessDeniedException();
        var existing=await db.WorkflowDrafts.AsNoTracking().SingleOrDefaultAsync(d=>d.TenantId==g.TenantId&&d.OwnerId==g.UserId&&d.JobId==job.Id&&d.PlanHash==candidate.PlanHash);
        if(existing!=null){await tx.CommitAsync();return await Get(p,existing.Id);}
        var row=await Insert(db,g,e,request.JobId);await db.SaveChangesAsync();await tx.CommitAsync();return await Get(p,row.Id);
    }
    async Task<WorkflowDraft> Insert(SecurityDb db,AccessGrant g,WorkflowEnvelope e,Guid? job)
    {
        var version=await db.DataVersions.SingleAsync(v=>v.TenantId==g.TenantId);
        if(version.Revision!=e.Plan.DatasetVersion.Revision||version.ActiveDatasetId!=e.Plan.DatasetVersion.DatasetId||version.PolicyHash!=e.Input.School.Hash||(await schools.Snapshot(g.TenantId)).Hash!=e.Input.School.Hash)throw Conflict("STALE_SOURCE","Nguồn đã đổi trước khi tạo bản nháp.");
        var head=await db.TimetableHeads.SingleOrDefaultAsync(h=>h.TenantId==g.TenantId);
        if(head==null){head=new(){TenantId=g.TenantId};db.TimetableHeads.Add(head);}
        if(head.CurrentVersionId is Guid current){var active=await db.TimetableVersions.SingleAsync(v=>v.Id==current&&v.TenantId==g.TenantId);if(active.NormalizedHash!=e.Input.Snapshot.NormalizedHash)throw Conflict("BASE_MISMATCH","Nguồn nhập khác lịch đang dùng. Cần đối chiếu lại dữ liệu gốc trước khi điều chỉnh.");}
        var row=new WorkflowDraft{TenantId=g.TenantId,OwnerId=g.UserId,OwnerMembershipId=g.MembershipId,OwnerMembershipRevision=g.Revision,JobId=job,SourceDatasetId=version.ActiveDatasetId!.Value,DataRevision=version.Revision,BaseActiveVersionId=head.CurrentVersionId,BaseHeadRevision=head.Revision,PlanHash=e.Validation.Binding.PlanHash};
        e=e with{Certificate=Certify(e,Verify(e))};WorkflowReplay.Prefix(e,e.Plan.Steps.Length);
        var json=DataJson.Write(e);row.EnvelopeHash=DataJson.Hash(json);row.EnvelopeProtected=Protector(g.TenantId,row.Id).Protect(json);db.WorkflowDrafts.Add(row);
        await Append(db,row,g,e.Origin=="ROLLBACK"?"CREATE_RESTORE_DRAFT":"CREATE_DRAFT",null,-1,0,"","Phương án bất biến đã qua validator; chưa thay lịch đang dùng.");return row;
    }
    public async Task<WorkflowView> Get(ClaimsPrincipal p,Guid id)
    {
        var g=await resources.Require(p,Feature.ReadPlans);
        await using var db=await factory.CreateDbContextAsync();var row=await db.WorkflowDrafts.AsNoTracking().SingleOrDefaultAsync(d=>d.Id==id&&d.TenantId==g.TenantId)??throw new AccessDeniedException();if(!CanRead(row,g))throw new AccessDeniedException();
        await schools.Load(p,Feature.ReadPlans);var e=Decode(row);var report=Verify(e);var history=await History(db,row);var replay=WorkflowReplay.Prefix(e,row.Cursor);
        var reasons=row.State=="APPLIED"?[]:await LiveReasons(db,row,e);bool fresh=reasons.Length==0;bool owner=g.UserId==row.OwnerId&&AccessService.Allows(g.Role,Permission.SubmitPlan);
        string state=!fresh?"STALE":row.State;var official=OfficialReasons(e);
        bool approval=row.State=="APPROVED"&&await ApprovalLive(db,row,report);
        if(row.State=="APPROVED"&&!approval)reasons=reasons.Append("Quyền hoặc biên bản phê duyệt không còn hiệu lực.").ToArray();
        var head=await db.TimetableHeads.AsNoTracking().SingleAsync(h=>h.TenantId==row.TenantId);var data=await db.DataVersions.AsNoTracking().SingleAsync(v=>v.TenantId==row.TenantId);
        bool currentApplied=row.State=="APPLIED"&&await AppliedCurrent(db,row,e);
        if(row.State=="APPLIED"&&!currentApplied){state="ARCHIVED";reasons=reasons.Append("Bản đã áp dụng được giữ làm lịch sử; lịch hiện hành, dữ liệu hoặc cấu hình đã đổi. Chỉ rà soát, không xuất chính thức từ kết quả cũ.").ToArray();}
        bool officialExport=currentApplied&&official.Length==0&&await ApprovalLive(db,row,report);
        var teacherNames=e.Input.Snapshot.Teachers.ToDictionary(t=>t.Id,t=>t.Name);int group=0,holding=0;
        var steps=e.Plan.Steps.Select((s,i)=>{if(holding==0)group++;holding+=s.Action=="GỠ"?1:-1;
            string status=i<row.Cursor?"DONE":i<row.MaxCursor?"UNDONE":"PENDING";
            string reason="";if(i>=row.Cursor&&(!fresh||!Editing(row.State)||i!=row.Cursor)){if(status!="UNDONE")status="BLOCKED";reason=!fresh?string.Join(" ",reasons):!Editing(row.State)?"Bản nháp đang chờ duyệt/đã duyệt/đã áp dụng.":$"Cần hoàn thành bước {i} trước.";}
            return new WorkflowStep(WorkflowReplay.StepId(row.Id,row.PlanHash,s.Step),s.Step,"TX-"+group.ToString("000"),s.Action,s.LessonId,s.TeacherId,teacherNames[s.TeacherId],s.ClassId,s.SubjectId,s.From,s.To,i==0?[]:[WorkflowReplay.StepId(row.Id,row.PlanHash,s.Step-1)],status,reason);
        }).ToArray();
        var allReasons=reasons.Concat(row.State=="APPROVED"||row.State=="APPLIED"?official:[]).ToArray();
        await resources.Require(p,Feature.ReadPlans);
        return new(row.Id,state,row.Revision,row.Cursor,steps.Length,steps,replay.Placements,replay.Holding,report,history.TakeLast(100).Select(v=>new WorkflowAudit(v.Id,v.ActorId,v.ActorName,v.At,v.Action,v.StepId,v.BeforeRevision,v.AfterRevision,v.BeforeCursor,v.AfterCursor,v.BeforeState,v.AfterState,v.Reason,v.Hash)).ToArray(),allReasons,
            !contest.SuggestionsOnly&&owner&&fresh&&Editing(row.State)&&row.Cursor<steps.Length,!contest.SuggestionsOnly&&owner&&fresh&&Editing(row.State)&&row.Cursor>0,!contest.SuggestionsOnly&&owner&&fresh&&Editing(row.State)&&row.Cursor==steps.Length&&replay.Holding.Length==0,
            !contest.SuggestionsOnly&&(g.Role==SchoolRole.BGH_MANAGER||g.Role==SchoolRole.FULL_OPERATOR)&&g.UserId!=row.OwnerId&&fresh&&row.State=="SUBMITTED",!contest.SuggestionsOnly&&(g.Role==SchoolRole.BGH_MANAGER||g.Role==SchoolRole.FULL_OPERATOR)&&fresh&&approval&&official.Length==0,!contest.SuggestionsOnly&&officialExport,
            row.OwnerId,row.AppliedVersionId,head.Revision,data.Revision,e.Demo,e.Origin){FinalPlacements=e.Plan.Placements,Teachers=e.Input.Snapshot.Teachers,Classes=e.Input.Snapshot.Classes,Subjects=e.Input.Snapshot.Subjects,Weeks=e.Input.Command.Draft.Scope.Weeks,Certificate=e.Certificate,PublicationState=row.State!="APPLIED"?"UNPUBLISHED":!currentApplied?"ARCHIVED":e.Certificate?.EffectiveDates.Length>0&&e.Certificate.EffectiveDates.All(d=>d.Date>DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime))?"SCHEDULED":"ACTIVE",SimulationState=row.Cursor==steps.Length&&replay.Holding.Length==0?"VALIDATED":"DRAFT",Requirements=report.Requirements.Select(r=>new WorkflowRequirement(r.ConstraintId,r.TeacherId,Describe(e,r),r.Before,r.After)).ToArray()};
    }
    internal static CommandConstraint? Constraint(WorkflowEnvelope e,ConstraintOutcome r)=>e.Input.Command.Draft.Constraints.Concat(SchoolVerifier.Standing(e.Input.School,e.Input.Command.Draft.Scope.Weeks.Single())).SingleOrDefault(c=>c.ConstraintId==r.ConstraintId&&c.TeacherIds.Contains(r.TeacherId)&&c.Type==r.Type&&c.Strength==r.Strength);
    static string Describe(WorkflowEnvelope e,ConstraintOutcome r){var c=Constraint(e,r);return c==null?CommandTypes.Label(r.Type):CommandTypes.Describe(c with{TeacherIds=[r.TeacherId]},e.Input.Command.Draft.Scope);}
    public async Task<WorkflowSummary[]> List(ClaimsPrincipal p)
    {
        var g=await resources.Require(p,Feature.ReadPlans);await using var db=await factory.CreateDbContextAsync();
        var rows=await db.WorkflowDrafts.AsNoTracking().Where(d=>d.TenantId==g.TenantId&&((g.Role==SchoolRole.BGH_MANAGER||g.Role==SchoolRole.FULL_OPERATOR)||d.OwnerId==g.UserId)).OrderByDescending(d=>d.CreatedUtcTicks).Take(50).ToArrayAsync();
        return rows.Select(d=>new WorkflowSummary(d.Id,d.State,d.Revision,d.Cursor,Decode(d).Plan.Steps.Length,d.OwnerId,d.CreatedAt,d.AppliedVersionId)).ToArray();
    }
    async Task<WorkflowReceipt> ChangeCore(ClaimsPrincipal p,Guid id,string action,ChangeWorkflow request)
    {
        var feature=action is "APPROVE" or "RETURN"?Feature.ReviewPlans:action=="APPLY"?Feature.ApplyPlans:Feature.EditPlans;
        var permission=action is "APPROVE" or "RETURN"?Permission.DecidePlan:action=="APPLY"?Permission.ApplyPlan:Permission.SubmitPlan;
        if(action is not("EXECUTE" or "UNDO" or "SUBMIT" or "APPROVE" or "RETURN" or "APPLY" or "RESET_GROUP" or "CANCEL"))throw new InvalidDataException("Thao tác không hỗ trợ.");
        if(request.RequestId==Guid.Empty||request.ExpectedRevision<0||request.Reason==null||request.Reason.Length>500)throw new InvalidDataException("Yêu cầu thao tác thiếu hoặc sai định dạng.");
        var g=await resources.Require(p,feature);await schools.Load(p,feature);
        await using var db=await factory.CreateDbContextAsync();await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var live=await access.RequireInTransaction(db,p,permission);if(!SameGrant(g,live))throw new AccessDeniedException();
        var row=await db.WorkflowDrafts.SingleOrDefaultAsync(d=>d.Id==id&&d.TenantId==g.TenantId)??throw new AccessDeniedException();if(!CanRead(row,g))throw new AccessDeniedException();
        string payload=DataJson.Hash(DataJson.Write(new{Action=action,Request=request}));var previous=await Repeated(db,row,g,request.RequestId,payload);
        if(previous!=null){await tx.CommitAsync();return previous;}
        if(row.Revision!=request.ExpectedRevision)throw Conflict("DRAFT_VERSION_CONFLICT","Bản nháp đã đổi. Đồng bộ lại trước khi thao tác tiếp.");
        var e=Decode(row);var report=Verify(e);await History(db,row);var reasons=await LiveReasons(db,row,e);if(reasons.Length>0)throw Conflict("STALE_DRAFT",string.Join(" ",reasons));
        long before=row.Revision;int cursor=row.Cursor;string state=row.State;Guid? step=null;
        if(action is "RESET_GROUP" or "CANCEL"){
            if(row.OwnerId!=g.UserId||!Editing(row.State)||request.StepId!=null)throw Conflict("DRAFT_LOCKED","Chỉ người lập được hủy nhóm trong bản nháp còn sửa.");Note(request.Reason);
            row.Cursor=0;WorkflowReplay.Prefix(e,0);if(action=="CANCEL")row.State="CANCELLED";
        }else if(action is "EXECUTE" or "UNDO"){
            if(row.OwnerId!=g.UserId||!Editing(row.State))throw Conflict("DRAFT_LOCKED","Chỉ người lập được sửa bản nháp chưa khóa duyệt.");
            int index=action=="EXECUTE"?row.Cursor:row.Cursor-1;
            if(index<0||index>=e.Plan.Steps.Length||request.StepId!=WorkflowReplay.StepId(row.Id,row.PlanHash,index+1))throw Conflict("STEP_DEPENDENCY","Chỉ thực hiện bước kế tiếp hoặc hoàn tác bước vừa làm cuối cùng.");
            step=request.StepId;row.Cursor+=action=="EXECUTE"?1:-1;row.MaxCursor=Math.Max(row.MaxCursor,row.Cursor);WorkflowReplay.Prefix(e,row.Cursor);
        }else{
            if(request.StepId!=null)throw new InvalidDataException("Thao tác này không nhận StepId.");Note(request.Reason);
            if(action=="SUBMIT"){
                if(row.OwnerId!=g.UserId||!Editing(row.State)||row.Cursor!=e.Plan.Steps.Length||WorkflowReplay.Prefix(e,row.Cursor).Holding.Length!=0)throw Conflict("DRAFT_INCOMPLETE","Hoàn thành đủ bước và đặt hết tiết trước khi gửi duyệt.");row.State="SUBMITTED";row.ApprovalId=null;
            }else if(action is "APPROVE" or "RETURN"){
                if(row.State!="SUBMITTED"||g.UserId==row.OwnerId)throw Conflict("APPROVAL_STATE","BGH chỉ quyết định bản đã gửi duyệt của người khác.");
                if(action=="APPROVE"&&EffectiveReasons(e).Length>0)throw Conflict("EFFECTIVE_SCOPE",string.Join(" ",EffectiveReasons(e)));
                var a=new PlanApproval{TenantId=g.TenantId,DraftId=row.Id,ActorId=g.UserId,MembershipId=g.MembershipId,MembershipRevision=g.Revision,DraftRevision=row.Revision,Decision=action=="APPROVE"?"APPROVED":"RETURNED",Reason=request.Reason.Trim(),PlanHash=row.PlanHash,ReportHash=report.ReportHash,ValidatorVersion=PlanValidator.Version};db.PlanApprovals.Add(a);row.ApprovalId=a.Id;row.State=a.Decision;
            }else{
                if(row.State!="APPROVED"||row.Cursor!=e.Plan.Steps.Length||!await ApprovalLive(db,row,report))throw Conflict("APPROVAL_REQUIRED","Cần phê duyệt BGH còn hiệu lực cho đúng phương án hoàn chỉnh.");
                var official=OfficialReasons(e);if(official.Length>0)throw Conflict("OFFICIAL_GATE_CLOSED",string.Join(" ",official));
                await Apply(db,row,g,e);
            }
        }
        if((await schools.Snapshot(g.TenantId)).Hash!=e.Input.School.Hash)throw Conflict("POLICY_CHANGED","Cấu hình đổi trong lúc thao tác. Chốt lại phương án.");
        await access.RequireInTransaction(db,p,permission);row.Revision++;await Append(db,row,g,action,step,before,cursor,state,request.Reason.Trim());
        var receipt=Receipt(row);Remember(db,row,g,request.RequestId,payload,receipt);
        try{await db.SaveChangesAsync();await tx.CommitAsync();}catch(DbUpdateException){throw Conflict("CONCURRENT_WRITE","Có thao tác đồng thời. Đồng bộ lại và dùng cùng mã yêu cầu để kiểm tra kết quả.");}
        return receipt;
    }
    static async Task<WorkflowReceipt?> Repeated(SecurityDb db,WorkflowDraft row,AccessGrant g,Guid key,string payload)
    {
        var old=await db.WorkflowOperations.AsNoTracking().SingleOrDefaultAsync(o=>o.TenantId==g.TenantId&&o.DraftId==row.Id&&o.RequestId==key);
        if(old==null)return null;if(old.ActorId!=g.UserId||old.PayloadHash!=payload)throw Conflict("IDEMPOTENCY_CONFLICT","Mã yêu cầu đã được dùng cho nội dung khác.");return DataJson.Read<WorkflowReceipt>(old.ReceiptJson);
    }
    static void Remember(SecurityDb db,WorkflowDraft row,AccessGrant g,Guid key,string payload,WorkflowReceipt receipt)=>db.WorkflowOperations.Add(new(){TenantId=g.TenantId,DraftId=row.Id,RequestId=key,ActorId=g.UserId,PayloadHash=payload,ReceiptJson=DataJson.Write(receipt)});
    async Task Apply(SecurityDb db,WorkflowDraft row,AccessGrant g,WorkflowEnvelope e)
    {
        var current=await db.DataVersions.SingleAsync(v=>v.TenantId==g.TenantId);var head=await db.TimetableHeads.SingleAsync(h=>h.TenantId==g.TenantId);
        if(current.Revision!=row.DataRevision||head.Revision!=row.BaseHeadRevision||head.CurrentVersionId!=row.BaseActiveVersionId)throw Conflict("HEAD_CONFLICT","Lịch gốc hoặc dữ liệu đã bị thay. Không áp dụng đè.");
        var source=await db.Datasets.SingleAsync(d=>d.Id==row.SourceDatasetId&&d.TenantId==g.TenantId);var next=WorkflowReplay.FinalData(e);
        var errors=SnapshotIntegrity.Check(next);if(errors.Length>0)throw new InvalidDataException("Snapshot sau áp dụng không hợp lệ.");
        current.Revision++;var dataset=new DatasetRecord{TenantId=g.TenantId,CreatedBy=g.UserId,Revision=current.Revision,OriginalDatasetId=source.OriginalDatasetId??source.Id,SourceHash=source.SourceHash,NormalizedHash=next.NormalizedHash,Json=DataJson.Write(next),MappingJson=source.MappingJson,Ready=true};db.Datasets.Add(dataset);
        var version=new TimetableVersion{TenantId=g.TenantId,DraftId=row.Id,Number=head.Revision+1,ParentVersionId=head.CurrentVersionId,RestoredFromVersionId=e.RestoredFromVersionId,DatasetId=dataset.Id,ActorId=g.UserId,Kind=e.Origin=="ROLLBACK"?"ROLLBACK":"APPLY",NormalizedHash=next.NormalizedHash,PlanHash=row.PlanHash,PolicyHash=e.Input.School.Hash,SchoolYearId=e.Input.School.AcademicYear,EffectiveWeeksJson=DataJson.Write(e.Input.Command.Draft.Scope.Weeks),EffectiveDatesJson=DataJson.Write(e.Certificate!.EffectiveDates),CertificateHash=e.Certificate.Hash};db.TimetableVersions.Add(version);
        var support=new SupportLedgerEntry(version.Id,e.Input.School.AcademicYear,e.Validation.Impacts.Select(p=>new SupportCount(p.TeacherId,p.MovedLessons>0?1:0,p.MovedLessons,e.Validation.Requirements.Any(r=>r.TeacherId==p.TeacherId)&&e.Validation.Requirements.Where(r=>r.TeacherId==p.TeacherId).All(r=>r.After==0)?1:0)).ToArray());
        db.AuditLogs.Add(new(){ActorId=g.UserId,TenantId=g.TenantId,Action="SUPPORT_LEDGER_V1",Target=version.Id.ToString(),After=protection.CreateProtector("TKB.Support.v1",g.TenantId.ToString()).Protect(DataJson.Write(support)),Reason="Measured applied changes; not a teacher value ranking"});
        current.ActiveDatasetId=dataset.Id;head.Revision++;head.CurrentVersionId=version.Id;row.State="APPLIED";row.AppliedVersionId=version.Id;
        foreach(var job in await db.SearchJobs.Where(j=>j.TenantId==g.TenantId&&(j.State=="QUEUED"||j.State=="RUNNING")).ToArrayAsync())job.State="STALE";
    }
    internal async Task<bool> AppliedCurrent(SecurityDb db,WorkflowDraft row,WorkflowEnvelope e)
    {
        if(row.AppliedVersionId==null)return false;
        var h=await db.TimetableHeads.AsNoTracking().SingleAsync(h=>h.TenantId==row.TenantId);var v=await db.TimetableVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.Id==row.AppliedVersionId&&v.TenantId==row.TenantId);if(v==null||h.CurrentVersionId!=v.Id)return false;
        var data=await db.DataVersions.AsNoTracking().SingleAsync(d=>d.TenantId==row.TenantId);var snapshot=await db.Datasets.AsNoTracking().SingleAsync(d=>d.Id==v.DatasetId&&d.TenantId==row.TenantId);
        return data.ActiveDatasetId==v.DatasetId&&data.Revision==snapshot.Revision&&data.PolicyHash==e.Input.School.Hash&&(await schools.Snapshot(row.TenantId)).Hash==e.Input.School.Hash;
    }
    public async Task<VersionHistory> Versions(ClaimsPrincipal p)
    {
        var g=await resources.Require(p,Feature.ReadPlans);await using var db=await factory.CreateDbContextAsync();var h=await db.TimetableHeads.AsNoTracking().SingleOrDefaultAsync(h=>h.TenantId==g.TenantId);var data=await db.DataVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.TenantId==g.TenantId);
        var versions=await db.TimetableVersions.AsNoTracking().Where(v=>v.TenantId==g.TenantId).OrderByDescending(v=>v.Number).Take(100).ToArrayAsync();
        return new(h?.CurrentVersionId,h?.Revision??0,data?.Revision??0,versions.Select(v=>new VersionSummary(v.Id,v.Number,v.Kind,v.ParentVersionId,v.RestoredFromVersionId,v.DatasetId,v.NormalizedHash,v.ActorId,v.At){SchoolYearId=v.SchoolYearId,EffectiveWeeks=DataJson.Read<int[]>(v.EffectiveWeeksJson),EffectiveDates=DataJson.Read<CalendarDay[]>(v.EffectiveDatesJson)}).ToArray());
    }
}
