using System.Diagnostics;
using TKBTinhNguoi;
using Tkb.Data;
namespace Tkb.Engine;

public sealed record ObjectiveBOptions(
    long[] SoftViolationCeilingByPriority,
    int AdditionalMovedLessons,
    int AdditionalAffectedTeachers,
    long AdditionalSlotDistance,
    string ConfigurationId);

public sealed record OperationalBurden(string TeacherId, long? ObservedAppliedMoves, long? HBefore, int Delta, long? HAfter, string Coverage);

public sealed record ObjectiveScorecard(
    string Policy,
    string Fingerprint,
    string Coverage,
    long[] SoftViolationsByPriority,
    long[] Vector,
    long? MaxHistoryPlusDelta,
    long? SumHistoryTimesDelta,
    long[] HistoricalBurdenVector,
    long[] CurrentInconvenienceVector,
    int AffectedTeachers,
    int MovedLessons,
    long SlotDistance,
    string[] TeacherDeltas,
    string[] Tradeoffs)
{
    public string PlanHash { get; init; } = "";
    public string ValidationReportHash { get; init; } = "";
    public TeacherImpact[] Impacts { get; init; } = [];
    public VerificationCoverage[] CoverageDetails { get; init; } = [];
    public string[] OriginalCommandReportHashes { get; init; } = [];
    public OperationalBurden[] HistoricalTeacherBurden { get; init; } = [];
}

public sealed record ObjectivePolicyRun(
    string Policy,
    string Status,
    string RawTermination,
    string RawSolverStatus,
    SearchScope? Scope,
    SearchProof[] Proofs,
    long[] BestObjective,
    int Nodes,
    double ElapsedSeconds,
    ObjectiveScorecard[] Scorecards,
    string Limitation)
{
    public double FinalRecheckMs { get; init; }
    public SolverEvidence? Evidence { get; init; }
}

public sealed record ObjectiveComparison(
    string Version,
    string InputHash,
    string BaselineFingerprint,
    SearchLimits TotalBudget,
    double PrepareMs,
    double TotalElapsedMs,
    ObjectivePolicyRun PolicyA,
    ObjectivePolicyRun PolicyB,
    ObjectiveScorecard[] DistinctCandidates,
    string HistoryCoverage,
    string[] Limitations);

public static class MultiObjectiveExperiment
{
    public const string Version = "tkb.objectives.ab.v1";
    public const double VerificationReserveFraction = 0.20;

    public static ObjectiveComparison Run(
        EngineInput source,
        SearchLimits totalBudget,
        ObjectiveBOptions? policyB,
        CancellationToken cancellation = default,
        Action<SearchObservation>? observe = null)
    {
        var wall = Stopwatch.StartNew();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(totalBudget.Seconds));
        var input = DataJson.Read<EngineInput>(DataJson.Write(source));
        policyB = policyB == null ? null : DataJson.Read<ObjectiveBOptions>(DataJson.Write(policyB));
        var commands = input.BatchCommands.Length > 0 ? input.BatchCommands : [input.Command];
        if (commands.Select(x => x.ConfirmedCommandId).Distinct().Count() != commands.Length)
            throw new InvalidDataException("Objective A/B nhận trùng ConfirmedCommandId.");
        if (!commands.Any(c => c.ConfirmedCommandId == input.Command.ConfirmedCommandId && c.ContentHash == input.Command.ContentHash) ||
            commands.Any(c => c.Draft.DatasetVersion != input.Command.Draft.DatasetVersion ||
                !c.Draft.Scope.Weeks.SequenceEqual(input.Command.Draft.Scope.Weeks)))
            throw new InvalidDataException("Objective A/B phải dùng cùng dataset/revision/tuần và gồm bản chốt chính.");
        if (commands.Length > 1) foreach (var confirmed in commands)
            EngineRunner.Prepare(input with { Command = confirmed, BatchCommands = [], Canonical = null });
        var command = commands.Length > 1 ? BatchWishOptimizer.Composite(input, commands) : input.Command;
        input = input with { Command = command, BatchCommands = [], Canonical = null };
        var prepared = EngineRunner.Prepare(input);
        double prepareMs = wall.Elapsed.TotalMilliseconds;
        int reserveSeconds = Math.Max(1, (int)Math.Ceiling(totalBudget.Seconds * VerificationReserveFraction));
        int availableSeconds = Math.Max(0, totalBudget.Seconds - reserveSeconds - (int)Math.Ceiling(wall.Elapsed.TotalSeconds));
        int firstSeconds = availableSeconds / 2;
        var baseline = SchoolVerifier.Original(input.Snapshot, input.Command.Draft.Scope.Weeks.Single());
        var baselineFingerprint = Fingerprint(baseline);
        string inputHash = DataJson.Hash(DataJson.Write(new
        {
            input.TenantId,
            input.Command.ContentHash,
            InputCommands = commands.Select(x => x.ContentHash).Order().ToArray(),
            input.Command.Draft.DatasetVersion,
            input.PolicyHash,
            input.HistorySnapshot,
            totalBudget,
            policyB,
            Version
        }));

