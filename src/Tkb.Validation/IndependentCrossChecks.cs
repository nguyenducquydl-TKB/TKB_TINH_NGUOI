using Tkb.Data;
namespace Tkb.Engine;
public static partial class IndependentVerifier
{
    // Recompute counts from identities and original coordinates, independently of solver and report counters.
    internal static bool MatchesPublished(ValidationContext c,LessonPlacement[] after,TeacherImpact[] people,ConstraintOutcome[] outcomes,IndependentReport check)
    {
        int week=c.Command.Draft.Scope.Weeks.Single();
        var before=c.Snapshot.Lessons.Where(l=>l.Week==week).Select(l=>new LessonPlacement(l.LessonId,l.TeacherId,l.ClassId,l.SubjectId,l.Week,l.Day,l.Session,l.Period)).ToArray();
        var old=before.ToDictionary(l=>l.LessonId);
        var compiled=c.Command.Compiled??WishCompiler.Compile(c.Command.Draft with{Calendar=c.School.WishCalendar});
        var requests=compiled.Rules.Where(r=>r.RuleType is not ("KEEP_LESSONS" or "MAX_MOVED_LESSONS")).Select(r=>r.TeacherId).ToHashSet();
        if(people.Select(p=>p.TeacherId).Distinct().Count()!=people.Length)return false;
        var teacher=before.ToLookup(l=>l.TeacherId);var next=after.ToLookup(l=>l.TeacherId);
        foreach(var p in people)
            if(p.Before.Lessons!=teacher[p.TeacherId].Count()||p.After.Lessons!=next[p.TeacherId].Count()||
               p.MovedLessons!=next[p.TeacherId].Count(l=>Moved(old[l.LessonId],l))||
               p.Requested!=requests.Contains(p.TeacherId)||p.ScoreIncrease!=p.After.Score-p.Before.Score)return false;
        var expected=new List<ConstraintOutcome>();
        var done=check.Predicates.ToDictionary(r=>(r.RuleId,r.TeacherId));
        foreach(var r in compiled.Rules){
            if(!done.TryGetValue((r.RuleId,r.TeacherId),out var actual))return false;
            int baseline=Math.Max(0,Evaluate(r.Predicate,before,before)-r.Predicate.Target);
            expected.Add(new(r.SourceConstraintId,r.RuleType,r.TeacherId,r.Strength.ToLowerInvariant(),r.Priority,baseline,Math.Max(0,actual.Actual-actual.Target)));
        }
        foreach(var r in c.School.StandingWishes.Where(r=>r.Week==week))
            expected.Add(new(r.Id,r.Type,r.TeacherId,r.Strength,r.Weight,Standing(r,before,c.School),Standing(r,after,c.School)));
        return expected.Count==outcomes.Length&&expected.ToHashSet().SetEquals(outcomes);
    }

    internal static EngineIssue[] TravelDependencies(ValidationContext c,LessonPlacement[] before,LessonPlacement[] after)
    {
        if(c.School.TravelNotRequired||c.Snapshot.Lessons.All(l=>l.RoomId==""))return [];
        var rooms=c.Snapshot.Lessons.ToDictionary(l=>l.LessonId,l=>l.RoomId);
        var old=before.ToDictionary(l=>l.LessonId);
        var cells=after.ToLookup(l=>(l.TeacherId,l.Week,l.Day,l.Session,l.Period));
        var issues=new List<EngineIssue>();
        foreach(var a in after)foreach(var b in cells[(a.TeacherId,a.Week,a.Day,a.Session,a.Period+1)]){
            if(!Moved(a,old[a.LessonId])&&!Moved(b,old[b.LessonId]))continue;
            string from=rooms[a.LessonId],to=rooms[b.LessonId];
            if(from.Length==0 || to.Length==0 || from==to)continue;
            issues.Add(new("IV_TRAVEL_DATA",b.LessonId,a.TeacherId,
                $"Thứ {a.Day}, {a.Session} tiết {a.Period}–{b.Period}: {from} → {to}. Cần vị trí hai phòng, thời gian đi giữa phòng và số phút nghỉ giữa hai tiết để xác nhận lượt chuyển phòng này."));
        }
        return issues.ToArray();
    }

    public static string MissingDetail(string dimension)=>dimension switch{
        "Room"=>"Cần mã phòng của từng tiết liên quan, giờ mở và sức chứa đã xác nhận.",
        "Equipment"=>"Cần danh sách thiết bị dùng cho từng tiết, số lượng và giờ sử dụng.",
        "Travel"=>"Cần vị trí phòng hoặc cơ sở, thời gian đi giữa hai nơi và số phút nghỉ giữa các tiết liên tiếp.",
        "SharedEvent"=>"Cần khung giờ hoạt động và danh sách lớp, giáo viên tham gia đã xác nhận.",
        _=>"Cần đối chiếu dữ liệu nguồn của chiều này."};
}

