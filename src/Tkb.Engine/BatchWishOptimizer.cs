using System.Diagnostics;
using Tkb.Data;
using TKBTinhNguoi;
namespace Tkb.Engine;
public sealed record SupportCount(string TeacherId,long AppliedRounds,long MovedLessons,long RequestsMet);
public sealed record SupportLedgerEntry(Guid VersionId,string SchoolYearId,SupportCount[] Teachers);
public sealed record SupportHistorySnapshot(string SchoolYearId,string Coverage,Guid[] VersionIds,SupportCount[] Teachers,string Source)
{
 public string[] UnknownTeacherIds {get;init;}=[];
 public string TrackingStart {get;init;}="RC14";
 public Guid TenantId {get;init;}
 public string CompletenessAttestation {get;init;}="";
 public string ScopeVersion {get;init;}="tkb.support.scope.v1";
 public static SupportHistorySnapshot Unknown=>new("","UNKNOWN",[],[],"SUPPORT_LEDGER_V1");
 public bool Complete=>Coverage=="FULL"&&UnknownTeacherIds.Length==0&&TenantId!=Guid.Empty&&SchoolYearId.Length>0&&CompletenessAttestation.Length>0;
 public long? ObservedMovedLessons(string teacherId)=>Teachers.SingleOrDefault(t=>t.TeacherId==teacherId)?.MovedLessons;
 public static SupportHistorySnapshot FromLedger(IEnumerable<SupportLedgerEntry> source,string schoolYearId,string[] currentTeacherIds)
 {
  var entries=source.Where(x=>x.SchoolYearId==schoolYearId).ToArray();
  foreach(var group in entries.GroupBy(x=>x.VersionId))
   if(group.Select(x=>DataJson.Write(x)).Distinct(StringComparer.Ordinal).Count()>1)throw new InvalidDataException("SUPPORT_LEDGER_V1: một VersionId có nội dung ledger khác nhau.");
  var unique=entries.GroupBy(x=>x.VersionId).Select(x=>x.First()).OrderBy(x=>x.VersionId).ToArray();
  foreach(var entry in unique)if(entry.VersionId==Guid.Empty||entry.Teachers.GroupBy(t=>t.TeacherId).Any(g=>g.Count()>1)||entry.Teachers.Any(t=>string.IsNullOrWhiteSpace(t.TeacherId)||t.AppliedRounds<0||t.MovedLessons<0||t.RequestsMet<0))throw new InvalidDataException("SUPPORT_LEDGER_V1: record không hợp lệ.");
  var teachers=unique.SelectMany(x=>x.Teachers).GroupBy(x=>x.TeacherId).Select(g=>new SupportCount(g.Key,g.Sum(x=>x.AppliedRounds),g.Sum(x=>x.MovedLessons),g.Sum(x=>x.RequestsMet))).OrderBy(x=>x.TeacherId,StringComparer.Ordinal).ToArray();
  var unknown=currentTeacherIds.Except(teachers.Select(x=>x.TeacherId),StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
  return new(schoolYearId,unique.Length==0?"UNKNOWN":"COVERAGE_PARTIAL",unique.Select(x=>x.VersionId).ToArray(),teachers,"SUPPORT_LEDGER_V1"){UnknownTeacherIds=unknown,TrackingStart="RC14"};
 }
}
public sealed record BatchPolicy(string Version="tkb.batch.maxmin.v2",int Scale=10000);
public sealed record RequestQuality(Guid CommandId,Guid RuleId,string TeacherId,string Strength,int Priority,int Before,int After,int? FulfilmentUnits,bool Met,string Normalization);
public sealed record BatchDependency(Guid Left,Guid Right,int Week,string Reason);
public sealed record BatchWeekResult(int Week,string Status,string[] ConflictCommandIds,EngineResult? Search,ConfirmedCommand? Composite,RequestQuality[] Quality,string Error);
public sealed record BatchSearchReport(string Version,string Policy,string BaselineHash,string InputHash,BatchWeekResult[] Weeks,BatchDependency[] Dependencies,string[] Limitations,double ElapsedSeconds) {
 public bool AllWeeksValid=>Weeks.Length>0&&Weeks.All(w=>w.Status=="VALID_SOLUTION");
}
public static class BatchWishOptimizer {
 public const string Version="tkb.batch.v2";
 // Conservative resource graph: all requests in one week are connected by school-wide
 // no-harm/disruption constraints. Different weeks never share a placement decision.
 public static BatchDependency[] Dependencies(ConfirmedCommand[] commands)=>commands.SelectMany((a,i)=>commands.Skip(i+1).SelectMany(b=>a.Draft.Scope.Weeks.Intersect(b.Draft.Scope.Weeks).Select(w=>new BatchDependency(a.ConfirmedCommandId,b.ConfirmedCommandId,w,"Shared school-wide no-harm and disruption constraints")))).ToArray();
 public static ConfirmedCommand Composite(EngineInput input,ConfirmedCommand[] commands){
  var sorted=commands.OrderBy(c=>c.ConfirmedCommandId).ToArray();var constraints=new List<CommandConstraint>();string text="";
  foreach(var c in sorted){int offset=text.Length;text+=c.Draft.SourceText+"\n";foreach(var r in c.Draft.Constraints)constraints.Add(r with{ConstraintId=new Guid(Convert.FromHexString(DataJson.Hash(c.ConfirmedCommandId+"|"+r.ConstraintId)[..32])),EvidenceStart=r.EvidenceStart+offset});}
  var d=sorted[0].Draft with{SourceText=text,DecisionSourceHash=DataJson.Hash(text),DecisionHash=DataJson.Hash(DataJson.Write(sorted.Select(c=>c.ContentHash))),Suggestions=[],Constraints=constraints.ToArray(),TeacherIds=sorted.SelectMany(c=>c.Draft.TeacherIds).Distinct().Order().ToArray(),Mode="BATCH_COMPOSITE_INTERNAL"};
  d=CommandRules.Validate(d,input.Snapshot,resourcesVerified:true);if(!d.CanConfirm)throw new InvalidDataException("BATCH_INTENT_CONFLICT: "+string.Join("; ",d.UnresolvedQuestions.Select(q=>q.Code)));
  // Derived execution envelope, not a new user confirmation. Original confirmation hashes remain in batch input.
  var c0=sorted[0] with{Draft=d,Compiled=WishCompiler.Compile(d),ContentHash=""};return c0 with{ContentHash=DataJson.Hash(DataJson.Write(c0))};
 }
 public static RequestQuality[] Quality(EngineInput input,ConfirmedCommand[] commands,LessonPlacement[] next,BatchPolicy policy){
  var rows=new List<RequestQuality>();foreach(var c in commands){var ctx=new ValidationContext(input.TenantId,input.Snapshot,c,input.School);var old=SchoolVerifier.Original(input.Snapshot,c.Draft.Scope.Weeks.Single());var before=IndependentVerifier.Check(ctx,old);var after=IndependentVerifier.Check(ctx,next);
   foreach(var p in after.Predicates){var r=c.Compiled!.Rules.SingleOrDefault(r=>r.RuleId==p.RuleId);if(r==null)continue;var b=before.Predicates.Single(x=>x.RuleId==p.RuleId);int deficit=Math.Max(0,b.Actual-b.Target),remaining=Math.Max(0,p.Actual-p.Target);int? normalized=deficit>0?(int)Math.Clamp((long)(deficit-remaining)*policy.Scale/deficit,0,policy.Scale):null;
    rows.Add(new(c.ConfirmedCommandId,p.RuleId,p.TeacherId,p.Strength,r.Priority??1,b.Actual,p.Actual,normalized,p.Met,deficit>0?"floor(scale * max(0, baselineDeficit - remainingDeficit) / baselineDeficit)":"RAW_ONLY: baseline deficit is zero"));
   }}return rows.ToArray();
 }
 static long[] Objective(EngineInput input,ConfirmedCommand[] commands,LessonPlacement[] next,PlanValidationReport report,BatchPolicy policy,bool regional=false){
  var quality=Quality(input,commands,next,policy);var objective=new List<long>();
  foreach(int priority in quality.Where(q=>q.Strength=="SOFT").Select(q=>q.Priority).Distinct().OrderDescending()){
   var group=quality.Where(q=>q.Strength=="SOFT"&&q.Priority==priority).ToArray();
   // First max-min improvement within confirmed priority. A baseline-satisfied rule has
   // no denominator and uses raw remaining violations, never fabricated percentages.
   objective.Add(group.Where(q=>q.FulfilmentUnits.HasValue).Select(q=>(long)policy.Scale-q.FulfilmentUnits!.Value).DefaultIfEmpty(0).Max());
   objective.Add(group.Where(q=>q.FulfilmentUnits==null).Sum(q=>(long)Math.Max(0,q.After-q.Before)));
   foreach(var waitGroup in commands.GroupBy(c=>c.ConfirmedAt.UtcDateTime.Date).OrderBy(g=>g.Key))objective.Add(group.Where(q=>waitGroup.Any(c=>c.ConfirmedCommandId==q.CommandId)).Sum(q=>(long)(q.FulfilmentUnits.HasValue?policy.Scale-q.FulfilmentUnits.Value:Math.Max(0,q.After-q.Before))));
  }
  if(regional){objective.Add(report.Impacts.Sum(p=>(long)p.MovedLessons));objective.Add(report.Impacts.Count(p=>p.MovedLessons>0));return objective.ToArray();}
  objective.Add(report.Impacts.Count(p=>p.MovedLessons>0));objective.Add(report.Impacts.Sum(p=>(long)p.MovedLessons));if(input.HistorySnapshot.Complete)objective.Add(checked(report.Impacts.Where(p=>p.MovedLessons>0).Sum(p=>checked(input.HistorySnapshot.Teachers.Single(h=>h.TeacherId==p.TeacherId).MovedLessons*p.MovedLessons))));return objective.ToArray();
 }
 public static BatchSearchReport Run(EngineInput input,ConfirmedCommand[] commands,SearchLimits budget,CancellationToken ct=default,Action<SearchObservation>? observe=null,Action<BatchSearchReport>? checkpoint=null){
  var clock=Stopwatch.StartNew();
  input=DataJson.Read<EngineInput>(DataJson.Write(input));commands=DataJson.Read<ConfirmedCommand[]>(DataJson.Write(commands));
  if(commands.Length is <2 or >20||commands.Select(c=>c.ConfirmedCommandId).Distinct().Count()!=commands.Length)throw new InvalidDataException("Lô cần 2–20 bản chốt khác nhau.");
  foreach(var c in commands){ct.ThrowIfCancellationRequested();if(c.Compiled==null||c.Draft.DatasetVersion!=input.Command.Draft.DatasetVersion)throw new InvalidDataException("Lô phải dùng cùng baseline và các predicate đã chốt.");EngineRunner.Prepare(input with{Command=c,Canonical=null,BatchCommands=[]});}
  var policy=new BatchPolicy();var weeks=new List<BatchWeekResult>();int remainingNodes=budget.Nodes;
  BatchSearchReport Report(BatchWeekResult[] rows)=>new(Version,policy.Version,input.Snapshot.NormalizedHash,DataJson.Hash(DataJson.Write(new{input.TenantId,input.Command.Draft.DatasetVersion,Commands=commands.Select(c=>c.ContentHash).Order().ToArray(),input.School.Hash,input.HistorySnapshot,budget,policy})),rows,Dependencies(commands),["Conservative one component per week; no independent component claim.","History coverage is explicit FULL/PARTIAL/UNKNOWN; missing history is never treated as zero.","Derived composite is for batch review only; no automatic approval/apply.","No cross-week recurring command splitting; each confirmed command must target one week."],clock.Elapsed.TotalSeconds);
  foreach(var group in commands.GroupBy(c=>c.Draft.Scope.Weeks.Single()).OrderBy(g=>g.Key)){
   var cs=group.ToArray();if(ct.IsCancellationRequested||clock.Elapsed.TotalSeconds>=budget.Seconds||remainingNodes<=0){weeks.Add(new(group.Key,ct.IsCancellationRequested?"CANCELLED":"TIME_BUDGET_EXHAUSTED",[],null,null,[],"Chưa chạy hết lô trong ngân sách chung."));continue;}
   ConfirmedCommand composite;try{composite=Composite(input,cs);}catch(InvalidDataException e){weeks.Add(new(group.Key,"INTENT_UNRESOLVED",[],null,null,[],e.Message));continue;}
   var merged=input with{Command=composite,Canonical=null,BatchCommands=[]};var prepared=EngineRunner.Prepare(merged);
   bool Verify(LessonPlacement[] next)=>cs.All(c=>IndependentVerifier.Check(new(input.TenantId,input.Snapshot,c,input.School),next).Acceptable);
   int seconds=(int)Math.Floor(budget.Seconds-clock.Elapsed.TotalSeconds);
   if(seconds<1 || ct.IsCancellationRequested){weeks.Add(new(group.Key,"TIME_BUDGET_EXHAUSTED",[],null,null,[],"Đã hết thời gian chung trước khi tìm tuần này."));continue;}
   void Publish(EngineCandidate[] best){
    if(checkpoint==null||best.Length==0)return;
    var first=best[0];var checkedWeek=new EngineResult("RUNNING","FEASIBLE_FOR_REVIEW",0,clock.Elapsed.TotalSeconds,0,false,best,input.School.Hash,input.Snapshot.NormalizedHash,composite.ContentHash);
    var partial=weeks.Append(new BatchWeekResult(group.Key,"VALID_SOLUTION",[],checkedWeek,composite,Quality(input,cs,first.Placements,policy),"")).ToList();
    foreach(var w in commands.Select(c=>c.Draft.Scope.Weeks.Single()).Distinct().Except(partial.Select(w=>w.Week)))partial.Add(new(w,"PENDING",[],null,null,[],"Chưa xét tuần này."));
    checkpoint(Report(partial.OrderBy(w=>w.Week).ToArray()));
   }
   var result=LayeredSolver.Run(prepared,budget with{Seconds=seconds,Nodes=remainingNodes},ct,observe,Publish,Verify,(next,report)=>Objective(input,cs,next,report,policy,budget.SolverMode is "HYBRID" or "REGIONAL"));
   result=result with{Diagnostic=SearchDiagnostics.Build(merged,result)};remainingNodes-=result.Nodes;
   var next=result.Alternatives.FirstOrDefault()?.Placements??SchoolVerifier.Original(input.Snapshot,group.Key);
   bool valid=Verify(next);string status=valid?"VALID_SOLUTION":result.Diagnostic.Status;
   weeks.Add(new(group.Key,status,result.InfeasibilityProven && status=="INFEASIBLE_IN_SCOPE"?cs.Select(c=>c.ConfirmedCommandId.ToString()).ToArray():[],result,composite,Quality(input,cs,next,policy),""));
  }
  return Report(weeks.ToArray());
 }
 public static void Recheck(EngineInput input,BatchSearchReport report){
  if(report.Version!=Version||report.Policy!=new BatchPolicy().Version||report.BaselineHash!=input.Snapshot.NormalizedHash||!report.Weeks.Select(w=>w.Week).Order().SequenceEqual(input.BatchCommands.SelectMany(c=>c.Draft.Scope.Weeks).Distinct().Order()))throw new InvalidDataException("Batch binding mismatch.");
  foreach(var week in report.Weeks){if(week.Search==null)continue;var cs=input.BatchCommands.Where(c=>c.Draft.Scope.Weeks.Contains(week.Week)).ToArray();var composite=Composite(input,cs);if(DataJson.Write(composite)!=DataJson.Write(week.Composite))throw new InvalidDataException("Batch composite altered.");
   foreach(var p in week.Search.Alternatives){var ctx=new ValidationContext(input.TenantId,input.Snapshot,composite,input.School);var checkedPlan=CandidateReview.Verify(input with{Command=composite},ctx,p,batchObjective:true);if(!p.LexicographicObjective.SequenceEqual(Objective(input,cs,p.Placements,checkedPlan,new(),input.Budget?.SolverMode is "HYBRID" or "REGIONAL")))throw new InvalidDataException("Batch objective altered.");if(cs.Any(c=>!IndependentVerifier.Check(new(input.TenantId,input.Snapshot,c,input.School),p.Placements).Acceptable))throw new InvalidDataException("Batch request failed independent verifier.");}
   var next=week.Search.Alternatives.FirstOrDefault()?.Placements??SchoolVerifier.Original(input.Snapshot,week.Week);if(week.Status=="VALID_SOLUTION"&&cs.Any(c=>!IndependentVerifier.Check(new(input.TenantId,input.Snapshot,c,input.School),next).Acceptable))throw new InvalidDataException("Batch success flag altered.");if(DataJson.Write(Quality(input,cs,next,new()))!=DataJson.Write(week.Quality))throw new InvalidDataException("Batch metrics altered.");
  }
 }
}