        ObjectivePolicyRun a;
        if (cancellation.IsCancellationRequested)
            a = Skipped("A", "CANCELLED_BEFORE_A", "Đã nhận yêu cầu dừng trước khi tìm.");
        else if (firstSeconds < 1)
            a = Skipped("A", "BUDGET_EXHAUSTED_BEFORE_A", "Không còn ngân sách tìm sau prepare/reserve.");
        else
        {
            int aNodes = Math.Max(1, totalBudget.Nodes / 2);
            var aLimits = totalBudget with { Seconds = firstSeconds, Nodes = aNodes };
            var result = LayeredSolver.Run(prepared, aLimits, deadline.Token, observe,
                additionalValidity: placements => VerifyOriginalCommands(input, commands, placements),
                customObjective: (placements, report) => WithHash(ObjectiveA(input, commands, placements, report), placements));
            a = RecheckRun(input, commands, baseline, result, "A", []);
        }

        ObjectivePolicyRun b;
        string[] priorities = Priorities(input, commands);
        if (policyB == null)
            b = Skipped("B", "SKIPPED_NOT_CONFIGURED", "B cần ngân sách tăng thêm và sàn SOFT được cấu hình trước khi chạy.");
        else if (!input.HistorySnapshot.Complete)
            b = Skipped("B", "SKIPPED_HISTORY_COVERAGE", "H_t chưa đầy đủ theo kỳ; ledger partial/unknown không được quy thành 0.");
        else if (policyB.ConfigurationId.Length == 0 || policyB.AdditionalMovedLessons < 0 || policyB.AdditionalAffectedTeachers < 0 || policyB.AdditionalSlotDistance < 0 ||
                 policyB.SoftViolationCeilingByPriority.Length != priorities.Length || policyB.SoftViolationCeilingByPriority.Any(x => x < 0))
            b = Skipped("B", "SKIPPED_INVALID_POLICY", "Thiếu/sai version policy, sàn SOFT hoặc ngân sách disruption.");
        else if (a.Scorecards.Length == 0)
            b = Skipped("B", "SKIPPED_NO_A_INCUMBENT", "Chưa có incumbent A đã kiểm định để khóa ngân sách so sánh B.");
        else
        {
            int remainingSeconds = Math.Max(0, totalBudget.Seconds - reserveSeconds - (int)Math.Ceiling(wall.Elapsed.TotalSeconds));
            int remainingNodes = Math.Max(0, totalBudget.Nodes - a.Nodes);
            if (cancellation.IsCancellationRequested || remainingSeconds < 1 || remainingNodes < 1)
                b = Skipped("B", "BUDGET_EXHAUSTED_BEFORE_B", "A đã dùng ngân sách chung; B chưa chạy.");
            else
            {
                var aReference = a.Scorecards[0];
                var softFloors = policyB.SoftViolationCeilingByPriority;
                bool FloorAndBudget(LessonPlacement[] placements, PlanValidationReport report)
                {
                    var soft = SoftViolations(report, priorities);
                    if (soft.Length != softFloors.Length || soft.Where((x, i) => x > softFloors[i]).Any()) return false;
                    int moved = CountMoved(baseline, placements);
                    int affected = report.Impacts.Count(x => x.MovedLessons > 0);
                    long distance = SlotDistance(input.School.AllowedSlots, baseline, placements);
                    return moved <= checked(aReference.MovedLessons + policyB.AdditionalMovedLessons) &&
                           affected <= checked(aReference.AffectedTeachers + policyB.AdditionalAffectedTeachers) &&
                           distance <= checked(aReference.SlotDistance + policyB.AdditionalSlotDistance);
                }
                var bLimits = totalBudget with { Seconds = remainingSeconds, Nodes = remainingNodes };
                var result = LayeredSolver.Run(prepared, bLimits, deadline.Token, observe,
                    additionalValidity: placements => VerifyOriginalCommands(input, commands, placements) && FloorAndBudget(placements, PlanValidator.Check(Context(input), PlanValidator.Document(Context(input), PlanOperationCompiler.Compile(baseline, placements), placements))),
                    customObjective: (placements, report) => {
                        var vector = WithHash(ObjectiveB(input, placements, report), placements);
                        // LayeredSolver's baseline validity knows HARD/protection, not B's SOFT floor.
                        // An ineligible baseline cannot dominate an eligible B candidate.
                        return FloorAndBudget(placements, report) ? vector : vector.Select(_ => long.MaxValue).ToArray();
                    });
                b = RecheckRun(input, commands, baseline, result, "B", policyB.SoftViolationCeilingByPriority);
                if (b.Scorecards.Length == 0)
                    b = b with { Status = "NO_VERIFIED_ELIGIBLE_CANDIDATE", Limitation = b.Limitation + " Raw solver baseline validity does not certify B's extra eligibility gates." };
                if (b.Scorecards.Any(s => s.MovedLessons > checked(aReference.MovedLessons + policyB.AdditionalMovedLessons) ||
                    s.AffectedTeachers > checked(aReference.AffectedTeachers + policyB.AdditionalAffectedTeachers) ||
                    s.SlotDistance > checked(aReference.SlotDistance + policyB.AdditionalSlotDistance)))
                    throw new InvalidDataException("B vượt ngân sách xáo trộn khi kiểm lại kết quả.");
            }
        }

