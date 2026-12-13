using Tkb.Data;
using TKBTinhNguoi;
namespace Tkb.Engine;

public sealed class PreparedEngine
{
    internal EngineInput Input { get; }
    internal ParsedWorkbook Workbook { get; }
    internal AppSettings Settings { get; }
    internal PreparedEngine(EngineInput input, ParsedWorkbook workbook, AppSettings settings) { Input = input; Workbook = workbook; Settings = settings; }
}
public static class EngineRunner
{
    // Server is responsible for live membership, current revision, confirmation lifetime and configuration.
    // This boundary independently checks the bound hashes, complete snapshot and operational policies.
    public static PreparedEngine Prepare(EngineInput input)
    {
        input = DataJson.Read<EngineInput>(DataJson.Write(input)); // take ownership; no caller-shared mutable arrays
        var data = input.Snapshot; var command = input.Command; var school = input.School;
        var errors = SnapshotIntegrity.Check(data).ToList();
        if(input.PayloadSchema!=EngineInput.CurrentPayloadSchema||input.EngineId!="CSP"||input.EngineVersion!=LayeredSolver.Version)
            errors.Add(new("ENGINE_UNAVAILABLE","","Engine","Schema hoặc phiên bản engine không sẵn sàng; cần tạo job mới, không phải bài vô nghiệm."));
        errors.AddRange(SchoolVerifier.Configuration(data, school, input.TenantId));
        if (command.Draft.TenantId != input.TenantId || command.Draft.DatasetVersion.NormalizedHash != data.NormalizedHash ||
            input.PolicyHash != school.Hash || command.ConfirmedBy == Guid.Empty || command.ConfirmedCommandId == Guid.Empty ||
            command.ConfirmedAt > DateTimeOffset.UtcNow.AddMinutes(1) || DataJson.Hash(DataJson.Write(command with { ContentHash = "" })) != command.ContentHash)
            errors.Add(new("COMMAND_BINDING", "", "Bản chốt", "Hash, trường, snapshot hoặc cấu hình không khớp bản chốt."));
        if(command.Compiled!=null&&(DataJson.Write(command.Compiled)!=DataJson.Write(WishCompiler.Compile(command.Draft))||DataJson.Write(command.Draft.Calendar)!=DataJson.Write(school.WishCalendar)))errors.Add(new("COMPILED_BINDING","","Bản chốt","Predicate hoặc lịch trường không khớp bản chốt."));
        var checkedCommand = CommandRules.Validate(command.Draft, data,resourcesVerified:true);
        if (!checkedCommand.CanConfirm||!command.Draft.CanConfirm) errors.Add(new("UNCONFIRMED", "", "Bản chốt", "Lệnh còn câu hỏi hoặc ràng buộc không hợp lệ."));
        if (command.Draft.Scope.Weeks.Length != 1) errors.Add(new("WEEK_UNSUPPORTED", "", "Phạm vi", "Mỗi lượt tìm hiện hỗ trợ đúng một tuần đã chốt."));
        if (errors.Count > 0) throw new EngineInputException(errors.ToArray());
        errors.AddRange(SchoolVerifier.LockConflicts(data,command.Draft,school));
        var initial = SchoolVerifier.Original(data, command.Draft.Scope.Weeks.Single());
        errors.AddRange(SchoolVerifier.Policies(data, school, initial,checkStanding:false));
        if (errors.Count > 0) throw new EngineInputException(errors.ToArray());
        var standing=SchoolVerifier.Standing(school,command.Draft.Scope.Weeks.Single());
        // The confirmed draft above remains immutable. Do not append display text to
        // it: that invalidates the local interpreter's source-hash binding.
        var operational=command.Draft;
        if(standing.Length>0){
            string derivedText=command.Draft.SourceText+"; Quy tắc vận hành đã xác nhận";
            operational=command.Draft with{SourceText=derivedText,DecisionSourceHash=DataJson.Hash(derivedText),Constraints=command.Draft.Constraints.Concat(standing.Select(c=>c with{EvidenceStart=command.Draft.SourceText.Length+2})).ToArray()};
        }
        operational=operational with{TeacherIds=operational.Constraints.SelectMany(c=>c.TeacherIds).Distinct().Order().ToArray()};
        var built = CommandEngine.Build(data, operational, resourcesVerified: true);
        foreach(var cell in built.Workbook.State.Classes.Values.SelectMany(cl=>cl.Slots.Values).Where(c=>c!=null))
            if(data.Lessons.Any(l=>l.LessonId==cell.LessonId&&SchoolVerifier.Locked(l,school)))cell.Hard=true;
        var cfg = built.Settings;
        cfg.PreserveEveryBlank = school.PreserveEveryBlank; cfg.ProtectAdjacentSubjectPairs = school.ProtectAdjacentPairs;
        cfg.AllowCrossSessionClassMoves = school.AllowCrossSession; cfg.MaxSubjectPerClassSession = school.MaxSubjectPerClassSession;
        cfg.CountLockedInClassRules = true; cfg.NoTeacherWorse = false; // explicit per-person limits below, never a sum-only waiver
        cfg.HardSubjects.Clear(); cfg.SpecialRoomSubjects.Clear(); // no inference from displayed subject names
        cfg.WeightLunch = school.WeightLunch; cfg.WeightSingle = school.WeightSingle; cfg.WeightGap = school.WeightGap;
        cfg.WeightSplit = school.WeightSplit; cfg.WeightLongRun = school.WeightLongRun; cfg.WeightSaturday = school.WeightSaturday;
        foreach (var cl in built.Workbook.State.Classes.Values)
            cfg.ClassSlotDomain[cl.Name] = new HashSet<string>((school.ClassDomains.SingleOrDefault(d => d.ClassId == cl.Name)?.Allowed ?? school.AllowedSlots)
                .Where(t => !school.Bans.Any(b => b.Slot == t && (b.EntityType == "SCHOOL" || b.EntityType == "CLASS" && b.EntityId == cl.Name)))
                .Select(CoreSlot), StringComparer.OrdinalIgnoreCase);
        return new(input, built.Workbook, cfg);
    }
    static string CoreSlot(Slot t) => TkbConst.Slot(t.Session == "AM" ? "Sáng" : "Chiều", "Thứ " + t.Day, t.Period);
    static Slot SlotFromCore(string key) { TkbConst.DecodeSlot(key, out var s, out var d, out int p); return new(int.Parse(d.Replace("Thứ ", "")), s == "Sáng" ? "AM" : "PM", p); }

