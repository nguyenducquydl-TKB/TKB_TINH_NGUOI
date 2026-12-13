using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Tkb.Data;
using Tkb.Engine;
using Tkb.Security;
using TKBTinhNguoi;
namespace Tkb.Web.Security;

public sealed record SearchAction(int Step,string Action,string LessonId,string TeacherId,string ClassId,string SubjectId,string OldTime,string NewTime);
public sealed record CommandSearchResult(Guid JobId,Guid ConfirmedCommandId,string ConfirmedHash,string Status,int Nodes,string[] Checks,SearchAction[] Actions)
{
    public CommandConstraint[] GroupRules {get;init;}=[];
    public EngineResult? Search { get; init; }
    public string Conclusion => Search?.Conclusion ?? SearchConclusions.Decide(Status,false,Status=="NO_CHANGE"?"NO_CHANGE_NEEDED":"");
    [JsonIgnore] public OptimizationResult? RawResult { get; init; }
}
public sealed partial class CommandSearch(CommandService commands,TenantResources resources,SchoolConfigurations schools,
    IDbContextFactory<SecurityDb> factory,IDataProtectionProvider protection)
{
    internal IDataProtector Protector(SearchJob j) => protection.CreateProtector("TKB.Search.v1",j.TenantId.ToString(),j.UserId.ToString(),j.Id.ToString());
    public async Task<SearchAcceptance> Enqueue(ClaimsPrincipal p,Guid confirmedId,string budgetProfile="BACKGROUND",Guid[]? batchIds=null,bool freshAttempt=false,string solverMode="HYBRID")
    {
        if(budgetProfile is not ("INTERACTIVE" or "BACKGROUND" or "ADAPTIVE"))throw new ArgumentException("Ngân sách không hợp lệ.");
        if(solverMode is not ("CHAIN" or "REGIONAL" or "HYBRID"))throw new ArgumentException("Cách tìm chưa được hỗ trợ.");
        var limits=SearchLimits.ForDesk(budgetProfile) with{SolverMode=solverMode};
        long deadline=DateTimeOffset.UtcNow.AddSeconds(limits.Seconds).UtcTicks;
        var batch=new List<ConfirmedCommand>();
        if(batchIds!=null){if(batchIds.Length is <2 or >20||!batchIds.Contains(confirmedId)||batchIds.Distinct().Count()!=batchIds.Length)throw new ArgumentException("Lô cần 2–20 mã chốt khác nhau, gồm bản hiện tại.");foreach(var bid in batchIds)batch.Add(await commands.LoadConfirmed(p,bid));}
        if(batch.Count>0){var primary=await commands.LoadConfirmed(p,confirmedId);if(batch.Any(c=>c.Compiled==null||c.Draft.DatasetVersion!=primary.Draft.DatasetVersion))throw new InvalidDataException("Lô phải dùng cùng baseline đã chốt.");}
        var start=await commands.Start(p,confirmedId,freshAttempt,deadline);var school=await schools.Load(p);
        var input=new EngineInput(start.Job.TenantId,start.Data.Data,start.Confirmed,school,school.Hash){HistorySnapshot=await SupportHistory(p,school.AcademicYear,start.Data.Data.Teachers.Select(t=>t.Id).ToArray()),BatchCommands=batch.ToArray(),Canonical=CanonicalProjection.Build(start.Job.TenantId,start.Confirmed.Draft.DatasetVersion.DatasetId,start.Confirmed.Draft.DatasetVersion.DatasetId,start.Data.Data,school),Budget=limits};
        EngineRunner.Prepare(input);foreach(var c in batch){if(c.Draft.DatasetVersion!=input.Command.Draft.DatasetVersion||c.Compiled==null)throw new InvalidDataException("Lô phải có cùng baseline và bản chốt biên dịch.");EngineRunner.Prepare(input with{Command=c,Canonical=null});}string json=DataJson.Write(input);string hash=DataJson.Hash(json);
        await using var db=await factory.CreateDbContextAsync();
        var row=await db.SearchJobs.SingleAsync(j=>j.Id==start.Job.Id&&j.TenantId==start.Job.TenantId&&j.UserId==start.Job.UserId);
        if(row.InputProtected!="") {if(row.InputHash!=hash||row.PolicyHash!=school.Hash)throw new AccessDeniedException();}
        else {
            await resources.ValidateInput(p,row.DataRevision);await commands.LoadConfirmed(p,confirmedId);
            row.PolicyHash=school.Hash;row.InputHash=hash;row.InputProtected=Protector(row).Protect(json);
            await db.SaveChangesAsync();
        }
        return new(row.Id,confirmedId,start.Confirmed.ContentHash);
    }
    internal static ClaimsPrincipal Principal(SearchJob j)=>new(new ClaimsIdentity(new[]{new Claim("uid",j.UserId.ToString()),new Claim("sid",j.SessionId.ToString())},"worker"));
    internal async Task<SearchJob> Authorized(ClaimsPrincipal p,Guid id)
    {
        await resources.Progress(p,id);var g=await resources.Require(p,Feature.Search);await using var db=await factory.CreateDbContextAsync();
        var j=await db.SearchJobs.AsNoTracking().SingleAsync(x=>x.Id==id&&x.TenantId==g.TenantId&&x.UserId==g.UserId&&x.SessionId==g.SessionId);
        var bound=j.InputProtected==""?null:LoadInput(j);
        var confirmed=await commands.LoadConfirmed(p,bound?.Command.ConfirmedCommandId??j.RequestId);
        if(bound!=null)foreach(var c in bound.BatchCommands){var live=await commands.LoadConfirmed(p,c.ConfirmedCommandId);if(live.ContentHash!=c.ContentHash)throw new AccessDeniedException("Bản chốt trong lô đã đổi.");}if(confirmed.ContentHash==""||(await schools.Load(p)).Hash!=j.PolicyHash)throw new AccessDeniedException("Cấu hình hoặc bản chốt đã đổi.");return j;
    }
    public async Task<(NormalizedData Data,ConfirmedCommand Command)> ForResume(ClaimsPrincipal user,Guid id)
    {
        var row=await Authorized(user,id);var input=LoadInput(row);return (input.Snapshot,input.Command);
    }
    public async Task<Guid?> LatestAvailable(ClaimsPrincipal user)
    {
        try{
            var grant=await resources.Require(user,Feature.Search);
            await using var db=await factory.CreateDbContextAsync();
            var id=await db.SearchJobs.AsNoTracking().Where(j=>j.TenantId==grant.TenantId&&j.UserId==grant.UserId&&j.SessionId==grant.SessionId&&j.InputProtected!=""&&j.State!="STALE").OrderByDescending(j=>j.CreatedUtcTicks).Select(j=>(Guid?)j.Id).FirstOrDefaultAsync();
            if(id.HasValue)await Authorized(user,id.Value);
            return id;
        }catch(AccessDeniedException){return null;}
    }
    public async Task<JobView> Progress(ClaimsPrincipal p,Guid id)
    {
        var view=await resources.Progress(p,id);await using var db=await factory.CreateDbContextAsync();
        if(await db.SearchJobs.AnyAsync(j=>j.Id==id&&j.InputProtected==""))return view;
        var row=await Authorized(p,id);long now=DateTimeOffset.UtcNow.UtcTicks;
        if(row.State=="QUEUED" && now>=row.EffectiveDeadline())
            await db.SearchJobs.Where(j=>j.Id==id&&j.State=="QUEUED").ExecuteUpdateAsync(s=>s.SetProperty(j=>j.State,"TIMEOUT").SetProperty(j=>j.FinishedUtcTicks,now));
        return await resources.Progress(p,id);
    }
    public async Task<bool> Stop(ClaimsPrincipal p,Guid id)
    {
        var view = await resources.Progress(p,id);
        await using var db = await factory.CreateDbContextAsync();
        var job = db.SearchJobs.Where(j=>j.Id==id);
        if (await job.AnyAsync(j=>j.InputProtected=="")) {
            if (view.State is not ("RUNNING" or "QUEUED")) return view.State=="STOPPED";
            await resources.Finish(p,id,"STOPPED",view.Nodes);
            return true;
        }
        await Authorized(p,id);
        // The claim and completion transitions race this conditional write. Its row count
        // distinguishes an accepted stop from a completed job without overwriting the winner.
        var now=DateTimeOffset.UtcNow.UtcTicks;
        var changed=await job.Where(j=>j.State=="QUEUED" || j.State=="RUNNING")
            .ExecuteUpdateAsync(s=>s.SetProperty(j=>j.StopRequested,true)
                .SetProperty(j=>j.FinishedUtcTicks,j=>j.State=="QUEUED"?now:j.FinishedUtcTicks)
                .SetProperty(j=>j.State,j=>j.State=="QUEUED"?"STOPPED":j.State));
        return changed>0 || await job.AnyAsync(j=>j.State=="STOPPED" && j.StopRequested);
    }
    public async Task<CommandSearchResult> Result(ClaimsPrincipal p,Guid id)
    {
        var job=await Authorized(p,id);var confirmed=await commands.LoadConfirmed(p,LoadInput(job).Command.ConfirmedCommandId);
        EngineResult? result=job.ResultProtected==""?null:DataJson.Read<EngineResult>(Protector(job).Unprotect(job.ResultProtected));
        if(result!=null&&(result.ConfirmedHash!=confirmed.ContentHash||result.PolicyHash!=job.PolicyHash||result.DatasetHash!=confirmed.Draft.DatasetVersion.NormalizedHash))throw new InvalidDataException("Kết quả không khớp snapshot đã chốt.");
        if(result!=null){
            var input=LoadInput(job);if(input.BatchCommands.Length>0 && result.Batch==null && result.Alternatives.Length>0)
                throw new InvalidDataException("Phương án thiếu danh sách nguyện vọng đã chọn.");
            if(result.Batch!=null)BatchWishOptimizer.Recheck(input,result.Batch);
            var context=new ValidationContext(input.TenantId,input.Snapshot,input.Command,input.School);
            foreach(var candidate in result.Alternatives)CandidateReview.Verify(input,context,candidate);
            if(result.Batch==null&&job.State!="RUNNING"&&job.State!="QUEUED"){
                var baseline=PlanValidator.Check(context,PlanValidator.Document(context,[],SchoolVerifier.Original(input.Snapshot,input.Command.Draft.Scope.Weeks.Single())));
                int soft=baseline.Requirements.Where(x=>x.Strength=="soft").Sum(x=>x.After*x.Weight!.Value);
                string outcome=result.Alternatives.Length>0?"FEASIBLE_FOR_REVIEW":baseline.Valid&&soft==0?"NO_CHANGE_NEEDED":baseline.Valid?"NO_IMPROVEMENT_FOUND":"NO_FEASIBLE_FOUND";
                result=result with{BaselineFeasible=baseline.Valid,BaselineSoftPenalty=soft,Outcome=outcome}; // original engine flags have no authority over the displayed baseline conclusion
            }
            if(result.Batch is { AllWeeksValid:true, Weeks.Length:1 } group && group.Weeks[0].Search is {} week){
                // Only promote a complete, independently replayed week. Retain the original job binding.
                result=result with{Alternatives=week.Alternatives,Outcome=week.Outcome,BaselineFeasible=week.BaselineFeasible,BaselineSoftPenalty=week.BaselineSoftPenalty};
            }
            await Authorized(p,id); // a revocation/data change during validation must also win
        }
        // Keep the compatibility response, including truthful termination even if best feasible exists.
        string Display(Slot? t)=>t==null?"":$"Thứ {t.Day} {(t.Session=="AM"?"sáng":"chiều")} tiết {t.Period}";
        var actions=result?.Alternatives.FirstOrDefault()?.Steps.Select(a=>new SearchAction(a.Step,a.Action,a.LessonId,a.TeacherId,a.ClassId,a.SubjectId,Display(a.From),Display(a.To))).ToArray()??[];
        return new(job.Id,confirmed.ConfirmedCommandId,confirmed.ContentHash,job.State,job.Nodes,[],actions){Search=result,GroupRules=LoadInput(job).BatchCommands.SelectMany(c=>c.Draft.Constraints).ToArray()};
    }
    internal EngineInput LoadInput(SearchJob job)
    {
        var json=Protector(job).Unprotect(job.InputProtected);if(DataJson.Hash(json)!=job.InputHash)throw new InvalidDataException("Hash đầu vào job sai.");
        var input=DataJson.Read<EngineInput>(json);
        if(input.TenantId!=job.TenantId||input.Command.ConfirmedBy!=job.UserId||input.Command.Draft.DatasetVersion.Revision!=job.DataRevision||input.School.Hash!=job.PolicyHash)throw new InvalidDataException("Ngữ cảnh job không khớp.");
        return input;
    }
    public async Task<PlanValidationReport> ValidatePlan(ClaimsPrincipal p,Guid id,string planId)
    {
        var result=await Result(p,id);var candidate=result.Search?.Alternatives.SingleOrDefault(x=>x.Id==planId)??throw new AccessDeniedException();
        return candidate.Validation!; // Result has independently recomputed and compared this exact immutable receipt.
    }
    public async Task<OfficialGateDecision> OfficialGate(ClaimsPrincipal p,Guid id,string planId)
    {
        var report=await ValidatePlan(p,id,planId);var result=await Result(p,id);
        return ValidationReceipt.ClosedGate(report,result.Search?.Conclusion??"ERROR");
    }
    // Compatibility endpoint: waits for a separately hosted worker; never executes search on the HTTP request.
    public async Task<CommandSearchResult> Run(ClaimsPrincipal p,Guid confirmedId,CancellationToken ct)
    {
        var accepted=await Enqueue(p,confirmedId);
        using var timer=new PeriodicTimer(TimeSpan.FromMilliseconds(150));
        while(await timer.WaitForNextTickAsync(ct)) {var progress=await Progress(p,accepted.JobId);if(progress.State is not("QUEUED" or "RUNNING" or "STOPPING"))return await Result(p,accepted.JobId);}
        throw new OperationCanceledException(ct);
    }
}
