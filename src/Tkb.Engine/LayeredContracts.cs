using Tkb.Data;
namespace Tkb.Engine;
public sealed record SearchScope(int VariableLessons,int Teachers,int Classes,int Rooms,int FixedLessons,int Blocks,int Expansion,int K,string[] VariableLessonIds,string[] UnverifiedDimensions);
public sealed record SearchProof(SearchScope Scope,bool Exhausted,bool FeasibleWithinScope,long Leaves,string ModelHash);
public sealed record PhaseEntry(string Phase,int AtNode,double Seconds,int K,int VariableLessons);
public sealed record SolverEvidence(string SolverVersion,int Seed,string CanonicalHash,string WishHash,long RuleSetVersion,long CalendarVersion,string CacheKey,double? FirstFeasibleSeconds,long ManagedPeakBytes,long ProcessPeakBytes,int ValidatorRejected,SearchScope Scope,SearchProof[] Proofs,long[] BestObjective,string[] Phases) { public DatasetVersion? BaselineVersion {get;init;} public long WishRevision {get;init;} public string CompilerVersion {get;init;}=""; [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? MissingData{get;init;} public RegionalAttempt[] RegionalAttempts {get;init;}=[]; public string? FallbackReason {get;init;} public LayeredSolver.ChainEvidence? Chain {get;init;} public PhaseEntry[] PhaseEntries {get;init;}=[]; public Dictionary<string,int> Rejections {get;init;}=new(); }
public sealed record MetricVector(int Gaps,int TeachingSessions,int SinglePeriodSessions,int NoonBridges,int SoftAvoidViolations,int ConsecutiveOverload,int? TravelBurden);
public sealed record MetricChange(string TeacherId,bool Requested,MetricVector Before,MetricVector After);
public static class CandidateSemantics {
 public static MetricChange[] Metrics(Tkb.Data.NormalizedData data,Tkb.Data.CommandDraft draft,SchoolConfiguration school,LessonPlacement[] next){
  var old=SchoolVerifier.Original(data,draft.Scope.Weeks.Single());var outcomes=SchoolVerifier.Requirements(draft,old,next).Concat(SchoolVerifier.StandingOutcomes(school,draft.Scope.Weeks.Single(),old,next)).ToArray();
  return SchoolVerifier.Impacts(data,draft,school,next).Select(p=>new MetricChange(p.TeacherId,p.Requested,
   Vector(p.Before,outcomes.Where(r=>r.TeacherId==p.TeacherId&&r.Strength=="soft"&&r.Type=="AVOID_SLOT").Sum(r=>r.Before)),
   Vector(p.After,outcomes.Where(r=>r.TeacherId==p.TeacherId&&r.Strength=="soft"&&r.Type=="AVOID_SLOT").Sum(r=>r.After)))).ToArray();
 }
 static MetricVector Vector(PersonMetrics m,int soft)=>new(m.Gaps,m.TeachingSessions,m.SingleSessions,m.LunchBridges,soft,Math.Max(0,m.MaxRun-4),null);
 public static string Label(PlanValidationReport report){
  if(!report.Valid||report.Requirements.Any(r=>r.Strength=="hard"&&r.After>0))return "REJECTED";
  if(report.Requirements.Any(r=>r.Strength=="soft"&&r.After>0))return "PARTIAL_SOFT_PROGRESS";
  return report.Impacts.Any(SwapBenefit.HelpsColleague)?"REQUEST_MET_MUTUAL_BENEFIT":"REQUEST_MET_NO_HARM";
 }
}

/// Week totals calculated from independently validated before/after teacher schedules.
public sealed record SwapBenefit(int ColleaguesHelped,int FewerGaps,int FewerSingleSessions)
{
 public static SwapBenefit From(TeacherImpact[] impacts) => new(
     impacts.Count(HelpsColleague),
     impacts.Sum(p=>p.Before.Gaps-p.After.Gaps),
     impacts.Sum(p=>p.Before.SingleSessions-p.After.SingleSessions));

 internal static bool HelpsColleague(TeacherImpact p) =>
     !p.Requested && (p.After.Gaps<p.Before.Gaps ||
         p.After.TeachingSessions<p.Before.TeachingSessions ||
         p.After.SingleSessions<p.Before.SingleSessions ||
         p.After.LunchBridges<p.Before.LunchBridges || p.SoftAfter<p.SoftBefore ||
         p.SoftAvoidAfter<p.SoftAvoidBefore || Math.Max(0,p.After.MaxRun-4)<Math.Max(0,p.Before.MaxRun-4));
}
