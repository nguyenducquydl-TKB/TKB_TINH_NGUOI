using System.Diagnostics;
using System.Security.Cryptography;

namespace TKBTinhNguoi;

// All state belongs to one invocation. The callback is a separate acceptance verifier,
// not a weighted relaxation of hard constraints. No IO, COM, UI, clock percentage or AI.
public sealed record SearchLimits(int Seconds = 30, int Nodes = 12000, int Depth = 6,
    int Beam = 18, int SwapsPerState = 180, int Alternatives = 3, int MaxMovedLessons = 12,
    int MaxVariableLessons = 80, int MaxTeachers = 30, int MaxBlocks = 80, int MaxExpansions = 3,
    int MemoryMegabytes = 512, int Seed = 0)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReturnFirstRepair { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShareStateBudget {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool FocusRegions {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool FollowBlockers {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string SolverMode {get;init;}
    public static SearchLimits ForDesk(string profile)=>profile=="INTERACTIVE"
        ? new(Seconds:5,Nodes:3000,MaxMovedLessons:8,MaxVariableLessons:20,MaxExpansions:1){ShareStateBudget=true,FocusRegions=true,FollowBlockers=true,ReturnFirstRepair=true}
        : new(Seconds:600,Nodes:240000,MaxMovedLessons:18,MaxVariableLessons:100,MaxExpansions:4){ShareStateBudget=true,FocusRegions=true,FollowBlockers=true,ReturnFirstRepair=profile=="ADAPTIVE"};
}
public sealed record SearchObservation(int Nodes, double ElapsedSeconds, int FeasibleCount, int Depth, string Phase);
public sealed record SearchEvaluation(bool Feasible, int HardViolations, int SoftPenalty,
    int MaxIndividualHarm, int TotalHarm, int AffectedTeachers, int MovedLessons, int ComfortPenalty);
public sealed record SearchAlternative(string Fingerprint, SearchEvaluation Objective, OptimizationResult Result) { public int SearchDepth {get;init;} }
public sealed record SearchReport(string Termination, int Nodes, double ElapsedSeconds,
    SearchAlternative[] Alternatives, int MaxDepthReached, bool BaselineFeasible, int BaselineSoftPenalty);

public static partial class HumaneOptimizer
{
    public static SearchReport SearchRun(ParsedWorkbook input, AppSettings settings, SearchLimits limits,
        Func<OptimizationResult, SearchEvaluation> verify,
        Action<SearchObservation> observe = null, Action<SearchAlternative[]> checkpoint = null,
        CancellationToken cancellation = default)
    {
        if (limits.Seconds is < 1 or > 600 || limits.Nodes is < 1 or > 1000000 || limits.Depth is < 1 or > 8 ||
            limits.Beam is < 1 or > 24 || limits.SwapsPerState is < 1 or > 240 || limits.Alternatives is < 1 or > 5)
            throw new ArgumentException("Ngân sách tìm ngoài miền cho phép.");
        var cfg = settings.Clone();
        CheckInput(input, cfg);
        var baseline = input.State.Clone();
        var baselineMetrics = MeasureAllTeachers(baseline, cfg);
        var watch = Stopwatch.StartNew();
        int nodes = 0, reached = 0;
        string termination = "DEPTH_LIMIT";
        var alternatives = new List<SearchAlternative>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        string HashState(SchoolState state) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Fingerprint(state))));
        var original = Describe(input, baseline, cfg);
        var initial = verify(original);
        var baselineFingerprint = HashState(baseline);
        visited.Add(baselineFingerprint);
        var root = new SearchNode { State = baseline.Clone(), Path = new(), TouchedTeachers = new(StringComparer.OrdinalIgnoreCase) };
        var beam = new List<SearchNode> { root };
        bool Budget()
        {
            if (cancellation.IsCancellationRequested) { termination = "STOPPED"; return false; }
            if (watch.Elapsed.TotalSeconds >= limits.Seconds) { termination = "TIMEOUT"; return false; }
            if (nodes >= limits.Nodes) { termination = "NODE_LIMIT"; return false; }
            return true;
        }
        int Compare(SearchAlternative a, SearchAlternative b)
        {
            var x = a.Objective; var y = b.Objective;
            int[] xx = { x.HardViolations, x.SoftPenalty, x.MaxIndividualHarm, x.TotalHarm, x.AffectedTeachers, x.MovedLessons, x.ComfortPenalty };
            int[] yy = { y.HardViolations, y.SoftPenalty, y.MaxIndividualHarm, y.TotalHarm, y.AffectedTeachers, y.MovedLessons, y.ComfortPenalty };
            for (int i = 0; i < xx.Length; i++) { int c = xx[i].CompareTo(yy[i]); if (c != 0) return c; }
            return StringComparer.Ordinal.Compare(a.Fingerprint, b.Fingerprint);
        }
        void Offer(OptimizationResult result, SearchEvaluation evaluation, string fingerprint)
        {
            if (!evaluation.Feasible || fingerprint == baselineFingerprint || evaluation.HardViolations != 0) return;
            // If baseline already satisfies hard rules, require a genuine soft/comfort improvement.
            if (initial.Feasible && evaluation.SoftPenalty >= initial.SoftPenalty &&
                (evaluation.SoftPenalty > initial.SoftPenalty || evaluation.ComfortPenalty >= initial.ComfortPenalty)) return;
            if (alternatives.Any(a => a.Fingerprint == fingerprint)) return;
            alternatives.Add(new(fingerprint, evaluation, result){SearchDepth=reached}); alternatives.Sort(Compare);
            if (alternatives.Count > limits.Alternatives) alternatives.RemoveAt(alternatives.Count - 1);
            checkpoint?.Invoke(alternatives.ToArray());
        }
        observe?.Invoke(new(0, watch.Elapsed.TotalSeconds, 0, 0, "SEARCHING"));
        for (int depth = 1; depth <= limits.Depth && Budget(); depth++)
        {
            reached = depth;
            var next = new List<SearchNode>();
            foreach (var node in beam)
            {
                if (!Budget()) break;
                var top = new SortedSet<(int Priority,string Signature,SwapMove Move)>(
                    Comparer<(int Priority,string Signature,SwapMove Move)>.Create((a,b)=>{
                        int c=b.Priority.CompareTo(a.Priority);return c!=0?c:StringComparer.Ordinal.Compare(a.Signature,b.Signature);
                    }));
                foreach(var move in EnumerateSwapStream(node.State,cfg,node.TouchedTeachers,Budget)){
                    top.Add((CheapSwapPriority(move,cfg),move.Signature(),move));
                    if(top.Count>limits.SwapsPerState)top.Remove(top.Max);
                }
                var swaps=top.Select(x=>x.Move).ToList();
                foreach (var swap in swaps)
                {
                    if (!Budget()) break;
                    nodes++;
                    var state = node.State.Clone(); ApplySwap(state, swap);
                    string fp = HashState(state); if (!visited.Add(fp)) continue;
                    int collisions = CountTeacherCollisions(state, out var collisionTeachers);
                    int classV = CountClassRuleViolations(state, cfg);
                    var vector = MakeTargetVector(baseline, state, cfg, baselineMetrics);
                    var touched = new HashSet<string>(node.TouchedTeachers, StringComparer.OrdinalIgnoreCase);
                    touched.UnionWith(collisionTeachers);
                    for (int i = 0; i < swap.Length; i++)
                    {
                        var a = At(node.State.Classes[swap.ClassName], OffsetKey(swap.KeyA, i));
                        var b = At(node.State.Classes[swap.ClassName], OffsetKey(swap.KeyB, i));
                        if (a != null) touched.Add(a.Teacher); if (b != null) touched.Add(b.Teacher);
                    }
                    var path = node.Path.Select(s => s.Clone()).ToList(); path.Add(swap.Clone());
                    long heuristic = vector.HeuristicCost(collisions, classV);
                    next.Add(new() { State = state, Path = path, TouchedTeachers = touched, Collisions = collisions,
                        ClassViolations = classV, Vector = vector, Heuristic = heuristic });
                    // Retain at most 4*beam complete states; visited contains only hashes.
                    if (next.Count > limits.Beam * 4) next = next.OrderBy(n => n.Heuristic)
                        .ThenBy(n => HashState(n.State), StringComparer.Ordinal).Take(limits.Beam * 2).ToList();
                    if (collisions == 0 && vector.HardViolations == 0)
                    {
                        var described = Describe(input, state, cfg); var evaluation = verify(described);
                        Offer(described, evaluation, fp);
                    }
                    if (nodes % 64 == 0) observe?.Invoke(new(nodes, watch.Elapsed.TotalSeconds, alternatives.Count, depth, "SEARCHING"));
                }
            }
            if (!Budget()) break;
            beam = next.OrderBy(n => n.Heuristic).ThenBy(n => HashState(n.State), StringComparer.Ordinal).Take(limits.Beam).ToList();
            observe?.Invoke(new(nodes, watch.Elapsed.TotalSeconds, alternatives.Count, depth, "SEARCHING"));
            if (beam.Count == 0) { termination = "FRONTIER_EXHAUSTED"; break; }
        }
        if (cancellation.IsCancellationRequested) termination = "STOPPED";
        else if (watch.Elapsed.TotalSeconds >= limits.Seconds) termination = "TIMEOUT";
        // Final re-check: never trust an earlier callback, cached score or optimizer's IsSafe alone.
        alternatives = alternatives.Where(a => verify(a.Result).Feasible).ToList(); alternatives.Sort(Compare);
        if (cancellation.IsCancellationRequested) termination = "STOPPED";
        else if (watch.Elapsed.TotalSeconds >= limits.Seconds) termination = "TIMEOUT";
        observe?.Invoke(new(nodes, watch.Elapsed.TotalSeconds, alternatives.Count, reached, termination));
        return new(termination, nodes, watch.Elapsed.TotalSeconds, alternatives.ToArray(), reached, initial.Feasible,initial.SoftPenalty);
    }

    // Describe net initial/final movement; temporary search swaps are never instructions to users.
    public static OptimizationResult Describe(ParsedWorkbook parsed, SchoolState state, AppSettings cfg)
    {
        var before = parsed.State; var baseline = MeasureAllTeachers(before, cfg);
        var after = MeasureAllTeachers(state, cfg); var moved = DiffLessons(before, state, parsed, cfg);
        var result = new OptimizationResult { Settings = cfg.Clone(), FinalState = state.Clone(),
            Baseline = MakeObjective(before, before, cfg, baseline), Final = MakeObjective(before, state, cfg, baseline) };
        if (moved.Count > 0) result.Groups.Add(new() { Group = 1, Lessons = moved,
            Before = MakeTargetVector(before, before, cfg, baseline), After = MakeTargetVector(before, state, cfg, baseline),
            Reason = "GỠ toàn bộ các mã tiết của phương án trước, sau đó ĐẶT đúng mã vào vị trí đích." });
        foreach (var t in baseline.Keys.OrderBy(x => x, StringComparer.Ordinal))
        {
            result.TeacherDeltas.Add(new() { Teacher = t, Before = baseline[t], After = after[t],
                Improvement = baseline[t].Score - after[t].Score, Target = cfg.TargetTeachers.Contains(t),
                HardBefore = HardConstraintViolations(before, t, cfg), HardAfter = HardConstraintViolations(state, t, cfg),
                SoftBefore = SoftPenalty(before, t, cfg), SoftAfter = SoftPenalty(state, t, cfg),
                ConstraintSummary = ConstraintFor(cfg, t)?.Summary() ?? "" });
        }
        int step = 0;
        foreach (string action in new[] { "GỠ", "ĐẶT" })
            foreach (var m in moved.OrderBy(m => m.LessonId, StringComparer.Ordinal))
                result.Actions.Add(new() { Step = ++step, Group = 1, Action = action, LessonId = m.LessonId,
                    Teacher = m.Teacher, ClassName = m.ClassName, Subject = m.Subject,
                    OldTime = action == "GỠ" ? TkbConst.SlotDisplay(m.OldKey) : "",
                    NewTime = action == "ĐẶT" ? TkbConst.SlotDisplay(m.NewKey) : "",
                    ClassCellRef=action=="GỠ"?m.OldClassRef:m.NewClassRef,TeacherCellRef=action=="GỠ"?m.OldTeacherRef:m.NewTeacherRef, Reason = "Rà soát phương án chưa áp dụng." });
        result.Validation = Validate(before, state, cfg, baseline);
        result.Validation.ReplayPassed = ReplayMatches(before, state, result.Actions, result.Groups);
        return result;
    }
}