    public static string[] Verify(PreparedEngine p, OptimizationResult result)
    {
        var data = p.Input.Snapshot; var command = p.Input.Command.Draft; var school = p.Input.School;
        var errors = CommandEngine.Verify(data, command, p.Workbook.State, result).ToList();
        var next = Placements(result, command.Scope.Weeks.Single());
        var old = SchoolVerifier.Original(data, command.Scope.Weeks.Single());
        if (old.Length != next.Length || next.Select(l => l.LessonId).Distinct().Count() != next.Length || old.Any(a => !next.Any(b => b.LessonId == a.LessonId && b.TeacherId == a.TeacherId && b.ClassId == a.ClassId && b.SubjectId == a.SubjectId && b.Week == a.Week))) errors.Add("Tập danh tính tiết hoặc phân công trước–sau không bảo toàn.");
        // Do not let a malformed result reach lookups that assume an identical lesson set.
        if (errors.Any(e => e.Contains("danh tính tiết"))) return errors.ToArray();
        errors.AddRange(SchoolVerifier.Policies(data, school, next).Select(e => e.Code + " " + e.Location + ": " + e.Message));
        errors.AddRange(SchoolVerifier.Harm(SchoolVerifier.Impacts(data, command, school, next), school));
        var outcomes = SchoolVerifier.Requirements(command, old, next);
        if (outcomes.Any(x => x.Strength == "hard" && x.After != 0)) errors.Add("Chưa thỏa mọi yêu cầu cứng của bản chốt.");
        // Original locks/domain/blank preservation are checked again from snapshot/config, not result.Settings.
        foreach (var locked in data.Lessons.Where(l => SchoolVerifier.Locked(l,school) && command.Scope.Weeks.Contains(l.Week)))
            if (!next.Any(l => l.LessonId == locked.LessonId && l.Day == locked.Day && l.Session == locked.Session && l.Period == locked.Period)) errors.Add("Tiết khóa bị chuyển: " + locked.LessonId);
        if(!school.AllowCrossSession&&next.Any(l=>old.Any(a=>a.LessonId==l.LessonId&&a.Session!=l.Session)))errors.Add("Dời qua buổi chưa được phép.");
        if (school.PreserveEveryBlank && !old.Select(l => (l.ClassId, l.Day, l.Session, l.Period)).ToHashSet().SetEquals(next.Select(l => (l.ClassId, l.Day, l.Session, l.Period)))) errors.Add("Thay đổi miền ô trống đã bảo vệ.");
        if (school.ProtectAdjacentPairs)
            foreach (var a in old) foreach (var b in old.Where(b => a.ClassId == b.ClassId && a.SubjectId == b.SubjectId && a.Day == b.Day && a.Session == b.Session && a.Period + 1 == b.Period))
            {
                var x = next.Single(l => l.LessonId == a.LessonId); var y = next.Single(l => l.LessonId == b.LessonId);
                if (x.Day != y.Day || x.Session != y.Session || x.Period + 1 != y.Period) errors.Add("Tách/đảo cặp tiết liền kề đã bảo vệ.");
            }
        var independent=PlanValidator.Check(Context(p),Document(p,result));
        errors.AddRange(independent.Findings.Select(e=>e.Code+" "+e.Message));
        return errors.Distinct().ToArray();
    }
    internal static LessonPlacement[] Placements(OptimizationResult result, int week) => result.FinalState.Classes.Values.SelectMany(cl => cl.Slots.Where(p => p.Value != null).Select(p => {
        var time=SlotFromCore(p.Key);return new LessonPlacement(p.Value.LessonId,p.Value.Teacher,cl.Name,p.Value.Subject,week,time.Day,time.Session,time.Period);
    })).OrderBy(x=>x.LessonId,StringComparer.Ordinal).ToArray();
    static ValidationContext Context(PreparedEngine p)=>new(p.Input.TenantId,p.Input.Snapshot,p.Input.Command,p.Input.School);
    static PlanDocument Document(PreparedEngine p,OptimizationResult result)
    {
        var next=Placements(result,p.Input.Command.Draft.Scope.Weeks.Single());
        var before=SchoolVerifier.Original(p.Input.Snapshot,p.Input.Command.Draft.Scope.Weeks.Single());
        return PlanValidator.Document(Context(p),PlanOperationCompiler.Compile(before,next,Context(p)),next);
    }
    public static SearchEvaluation VerifiedObjective(PlanValidationReport report)
    {
        var harm=report.Impacts.Select(x=>Math.Max(0,x.ScoreIncrease)).ToArray();
        return new(report.Valid,report.Requirements.Where(x=>x.Strength=="hard").Sum(x=>x.After),
            report.Requirements.Where(x=>x.Strength=="soft").Sum(x=>x.After*x.Weight!.Value),harm.DefaultIfEmpty().Max(),harm.Sum(),
            report.Impacts.Count(x=>x.MovedLessons>0),report.Impacts.Sum(x=>x.MovedLessons),report.Impacts.Where(x=>x.Requested).Sum(x=>x.After.Score));
    }
    static SearchEvaluation Evaluate(PreparedEngine p, OptimizationResult result) => VerifiedObjective(PlanValidator.Check(Context(p),Document(p,result)));
    static EngineCandidate Candidate(PreparedEngine p,SearchAlternative alternative)
    {
        var plan=Document(p,alternative.Result);var validation=PlanValidator.Check(Context(p),plan);
        if(!validation.Valid)throw new InvalidDataException("Phương án không qua kiểm định riêng: "+string.Join("; ",validation.Findings.Select(f=>f.Code)));
        return new(validation.Binding.PlanHash[..24],VerifiedObjective(validation),validation.Impacts,validation.Requirements,plan.Steps,plan.Placements,validation.Coverage)
        {RawResult=alternative.Result,SearchDepth=alternative.SearchDepth,PlanHash=validation.Binding.PlanHash,Validation=validation};
    }
    public static EngineResult Run(PreparedEngine prepared, SearchLimits? limits=null, CancellationToken cancellation=default,
        Action<SearchObservation>? observe=null,Action<EngineCandidate[]>? checkpoint=null) {
        try{var result=LayeredSolver.Run(prepared,limits??new(),cancellation,observe,checkpoint);return result with{Diagnostic=SearchDiagnostics.Build(prepared.Input,result)};}
        catch(InvalidDataException error){return new("MODEL_INVALID","MODEL_INVALID",0,0,0,false,[],prepared.Input.School.Hash,prepared.Input.Snapshot.NormalizedHash,prepared.Input.Command.ContentHash){SolverStatus="MODEL_INVALID",FailureDetail=error.Message};}
    }
    internal static EngineCandidate FromPlacements(PreparedEngine p,LessonPlacement[] placements,int depth)
    {
        var state=p.Workbook.State.Clone();var cells=state.Classes.Values.SelectMany(c=>c.Slots.Values).Where(c=>c!=null).ToDictionary(c=>c.LessonId);
        foreach(var cl in state.Classes.Values)foreach(var key in cl.Slots.Keys.ToArray())cl.Slots[key]=null!;
        foreach(var l in placements)state.Classes[l.ClassId].Slots[CoreSlot(new(l.Day,l.Session,l.Period))]=cells[l.LessonId];
        var result=HumaneOptimizer.Describe(p.Workbook,state,p.Settings);
        return Candidate(p,new("",new(true,0,0,0,0,0,0,0),result){SearchDepth=depth});
    }
    public static EngineResult RunBaseline(PreparedEngine prepared, SearchLimits? limits = null, CancellationToken cancellation = default,
        Action<SearchObservation>? observe = null, Action<EngineCandidate[]>? checkpoint = null)
    {
        var report = HumaneOptimizer.SearchRun(prepared.Workbook, prepared.Settings, limits ?? new(),
            r => Evaluate(prepared, r), observe!, a => checkpoint?.Invoke(a.Select(x => Candidate(prepared, x)).ToArray()), cancellation);
        var alternatives = report.Alternatives.Select(a => Candidate(prepared, a)).ToArray();
        string outcome = alternatives.Length > 0 ? "FEASIBLE_FOR_REVIEW" : report.BaselineFeasible&&report.BaselineSoftPenalty==0 ? "NO_CHANGE_NEEDED" : report.BaselineFeasible?"NO_IMPROVEMENT_FOUND":"NO_FEASIBLE_FOUND";
        return new(report.Termination, outcome, report.Nodes, report.ElapsedSeconds, report.MaxDepthReached, report.BaselineFeasible,
            alternatives, prepared.Input.School.Hash, prepared.Input.Snapshot.NormalizedHash, prepared.Input.Command.ContentHash){BaselineSoftPenalty=report.BaselineSoftPenalty,ActualEngineId="LEGACY",ActualEngineVersion="tkb.legacy-beam.v1"};
    }
}
