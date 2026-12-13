using Tkb.Data;
namespace Tkb.Engine;

/// <summary>Data-only verifier. This assembly has no reference to Core, Import, Engine, UI or a database.</summary>
public static class PlanValidator
{
    public const string Version = "tkb.validator.v1.5.0";
    public static string Hash(PlanDocument plan) => DataJson.Hash(DataJson.Write(plan with
    {
        Placements = plan.Placements.OrderBy(l => l.LessonId, StringComparer.Ordinal).ToArray()
        // Operation order is meaningful. Never sort steps by their claimed number.
    }));
    public static PlanDocument Document(ValidationContext c, PlanStep[] steps, LessonPlacement[] placements) =>
        new("tkb.plan.v1", c.TenantId, c.Command.Draft.DatasetVersion, c.Command.ContentHash, c.School.Hash, DataJson.Hash(DataJson.Write(c.Snapshot)), steps, placements);

    public static PlanValidationReport Check(ValidationContext source, PlanDocument proposal)
    {
        // Own the input. Neither the caller nor a concurrent job may change an in-flight check.
        var c = DataJson.Read<ValidationContext>(DataJson.Write(source));
        var plan = DataJson.Read<PlanDocument>(DataJson.Write(proposal));
        var errors = new List<EngineIssue>(); TeacherImpact[] impacts = []; ConstraintOutcome[] outcomes = [];
        void E(string code, string lesson, string location, string text) => errors.Add(new(code, lesson, location, text));
        var binding = new ValidationBinding(c.TenantId, c.Command.Draft.DatasetVersion, c.Command.ContentHash,
            c.School.Hash, plan.Steps == null || plan.Placements == null ? "" : Hash(plan), Version, DataJson.Hash(DataJson.Write(c.Snapshot)));
        PlanValidationReport Report() {
            var independent=IndependentVerifier.Check(c,plan.Placements??[]);errors.AddRange(independent.Findings);
            if(impacts.Length>0&&!IndependentVerifier.MatchesEvaluation(independent,impacts))E("EVALUATOR_DISAGREEMENT","","Tác động","Hai triển khai tính chỉ số không khớp.");
            if(impacts.Length>0 && independent.Acceptable && !IndependentVerifier.MatchesPublished(c,plan.Placements!,impacts,outcomes,independent))
                E("REPORT_DISAGREEMENT","","Báo cáo","Số tiết, người bị tác động hoặc mức đạt của từng nguyện vọng khác phép đếm độc lập.");
            return new(binding, errors.Count == 0&&independent.Acceptable, errors.ToArray(), impacts, outcomes,
            ["Tập tiết và phân công trong tuần đã chốt; các tuần khác giữ nguyên trong snapshot",
             "Phát lại thao tác với vùng tạm riêng; chỉ chấp nhận lịch cuối đủ tiết",
             "Khóa, miền giờ, yêu cầu cứng và bất lợi từng người",
             c.School.RoomsNotRequired ? "Trường xác nhận không có ràng buộc phòng" : c.School.RoomMappingComplete ? "Phòng đã khai báo: đã kiểm tra" : "Không chứng nhận phòng: chưa có hồ sơ phòng đầy đủ",
             c.School.ResourcesNotRequired ? "Trường xác nhận không có ràng buộc tài nguyên" : c.School.ResourceMappingComplete ? "Tài nguyên đã khai báo: đã kiểm tra" : "Không chứng nhận tài nguyên: chưa có hồ sơ tài nguyên đầy đủ"]){Independent=independent};
        }
        try
        {
            var data = c.Snapshot; var command = c.Command; var draft = command.Draft; var school = c.School;
            if(command.Compiled!=null&&(DataJson.Write(command.Compiled)!=DataJson.Write(WishCompiler.Compile(draft))||DataJson.Write(draft.Calendar)!=DataJson.Write(school.WishCalendar)))E("COMPILED_BINDING","","Bản chốt","Predicate hoặc lịch trường đã thay đổi.");
            errors.AddRange(SnapshotIntegrity.Check(data));
            errors.AddRange(SchoolVerifier.Configuration(data, school, c.TenantId));
            if (plan.Schema != "tkb.plan.v1" || plan.TenantId != c.TenantId || draft.TenantId != c.TenantId ||
                plan.DatasetVersion != draft.DatasetVersion || draft.DatasetVersion.NormalizedHash != data.NormalizedHash ||
                draft.DatasetVersion.Revision < 1 || plan.CommandHash != command.ContentHash || plan.PolicyHash != school.Hash || plan.SnapshotHash != binding.SnapshotHash ||
                command.ConfirmedCommandId == Guid.Empty || command.ConfirmedBy == Guid.Empty ||
                command.ConfirmedAt > DateTimeOffset.UtcNow.AddMinutes(1) ||
                DataJson.Hash(DataJson.Write(command with { ContentHash = "" })) != command.ContentHash)
                E("BINDING", "", "Ngữ cảnh", "Trường, phiên dữ liệu, hash lệnh hoặc cấu hình không khớp.");
            if (!draft.CanConfirm || !CommandRules.Validate(draft, data, resourcesVerified: true).CanConfirm || draft.Scope.Weeks.Length != 1)
                E("COMMAND", "", "Bản chốt", "Lệnh chưa chốt rõ trong đúng một tuần hoặc còn yêu cầu ngoài khả năng.");
            if (plan.Steps == null || plan.Placements == null || plan.Steps.Length > 16000 || plan.Placements.Length > 4000)
                E("PLAN_SCHEMA", "", "Phương án", "Danh sách bắt buộc bị thiếu hoặc vượt hạn mức kiểm định.");
            if (errors.Count > 0) return Report();
            var before = SchoolVerifier.Original(data, draft.Scope.Weeks.Single()); var after = plan.Placements!;
            errors.AddRange(SchoolVerifier.Policies(data, school, before,checkStanding:false));
            errors.AddRange(SchoolVerifier.LockConflicts(data, draft, school));
            if (errors.Count > 0) return Report();
            var original = before.ToDictionary(l => l.LessonId, StringComparer.Ordinal);
            if (after.Length != before.Length || after.Select(l => l.LessonId).Distinct(StringComparer.Ordinal).Count() != after.Length ||
                !after.Select(l => l.LessonId).ToHashSet(StringComparer.Ordinal).SetEquals(original.Keys))
                E("INVENTORY", "", "Lịch cuối", "Mất, nhân đôi hoặc thêm LessonId; lịch cuối phải đủ từng tiết.");
            foreach (var l in after)
                if (!original.TryGetValue(l.LessonId, out var a) || l.TeacherId != a.TeacherId || l.ClassId != a.ClassId || l.SubjectId != a.SubjectId || l.Week != a.Week)
                    E("ALLOCATION", l.LessonId, "Lịch cuối", "Không được đổi giáo viên, lớp, môn, tuần hoặc danh tính tiết.");
            if (errors.Count > 0) return Report(); // Later joins require a bijective lesson set.
            errors.AddRange(SchoolVerifier.Policies(data, school, after));
            foreach (var locked in data.Lessons.Where(l => draft.Scope.Weeks.Contains(l.Week) && SchoolVerifier.Locked(l, school)))
                if (Time(after.Single(l => l.LessonId == locked.LessonId)) != new Slot(locked.Day, locked.Session, locked.Period))
                    E("LOCK", locked.LessonId, "Lịch cuối", "Tiết khóa đã bị chuyển.");
            if (!school.AllowCrossSession && after.Any(l => original[l.LessonId].Session != l.Session)) E("SESSION", "", "Lịch cuối", "Chuyển buổi chưa được cấu hình cho phép.");
            if (school.PreserveEveryBlank && !before.Select(Place).ToHashSet().SetEquals(after.Select(Place))) E("BLANKS", "", "Lịch cuối", "Thay đổi miền ô trống được bảo vệ.");
            if (school.ProtectAdjacentPairs)
                foreach (var a in before) foreach (var b in before.Where(b => a.ClassId == b.ClassId && a.SubjectId == b.SubjectId && a.Day == b.Day && a.Session == b.Session && b.Period == a.Period + 1))
                {
                    var x = after.Single(l => l.LessonId == a.LessonId); var y = after.Single(l => l.LessonId == b.LessonId);
                    if (x.Day != y.Day || x.Session != y.Session || y.Period != x.Period + 1) E("PAIR", a.LessonId, "Lịch cuối", "Tách hoặc đảo cặp tiết liền kề được bảo vệ.");
                }
            errors.AddRange(SessionQuality.Compare(before, after));
            impacts = SchoolVerifier.Impacts(data, draft, school, after);
            outcomes = SchoolVerifier.Requirements(draft, before, after).Concat(SchoolVerifier.StandingOutcomes(school, draft.Scope.Weeks.Single(), before, after)).ToArray();
            foreach (var r in outcomes.Where(r => r.Strength == "hard" && r.After != 0)) E("HARD_CONSTRAINT", "", r.ConstraintId.ToString(), $"Chưa đạt yêu cầu cứng của {r.TeacherId}: {r.After} đơn vị vi phạm.");
            foreach (var error in SchoolVerifier.Harm(impacts, school)) E("PERSON_HARM", "", "Tác động từng người", error);
            Replay();
            return Report();

            void Replay()
            {
                var active = original.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                var held = new Dictionary<string, LessonPlacement>(StringComparer.Ordinal);
                var sources=data.Lessons.ToDictionary(l=>l.LessonId);var resourceLinks=school.LessonResources.ToDictionary(l=>l.LessonId);
                var removed=new HashSet<string>();
                var destinations=after.ToDictionary(l=>l.LessonId);
                int expected = 1;
                foreach (var op in plan.Steps!)
                {
                    string location = $"Bước {expected}";
                    void Bad(string code, string text) => E(code, op.LessonId, location, text);
                    if (op.Step != expected++) { Bad("STEP_ORDER", "Số bước không liên tục hoặc danh sách đã bị đảo."); return; }
                    if (!original.TryGetValue(op.LessonId, out var identity) || op.TeacherId != identity.TeacherId || op.ClassId != identity.ClassId || op.SubjectId != identity.SubjectId)
                    { Bad("STEP_IDENTITY", "Thao tác sai danh tính/phân công tiết."); return; }
                    if (SchoolVerifier.Locked(data.Lessons.Single(l => l.LessonId == op.LessonId), school)) { Bad("STEP_LOCK", "Thao tác chạm tiết khóa."); return; }
                    if (op.Action == "GỠ")
                    {
                        if (op.From == null || op.To != null || !active.TryGetValue(op.LessonId, out var lesson) || Time(lesson) != op.From || held.ContainsKey(op.LessonId))
                        { Bad("REMOVE_SOURCE", "GỠ phải trỏ đúng tiết đang nằm tại nguồn, chưa ở vùng tạm."); return; }
                        if (draft.Constraints.Any(r => r.Type == "KEEP_LESSONS" && r.LessonIds.Contains(op.LessonId))) { Bad("KEEP_STEP", "Không được GỠ tiết đã chốt giữ nguyên."); return; }
                        if(!removed.Add(op.LessonId)||Time(destinations[op.LessonId])==Time(identity)){Bad("STEP_DIFF","Chỉ được gỡ một lần mỗi mã tiết có thay đổi trong lịch cuối.");return;}
                        active.Remove(op.LessonId); held.Add(op.LessonId, lesson);
                    }
                    else if (op.Action == "ĐẶT")
                    {
                        if (op.To == null || !op.To.Valid || op.From != null || !held.Remove(op.LessonId, out var lesson) || active.ContainsKey(op.LessonId))
                        { Bad("PLACE_POOL", "ĐẶT cần đúng tiết đang giữ tạm và một đích hợp lệ."); return; }
                        var moved = lesson with { Day = op.To.Day, Session = op.To.Session, Period = op.To.Period };
                        if (!school.AllowCrossSession && identity.Session != moved.Session) { Bad("PLACE_SESSION", "Đích chuyển qua buổi chưa được phép."); return; }
                        if(moved!=destinations[op.LessonId])Bad("REPLAY_FINAL","Đích đặt khác vị trí cuối của mã tiết.");
                        active.Add(op.LessonId, moved);
                        // Temporary omissions are allowed. Collision/domain/capacity rules are still enforced at each placement.
                        var partial = active.Values.ToArray();
                        var placementErrors = PlacementErrors(moved, partial);
                        if (placementErrors.Length > 0) { errors.AddRange(placementErrors.Select(e => e with { Code = "PLACE_" + e.Code, Location = location + ": " + e.Location })); return; }
                        var free = draft.Constraints.Concat(SchoolVerifier.Standing(school, draft.Scope.Weeks.Single())).Where(r => r.Type == "MUST_FREE").ToArray();
                        var freeDraft = draft with { Constraints = free };
                        if (SchoolVerifier.Requirements(freeDraft, before, partial).Any(r => r.After > 0 && r.TeacherId == moved.TeacherId && free.Any(f => f.ConstraintId == r.ConstraintId && f.Days.Except(f.ExceptDays).Contains(moved.Day) && f.Sessions.Contains(moved.Session) && f.Periods.Contains(moved.Period))))
                        { Bad("PLACE_HARD", "Đích nằm trong ô bắt buộc rảnh."); return; }
                    }
                    else { Bad("STEP_ACTION", "Chỉ hỗ trợ GỠ và ĐẶT."); return; }
                    // A step transfers one known identity; every other identity retains its membership.
                    if(active.Count+held.Count!=original.Count || active.ContainsKey(op.LessonId)==held.ContainsKey(op.LessonId)){
                        Bad("STEP_INVENTORY","Sai số lượng hoặc vị trí giữ mã tiết sau bước này.");return;
                    }
                }
                if (held.Count != 0 || active.Count != original.Count) E("STRANDED", "", "Vùng tạm cuối", "Còn tiết chưa ĐẶT; bản nháp thiếu tiết không được duyệt.");
                if (!active.Values.OrderBy(l => l.LessonId, StringComparer.Ordinal).SequenceEqual(after.OrderBy(l => l.LessonId, StringComparer.Ordinal))) E("REPLAY_FINAL", "", "Lịch cuối", "Lịch phát lại không bằng lịch cuối được gửi.");

                EngineIssue[] PlacementErrors(LessonPlacement moved,LessonPlacement[] partial)
                {
                    var found=new List<EngineIssue>();void Add(string code,string message)=>found.Add(new(code,moved.LessonId,"Đích ĐẶT",message));
                    var time=Time(moved);var domain=school.ClassDomains.SingleOrDefault(x=>x.ClassId==moved.ClassId);
                    if(data.SourceBlocks(moved.ClassId,moved.Week,time.Day,time.Session,time.Period)||!time.Valid||!school.AllowedSlots.Contains(time)||domain!=null&&!domain.Allowed.Contains(time))Add("DOMAIN","Ngoài miền giờ đã chốt.");
                    if(school.Bans.Any(b=>b.Slot==time&&(b.EntityType=="SCHOOL"||b.EntityType=="CLASS"&&b.EntityId==moved.ClassId||b.EntityType=="TEACHER"&&b.EntityId==moved.TeacherId)))Add("SCHOOL_BAN","Đích nằm trong khung cấm.");
                    var concurrent=partial.Where(l=>l.Week==moved.Week&&Time(l)==time).ToArray();
                    if(concurrent.Count(l=>l.ClassId==moved.ClassId)>1)Add("CLASS_COLLISION","Đích đang có tiết của lớp.");
                    if(concurrent.Count(l=>l.TeacherId==moved.TeacherId)>1)Add("TEACHER_COLLISION","GV đang có tiết tại đích.");
                    if(school.MaxSubjectPerClassSession is int cap&&partial.Count(l=>l.Week==moved.Week&&l.ClassId==moved.ClassId&&l.SubjectId==moved.SubjectId&&l.Day==moved.Day&&l.Session==moved.Session)>cap)Add("CLASS_SUBJECT_LIMIT","Vượt giới hạn môn/lớp/buổi.");
                    var teacher=partial.Where(l=>l.TeacherId==moved.TeacherId&&l.Week==moved.Week&&l.Day==moved.Day).ToArray();var limit=school.TeacherLimits.SingleOrDefault(x=>x.TeacherId==moved.TeacherId);
                    if(limit?.MaxLessonsPerDay is int dayCap&&teacher.Length>dayCap)Add("TEACHER_DAY_LIMIT","Vượt số tiết/ngày.");
                    if(limit?.MaxConsecutive is int runCap){int previous=-10,run=0;foreach(int period in teacher.Where(l=>l.Session==moved.Session).Select(l=>l.Period).Distinct().Order()){run=period==previous+1?run+1:1;if(run>runCap){Add("TEACHER_RUN_LIMIT","Vượt số tiết liên tiếp.");break;}previous=period;}}
                    string room=sources[moved.LessonId].RoomId;
                    if(room!=""){var rule=school.Rooms.Single(r=>r.ResourceId==room);if(!rule.Allowed.Contains(time))Add("RESOURCE_DOMAIN","Phòng chưa mở tại đích.");if(concurrent.Count(l=>sources[l.LessonId].RoomId==room)>rule.Capacity)Add("RESOURCE_COLLISION","Phòng đã đủ sức chứa tại đích.");}
                    foreach(string id in resourceLinks.GetValueOrDefault(moved.LessonId)?.ResourceIds??[]){var rule=school.Resources.Single(r=>r.ResourceId==id);if(!rule.Allowed.Contains(time))Add("RESOURCE_DOMAIN","Tài nguyên chưa mở tại đích.");if(concurrent.Count(l=>resourceLinks.GetValueOrDefault(l.LessonId)?.ResourceIds.Contains(id)==true)>rule.Capacity)Add("RESOURCE_COLLISION","Tài nguyên đã đủ sức chứa tại đích.");}
                    return found.ToArray();
                }
            }
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or InvalidOperationException or NullReferenceException or KeyNotFoundException or OverflowException)
        {
            E("MALFORMED", "", "Dữ liệu kiểm định", "Cấu trúc không hợp lệ; không phát hành biên bản hợp lệ.");
            return Report();
        }
    }
    static Slot Time(LessonPlacement l) => new(l.Day, l.Session, l.Period);
    static (string, int, int, string, int) Place(LessonPlacement l) => (l.ClassId, l.Week, l.Day, l.Session, l.Period);
}
