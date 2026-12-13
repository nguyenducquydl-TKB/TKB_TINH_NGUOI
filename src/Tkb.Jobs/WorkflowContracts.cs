using Tkb.Data;
using Tkb.Engine;
namespace Tkb.Web.Security;

public sealed class WorkflowConflict(string code,string message):Exception(message){public string Code {get;}=code;}
public sealed record WorkflowEnvelope(EngineInput Input,PlanDocument Plan,PlanValidationReport Validation,string Conclusion,string Origin,Guid? RestoredFromVersionId,bool Demo){public ValidationCertificate? Certificate{get;init;}}
public sealed record CreateWorkflow(Guid JobId,string PlanId);
public sealed record ChangeWorkflow(Guid RequestId,long ExpectedRevision,Guid? StepId=null,string Reason="");
public sealed record RestoreWorkflow(Guid RequestId,long ExpectedHeadRevision,long ExpectedDataRevision,string Reason);
public sealed record WorkflowReceipt(Guid DraftId,long Revision,int Cursor,string State,Guid? AppliedVersionId=null,Guid? ExportId=null);
public sealed record WorkflowStep(Guid StepId,int Number,string TransactionId,string Action,string LessonId,string TeacherId,string TeacherName,string ClassId,string SubjectId,Slot? From,Slot? To,Guid[] Prerequisites,string State,string Reason);
public sealed record WorkflowAudit(Guid Id,Guid ActorId,string ActorName,DateTimeOffset At,string Action,Guid? StepId,long BeforeRevision,long AfterRevision,int BeforeCursor,int AfterCursor,string BeforeState,string AfterState,string Reason,string Hash);
public sealed record WorkflowSummary(Guid Id,string State,long Revision,int Cursor,int TotalSteps,Guid OwnerId,DateTimeOffset CreatedAt,Guid? AppliedVersionId);
public sealed record WorkflowRequirement(Guid ConstraintId,string TeacherId,string Description,int Before,int After);
public sealed record WorkflowView(Guid Id,string State,long Revision,int Cursor,int TotalSteps,WorkflowStep[] Steps,LessonPlacement[] Placements,LessonPlacement[] Holding,
    PlanValidationReport Validation,WorkflowAudit[] History,string[] BlockReasons,bool CanExecute,bool CanUndo,bool CanSubmit,bool CanDecide,bool CanApply,bool CanExportOfficial,
    Guid OwnerId,Guid? AppliedVersionId,long HeadRevision,long DataRevision,bool Demo,string Origin){public LessonPlacement[] FinalPlacements{get;init;}=[];public DataEntity[] Teachers{get;init;}=[];public DataEntity[] Classes{get;init;}=[];public DataEntity[] Subjects{get;init;}=[];public int[] Weeks{get;init;}=[];public WorkflowRequirement[] Requirements{get;init;}=[];public ValidationCertificate? Certificate{get;init;}public string SimulationState{get;init;}="DRAFT";public string PublicationState{get;init;}="UNPUBLISHED";}
public sealed record VersionSummary(Guid Id,long Number,string Kind,Guid? ParentVersionId,Guid? RestoredFromVersionId,Guid DatasetId,string NormalizedHash,Guid ActorId,DateTimeOffset At){public string SchoolYearId{get;init;}="";public int[] EffectiveWeeks{get;init;}=[];public CalendarDay[] EffectiveDates{get;init;}=[];}
public sealed record VersionHistory(Guid? CurrentVersionId,long Revision,long DataRevision,VersionSummary[] Versions);
public sealed record ReplayDraft(LessonPlacement[] Placements,LessonPlacement[] Holding);

public static class WorkflowReplay
{
    public static Guid StepId(Guid draft,string hash,int step)=>new(Convert.FromHexString(DataJson.Hash($"tkb.step.v1|{draft:D}|{hash}|{step}")[..32]));
    // Only replay prefixes of a plan that has just passed the independent full validator.
    // The immutable plan and cursor are server data. The client cannot submit replacement steps.
    public static ReplayDraft Prefix(WorkflowEnvelope e,int cursor)
    {
        if(cursor<0||cursor>e.Plan.Steps.Length)throw new InvalidDataException("Con trỏ bước ngoài phương án.");
        var active=SchoolVerifier.Original(e.Input.Snapshot,e.Input.Command.Draft.Scope.Weeks.Single()).ToDictionary(l=>l.LessonId);
        var held=new Dictionary<string,LessonPlacement>();var inventory=active.Keys.ToHashSet();
        foreach(var step in e.Plan.Steps.Take(cursor)){
            if(step.Action=="GỠ"){var l=active[step.LessonId];if(step.From!=new Slot(l.Day,l.Session,l.Period))throw new InvalidDataException("Nguồn phát lại sai.");active.Remove(l.LessonId);held.Add(l.LessonId,l);}
            else if(step.Action=="ĐẶT"){var l=held[step.LessonId];held.Remove(l.LessonId);active.Add(l.LessonId,l with{Day=step.To!.Day,Session=step.To.Session,Period=step.To.Period});}
            else throw new InvalidDataException("Thao tác ngoài hợp đồng.");
            if(active.Keys.Intersect(held.Keys).Any()||active.Count+held.Count!=inventory.Count||!active.Keys.Concat(held.Keys).ToHashSet().SetEquals(inventory))throw new InvalidDataException("Vi phạm bảo toàn tiết giữa lưới và kho tạm.");
        }
        if(cursor==e.Plan.Steps.Length&&(held.Count!=0||IndependentVerifier.CandidateHash(active.Values)!=IndependentVerifier.CandidateHash(e.Plan.Placements)))throw new InvalidDataException("Phát lại không ra đúng hash ứng viên.");
        return new(active.Values.OrderBy(l=>l.LessonId,StringComparer.Ordinal).ToArray(),held.Values.OrderBy(l=>l.LessonId,StringComparer.Ordinal).ToArray());
    }
    public static NormalizedData FinalData(WorkflowEnvelope e)
    {
        var changed=e.Plan.Placements.ToDictionary(l=>l.LessonId);var data=e.Input.Snapshot;
        var next=data with{Lessons=data.Lessons.Select(l=>changed.TryGetValue(l.LessonId,out var n)?l with{Day=n.Day,Session=n.Session,Period=n.Period}:l).ToArray()};
        return next with{NormalizedHash=SnapshotIntegrity.Hash(next)};
    }
}
