using System.Text.Json.Serialization;
using Tkb.Data;
using TKBTinhNguoi;
namespace Tkb.Engine;

public sealed record EngineInput(Guid TenantId, NormalizedData Snapshot, ConfirmedCommand Command, SchoolConfiguration School, string PolicyHash) {
 public const string CurrentPayloadSchema="tkb.engine-input.v2";
 public string PayloadSchema {get;init;}=CurrentPayloadSchema;
 public string EngineId {get;init;}="CSP";
 public string EngineVersion {get;init;}=LayeredSolver.Version;
 public SupportCount[] SupportHistory {get;init;}=[]; public SupportHistorySnapshot HistorySnapshot {get;init;}=SupportHistorySnapshot.Unknown; public ConfirmedCommand[] BatchCommands {get;init;}=[]; public CanonicalTimetable? Canonical {get;init;} public SearchLimits? Budget {get;init;}
}
public sealed record EngineCandidate(string Id, SearchEvaluation Objective, TeacherImpact[] Impacts,
    ConstraintOutcome[] Requirements, PlanStep[] Steps, LessonPlacement[] Placements, string[] Checks)
{
    public string SearchStyle {get;init;}="";
    public string FinalMapHash {get;init;}="";
    public string Classification {get;init;}="UNCLASSIFIED";
    public MetricChange[] Metrics {get;init;}=[];
    public long[] LexicographicObjective {get;init;}=[];
    public string[] MovedLessonIds {get;init;}=[];
    public ConstraintOutcome[] UnfulfilledSoftRules => Requirements.Where(r=>r.Strength=="soft"&&r.After>0).ToArray();
    public string PlanHash { get; init; } = "";
    public PlanValidationReport? Validation { get; init; }
    public int SearchDepth { get; init; }
    [JsonIgnore] public OptimizationResult? RawResult { get; init; }
}
public sealed record EngineResult(string Termination, string Outcome, int Nodes, double ElapsedSeconds,
    int MaxDepthReached, bool BaselineFeasible, EngineCandidate[] Alternatives, string PolicyHash,
    string DatasetHash, string ConfirmedHash) {
    public string? FailureDetail {get;init;}
    public SearchDiagnostic? Diagnostic {get;init;}
    public string ActualEngineId {get;init;}="CSP";
    public string ActualEngineVersion {get;init;}=LayeredSolver.Version;
    public BatchSearchReport? Batch {get;init;}
    public string Schema { get; init; } = "tkb.search.v2";
    public int BaselineSoftPenalty {get;init;}
    public string Conclusion => Termination=="SCOPE_EXHAUSTED"&&InfeasibilityProven?"INFEASIBLE_WITHIN_SCOPE":SearchConclusions.Decide(Termination, Alternatives.Length>0, Outcome);
    public bool GlobalOptimalityProven => false;
    public SolverEvidence? Evidence {get;init;}
    public string SolverStatus {get;init;}="UNKNOWN";
    public string StopReason => Termination;
    public string ValidationStatus => Alternatives.Length>0&&Alternatives.All(a=>a.Validation?.Valid==true)?"VALID":"NO_VALIDATED_CANDIDATE";
    public bool HardRequirementsSatisfied => BaselineFeasible||Alternatives.Any(a=>a.Requirements.Where(r=>r.Strength=="hard").All(r=>r.After==0));
    public bool RequestSatisfied => BaselineFeasible&&BaselineSoftPenalty==0||Alternatives.Any(a=>a.Requirements.All(r=>r.After==0));
    public bool ScopedOptimalityProven => SolverStatus=="OPTIMAL"&&Evidence?.Proofs.LastOrDefault()?.Exhausted==true;
    public bool InfeasibilityProven => SolverStatus=="INFEASIBLE"&&Evidence?.Proofs.LastOrDefault() is {Exhausted:true,FeasibleWithinScope:false};
    public SearchAdvice[] Advice => Alternatives.Length==0 ? SearchConclusions.Advice(Termination,Outcome) : [];
}
