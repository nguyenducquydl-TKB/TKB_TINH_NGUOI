using Tkb.Data;
namespace Tkb.Engine;
public sealed record EngineIssue(string Code, string LessonId, string Location, string Message);
public sealed class EngineInputException(EngineIssue[] issues) : Exception(string.Join("\n", issues.Take(30).Select(x => $"{x.Code} {x.Location}: {x.Message}")))
{
    public EngineIssue[] Issues { get; } = issues;
}
public sealed record ConstraintOutcome(Guid ConstraintId, string Type, string TeacherId, string Strength, int? Weight, int Before, int After);
public sealed record PersonMetrics(int Lessons, int Score, int Gaps, int SingleSessions, int LunchBridges, int LongGapRuns, int SplitDays, int MaxRun, int TeachingSessions, int TeachingDays, int MaxGapRun, int SaturdayLessons);
public sealed record TeacherImpact(string TeacherId, bool Requested, PersonMetrics Before, PersonMetrics After, int ScoreIncrease, int MovedLessons, int SoftBefore=0, int SoftAfter=0, int SoftAvoidBefore=0, int SoftAvoidAfter=0);
public sealed record LessonPlacement(string LessonId, string TeacherId, string ClassId, string SubjectId, int Week, int Day, string Session, int Period);
public sealed record PlanStep(int Step, string Action, string LessonId, string TeacherId, string ClassId, string SubjectId, Slot? From, Slot? To);

public sealed record ValidationContext(Guid TenantId, NormalizedData Snapshot, ConfirmedCommand Command, SchoolConfiguration School);
public sealed record PlanDocument(string Schema, Guid TenantId, DatasetVersion DatasetVersion, string CommandHash, string PolicyHash, string SnapshotHash, PlanStep[] Steps, LessonPlacement[] Placements);
public sealed record ValidationBinding(Guid TenantId, DatasetVersion DatasetVersion, string CommandHash, string PolicyHash, string PlanHash, string ValidatorVersion, string SnapshotHash);
public sealed record PlanValidationReport(ValidationBinding Binding, bool Valid, EngineIssue[] Findings, TeacherImpact[] Impacts, ConstraintOutcome[] Requirements, string[] Coverage)
{
    public IndependentReport? Independent{get;init;}
    public string ReportHash => DataJson.Hash(DataJson.Write(new { Binding,Valid,Findings,Impacts,Requirements,Coverage,Independent }));
}
