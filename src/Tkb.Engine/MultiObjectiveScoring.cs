using Tkb.Data;
namespace Tkb.Engine;

public sealed record ObjectiveVector(long[] Vector, long? HistoryMax, long? HistoryProduct, long[] HistoryVector, long[] InconvenienceVector);

/// <summary>Research-only, versioned objectives; never converts an unobserved historical count to zero.</summary>
public static class MultiObjectiveScoring
{
    public const string Version = "tkb.objectives.ab.v1";
    public static readonly string[] InconvenienceOrder = ["Gaps", "TeachingSessions", "TeachingDays", "SingleSessions", "LunchBridges", "LongGapRuns", "SplitDays", "MaxGapRun", "ConsecutiveOverload", "SaturdayLessons", "StandingSoftUnmet"];

    public static int[] Priorities(EngineInput input, ConfirmedCommand[] commands) => commands.SelectMany(c => c.Compiled?.Rules ?? [])
        .Where(r => r.Strength == "SOFT").Select(r => r.Priority ?? 1)
        .Concat(SchoolVerifier.Standing(input.School, commands[0].Draft.Scope.Weeks.Single()).Where(r => r.Strength == "soft").Select(r => r.Weight ?? 1))
        .Distinct().OrderDescending().ToArray();

    public static long[] SoftViolations(PlanValidationReport report, int[] priorities) => priorities
        .Select(p => report.Requirements.Where(r => r.Strength == "soft" && (r.Weight ?? 1) == p).Sum(r => (long)Math.Max(0, r.After))).ToArray();

    public static ObjectiveVector ObjectiveA(EngineInput input, ConfirmedCommand[] commands, LessonPlacement[] next, PlanValidationReport report)
    {
        var baseline = SchoolVerifier.Original(input.Snapshot, commands[0].Draft.Scope.Weeks.Single());
        return new([Hard(report), .. SoftViolations(report, Priorities(input, commands)), CountMoved(baseline, next),
            report.Impacts.Count(p => p.MovedLessons > 0), SlotDistance(input.School.AllowedSlots, baseline, next)], null, null, [], Inconvenience(report));
    }

    public static ObjectiveVector ObjectiveB(EngineInput input, LessonPlacement[] next, PlanValidationReport report)
    {
        var history = input.HistorySnapshot;
        var teachers = input.Snapshot.Teachers.Select(t => t.Id).Order(StringComparer.Ordinal).ToArray();
        if (!history.Complete || history.TenantId != input.TenantId || history.SchoolYearId != input.School.AcademicYear ||
            history.Teachers.Select(t => t.TeacherId).Distinct().Count() != history.Teachers.Length ||
            teachers.Except(history.Teachers.Select(t => t.TeacherId), StringComparer.Ordinal).Any() ||
            history.Teachers.Any(t => t.MovedLessons < 0 || t.AppliedRounds < 0 || t.RequestsMet < 0))
            throw new InvalidDataException("B cần lịch sử FULL được chứng thực cho đúng tenant/năm học và mọi GV trong snapshot.");
        var counts = history.Teachers.ToDictionary(t => t.TeacherId, StringComparer.Ordinal);
        var deltas = report.Impacts.ToDictionary(p => p.TeacherId, StringComparer.Ordinal);
        var cumulative = teachers.Select(t => checked(counts[t].MovedLessons + (deltas.TryGetValue(t, out var delta) ? delta.MovedLessons : 0L))).OrderDescending().ToArray();
        long product = teachers.Sum(t => checked(counts[t].MovedLessons * (deltas.TryGetValue(t, out var delta) ? (long)delta.MovedLessons : 0L)));
        long maximum = cumulative.FirstOrDefault();
        // HARD/per-person protection already gate every candidate. After history, compare each
        // allowed current inconvenience metric as a descending per-person vector; no hidden weights.
        var inconvenience = Inconvenience(report);
        var baseline = SchoolVerifier.Original(input.Snapshot, input.Command.Draft.Scope.Weeks.Single());
        return new([Hard(report), maximum, product, .. cumulative, .. inconvenience, CountMoved(baseline, next),
            report.Impacts.Count(p => p.MovedLessons > 0), SlotDistance(input.School.AllowedSlots, baseline, next)], maximum, product, cumulative, inconvenience);
    }

    public static long[] Inconvenience(PlanValidationReport report)
    {
        var metrics = report.Impacts.Select(p => new long[] { p.After.Gaps, p.After.TeachingSessions, p.After.TeachingDays,
            p.After.SingleSessions, p.After.LunchBridges, p.After.LongGapRuns, p.After.SplitDays, p.After.MaxGapRun,
            Math.Max(0, p.After.MaxRun - 4), p.After.SaturdayLessons, p.SoftAfter }).ToArray();
        return Enumerable.Range(0, InconvenienceOrder.Length).SelectMany(i => metrics.Select(m => m[i]).OrderDescending()).ToArray();
    }

    static long Hard(PlanValidationReport report) => report.Requirements.Where(r => r.Strength == "hard").Sum(r => (long)Math.Max(0, r.After));
    public static int CountMoved(LessonPlacement[] before, LessonPlacement[] after)
    {
        var next = after.ToDictionary(l => l.LessonId, StringComparer.Ordinal);
        return before.Count(l => l.Week != next[l.LessonId].Week || l.Day != next[l.LessonId].Day || l.Session != next[l.LessonId].Session || l.Period != next[l.LessonId].Period);
    }
    public static long SlotDistance(Slot[] slots, LessonPlacement[] before, LessonPlacement[] after)
    {
        var rank = slots.Distinct().OrderBy(s => s.Day).ThenBy(s => s.Session, StringComparer.Ordinal).ThenBy(s => s.Period)
            .Select((s, i) => (s, i)).ToDictionary(x => x.s, x => x.i);
        var old = before.ToDictionary(l => l.LessonId, StringComparer.Ordinal);
        return after.Sum(l => (long)Math.Abs(rank[new(l.Day, l.Session, l.Period)] - rank[new(old[l.LessonId].Day, old[l.LessonId].Session, old[l.LessonId].Period)]));
    }
    public static string Fingerprint(LessonPlacement[] placements) => DataJson.Hash(string.Join("|", placements.OrderBy(l => l.LessonId, StringComparer.Ordinal)
        .Select(l => $"{l.LessonId}:{l.Week}:{l.Day}:{l.Session}:{l.Period}")));
}