        var distinct = a.Scorecards.Take(1).Concat(b.Scorecards.Take(1)).GroupBy(x => x.Fingerprint, StringComparer.Ordinal)
            .Select(g => g.OrderBy(x => x.Policy, StringComparer.Ordinal).First())
            .OrderBy(x => x.Fingerprint, StringComparer.Ordinal).ToArray();
        return new(Version, inputHash, baselineFingerprint, totalBudget, prepareMs, wall.Elapsed.TotalMilliseconds,
            a, b, distinct, input.HistorySnapshot.Coverage,
            ["Experimental report only; does not change CommandSearch/Worker/production default.",
             "A/B share one EngineInput snapshot, confirmed command set, school policy, seed and wall/node budget; prepare is measured before the two search passes.",
             "A=HARD gate, SOFT priority tiers, moved LessonId count, affected teachers, slot distance; fingerprint breaks ties.",
             "B=explicit SOFT ceiling + configured additive disruption budget, then max(H+Delta), sum(H*Delta), descending burden vector, current inconvenience vectors, moves.",
             "H_t uses successful SUPPORT_LEDGER_V1 applications keyed by VersionId. Restore apply adds a new VersionId; draft Undo adds none.",
             "Scoped OPTIMAL is never global optimality. Candidate reports are accepted only after PlanValidator and original-command IndependentVerifier rechecks."]);
    }

    static ObjectivePolicyRun Skipped(string policy, string status, string limitation) =>
        new(policy, status, status, "UNKNOWN", null, [], [], 0, 0, [], limitation);

    static ObjectivePolicyRun RecheckRun(EngineInput input, ConfirmedCommand[] commands, LessonPlacement[] baseline,
        EngineResult result, string policy, long[] softFloor)
    {
        var recheckClock = Stopwatch.StartNew();
        var scorecards = new List<ObjectiveScorecard>();
        var context = Context(input);
        foreach (var candidate in result.Alternatives)
        {
            var document = PlanValidator.Document(context, candidate.Steps, candidate.Placements);
            var fresh = PlanValidator.Check(context, document);
            ValidationReceipt.Recheck(context, document, candidate.Validation, candidate.PlanHash);
            if (!fresh.Valid || !VerifyOriginalCommands(input, commands, candidate.Placements))
                throw new InvalidDataException("Objective candidate bị verifier từ chối; không đưa vào scorecard.");
            var score = policy == "A"
                ? MultiObjectiveScoring.ObjectiveA(input, commands, candidate.Placements, fresh)
                : MultiObjectiveScoring.ObjectiveB(input, candidate.Placements, fresh);
            var historical = input.HistorySnapshot.Complete ? MultiObjectiveScoring.ObjectiveB(input, candidate.Placements, fresh) : null;
            var expectedSoft = SoftViolations(fresh, Priorities(input, commands));
            if (policy == "B" && expectedSoft.Where((x, i) => i >= softFloor.Length || x > softFloor[i]).Any())
                throw new InvalidDataException("B vi phạm sàn SOFT đã khóa.");
            var moved = CountMoved(baseline, candidate.Placements);
            var distance = SlotDistance(input.School.AllowedSlots, baseline, candidate.Placements);
            var impacts = fresh.Impacts;
            scorecards.Add(new(policy, Fingerprint(candidate.Placements), input.HistorySnapshot.Coverage, expectedSoft,score.Vector,
                historical?.HistoryMax, historical?.HistoryProduct, historical?.HistoryVector ?? [], score.InconvenienceVector,
                impacts.Count(x => x.MovedLessons > 0), moved, distance,
                impacts.Select(x => $"{x.TeacherId}: moves={x.MovedLessons}; gaps={x.Before.Gaps}->{x.After.Gaps}; sessions={x.Before.TeachingSessions}->{x.After.TeachingSessions}; days={x.Before.TeachingDays}->{x.After.TeachingDays}; singles={x.Before.SingleSessions}->{x.After.SingleSessions}; soft={x.SoftBefore}->{x.SoftAfter}").Order(StringComparer.Ordinal).ToArray(),
                ["HARD independently passed.", policy == "B" ? "Historical loads are recorded operational counts, not human-value scores." : "No historical burden tier in policy A."])
                { PlanHash = fresh.Binding.PlanHash, ValidationReportHash = fresh.ReportHash, Impacts = fresh.Impacts,
                  CoverageDetails = fresh.Independent?.Coverage ?? [],
                  HistoricalTeacherBurden = input.Snapshot.Teachers.OrderBy(t => t.Id, StringComparer.Ordinal).Select(t => {
                      int delta = fresh.Impacts.SingleOrDefault(p => p.TeacherId == t.Id)?.MovedLessons ?? 0;
                      long? observed = input.HistorySnapshot.ObservedMovedLessons(t.Id);
                      long? before = historical == null ? null : observed;
                      return new OperationalBurden(t.Id, observed, before, delta, before.HasValue ? checked(before.Value + delta) : null, input.HistorySnapshot.Coverage);
                  }).ToArray(),
                  OriginalCommandReportHashes = commands.Select(c => DataJson.Hash(DataJson.Write(IndependentVerifier.Check(new(input.TenantId, input.Snapshot, c, input.School), candidate.Placements)))).ToArray() });
        }
        return new(policy, result.Outcome, result.Termination, result.SolverStatus, result.Evidence?.Scope,
            result.Evidence?.Proofs ?? [], result.Alternatives.FirstOrDefault()?.LexicographicObjective ?? [],result.Nodes, result.ElapsedSeconds,
            scorecards.OrderBy(x => x.Vector, LexicographicLongArrayComparer.Instance).ThenBy(x => x.Fingerprint, StringComparer.Ordinal).ToArray(),
            "Status/bounds only describe the encoded LayeredSolver search scope; neither A nor B claims global optimality.")
            { FinalRecheckMs = recheckClock.Elapsed.TotalMilliseconds, Evidence = result.Evidence };
    }

    static long[] ObjectiveA(EngineInput input, ConfirmedCommand[] commands, LessonPlacement[] next, PlanValidationReport report)
    {
        return MultiObjectiveScoring.ObjectiveA(input, commands, next, report).Vector;
    }

    static long[] ObjectiveB(EngineInput input, LessonPlacement[] next, PlanValidationReport report)
    {
        return MultiObjectiveScoring.ObjectiveB(input, next, report).Vector;
    }

    static string[] Priorities(EngineInput input, ConfirmedCommand[] commands)
    {
        return MultiObjectiveScoring.Priorities(input, commands).Select(x => x.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
    }

    static long[] SoftViolations(PlanValidationReport report, string[] priorityStrings)
    {
        var priorities = priorityStrings.Select(int.Parse).ToArray();
        return priorities.Select(priority => report.Requirements.Where(x => x.Strength == "soft" && (x.Weight ?? 1) == priority).Sum(x => (long)Math.Max(0, x.After))).ToArray();
    }

    static bool VerifyOriginalCommands(EngineInput input, ConfirmedCommand[] commands, LessonPlacement[] candidate) =>
        commands.All(c => IndependentVerifier.Check(new(input.TenantId, input.Snapshot, c, input.School), candidate).Acceptable);

    static ValidationContext Context(EngineInput input) => new(input.TenantId, input.Snapshot, input.Command, input.School);

    static int CountMoved(LessonPlacement[] before, LessonPlacement[] after)
    {
        return MultiObjectiveScoring.CountMoved(before, after);
    }

    static long SlotDistance(Slot[] slots, LessonPlacement[] before, LessonPlacement[] after)
    {
        return MultiObjectiveScoring.SlotDistance(slots, before, after);
    }

    static string Fingerprint(LessonPlacement[] placements) => MultiObjectiveScoring.Fingerprint(placements);

    static long[] WithHash(long[] vector, LessonPlacement[] placements)
    {
        string hash = Fingerprint(placements);
        return [.. vector, .. Enumerable.Range(0, 8).Select(i => (long)Convert.ToUInt32(hash.Substring(i * 8, 8), 16))];
    }

    sealed class LexicographicLongArrayComparer : IComparer<long[]>
    {
        public static readonly LexicographicLongArrayComparer Instance = new();
        public int Compare(long[]? left,long[]? right)
        {
            if(ReferenceEquals(left,right))return 0;if(left is null)return -1;if(right is null)return 1;
            for(int i=0;i<Math.Min(left.Length,right.Length);i++){int c=left[i].CompareTo(right[i]);if(c!=0)return c;}
            return left.Length.CompareTo(right.Length);
        }
    }
}
