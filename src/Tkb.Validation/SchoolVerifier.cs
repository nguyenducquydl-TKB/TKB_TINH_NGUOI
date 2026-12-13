using Tkb.Data;
namespace Tkb.Engine;

// Deliberately independent of optimizer metrics, heuristic, IsSafe and PatternEvaluator.
public static class SchoolVerifier
{
    public static string[] ProtectedMetrics=>new[]{"Gaps","TeachingSessions","TeachingDays","MaxGapRun","SplitDays","MaxRun","SaturdayLessons","SoftUnmet"};
    public static CommandConstraint[] Standing(SchoolConfiguration school,int week)=>school.StandingWishes.Where(w=>w.Week==week).Select(w=>new CommandConstraint(w.Id,w.Type,[w.TeacherId],[],w.Days,w.Sessions,w.Periods,w.ExceptDays,w.Strength,w.Weight,w.Limit,w.GroupMetric,"Quy tắc vận hành đã xác nhận",0)).ToArray();
    static CommandDraft StandingDraft(SchoolConfiguration school,int week)=>new CommandDraft(Guid.Parse("00000000-0000-0000-0000-000000000001"),school.TenantId,"Quy tắc vận hành đã xác nhận",new(Guid.Parse("00000000-0000-0000-0000-000000000002"),1,""),new([week],"ALL_RELATED_TEACHERS"),Standing(school,week).SelectMany(c=>c.TeacherIds).Distinct().ToArray(),Standing(school,week),[],"tkb.command.v2","SERVER_CONFIG",null){Calendar=school.WishCalendar};
    public static ConstraintOutcome[] StandingOutcomes(SchoolConfiguration school,int week,LessonPlacement[] old,LessonPlacement[] next)=>Requirements(StandingDraft(school,week),old,next);
    public static EngineIssue[] Configuration(NormalizedData data, SchoolConfiguration s, Guid tenant)
    {
        var errors = new List<EngineIssue>();
        void E(string message) => errors.Add(new("SCHOOL_CONFIG", "", "Cấu hình trường", message));
        if(s.SetupDatasetHash is not null && s.SetupDatasetHash!=data.NormalizedHash) E("Lịch đã thay đổi. Admin cần xác nhận lại quy tắc cho bản lịch mới.");
        if(s.SetupSignature!=null && data.Activities.Length>0 && s.ActivityRosterReviewed!=true)E("Admin cần xác nhận lại giáo viên tham gia hoạt động của lịch cũ.");
        if(s.MorningLastPeriod is <1 or >5 || s.AfternoonFirstPeriod is <1 or >5)E("Ranh giới nối trưa phải nằm trong tiết 1–5.");
        foreach(var activity in data.Activities){
            var participation=s.ActivityParticipants.SingleOrDefault(p=>p.ActivityId==activity.ActivityId);
            if(participation==null||!participation.Confirmed||participation.TeacherIds.Any(id=>!data.Teachers.Any(t=>t.Id==id)))E("Chưa xác nhận giáo viên tham gia hoạt động "+activity.ActivityId);
            var time=new Slot(activity.Day,activity.Session,activity.Period);
            foreach(string id in activity.ClassIds)if(!s.Bans.Any(b=>b.EntityType=="CLASS"&&b.EntityId==id&&b.Slot==time))E("Thiếu occupancy cố định của lớp tại hoạt động "+activity.ActivityId);
            foreach(string id in participation?.TeacherIds??[])if(!s.Bans.Any(b=>b.EntityType=="TEACHER"&&b.EntityId==id&&b.Slot==time))E("Thiếu occupancy cố định của giáo viên tại hoạt động "+activity.ActivityId);
        }
        if(s.ActivityParticipants.Select(p=>p.ActivityId).Distinct().Count()!=s.ActivityParticipants.Length||s.ActivityParticipants.Any(p=>!data.Activities.Any(a=>a.ActivityId==p.ActivityId)))E("Khai báo hoạt động trùng hoặc ngoài nguồn.");
        if(s.AllowedSlots==null||s.ClassDomains==null||s.Bans==null||s.TeacherLimits==null||s.Rooms==null||s.Resources==null||s.LessonResources==null||s.StandingWishes==null||s.NonTargetMetricIncreases==null||s.LockedLessonIds==null||s.LockedSubjectIds==null){E("Cấu hình thiếu danh sách bắt buộc.");return errors.ToArray();}
        if (s.Schema != "tkb.school.v1" || s.TenantId != tenant || s.Version < 1 || !s.Acknowledged) E("Cấu hình chưa được xác nhận, sai trường hoặc sai phiên bản.");
        if(!System.Text.RegularExpressions.Regex.IsMatch(s.AcademicYear,@"^20[0-9]{2}-20[0-9]{2}$")||s.Term is not("1" or "2" or "3"))E("Cần khai báo năm học và học kỳ để gắn ngữ cảnh tuần.");
        if(s.CalendarDates==null||s.LessonBlocks==null){E("Thiếu calendarDates/lessonBlocks.");return errors.ToArray();}
        if(s.CalendarDates.Select(d=>(d.Week,d.Day)).Distinct().Count()!=s.CalendarDates.Length||s.CalendarDates.Select(d=>d.Date).Distinct().Count()!=s.CalendarDates.Length||s.CalendarDates.Any(d=>d.Week<1||d.Week>53||d.Day<2||d.Day>7||(int)d.Date.DayOfWeek+1!=d.Day))E("Bảng ngày–tuần trùng hoặc thứ không khớp ngày lịch.");
        if(s.LessonBlocks.Select(b=>b.BlockId).Distinct().Count()!=s.LessonBlocks.Length||s.LessonBlocks.Any(b=>b.LessonIds==null||b.Length<2||b.Length!=b.LessonIds.Length||b.LessonIds.Any(id=>!data.Lessons.Any(l=>l.LessonId==id))))E("Khối tiết cần ID duy nhất và đủ thành viên.");
        if(s.HarmMode is not ("STRICT_NO_HARM" or "CONFIGURED_LIMITS"))E("Chế độ bảo vệ đồng nghiệp không hợp lệ.");
        if(s.LessonBlocks.SelectMany(b=>b.LessonIds).Distinct().Count()!=s.LessonBlocks.Sum(b=>b.Length))E("Một tiết thuộc nhiều khối.");
        foreach(var b in s.LessonBlocks){var ls=b.LessonIds.Select(id=>data.Lessons.FirstOrDefault(l=>l.LessonId==id)).ToArray();
         if(ls.Any(l=>l==null)||ls.Length<2)continue;
         if(ls.Select(l=>(l!.TeacherId,l.ClassId,l.SubjectId,l.Week,l.Day,l.Session)).Distinct().Count()!=1||ls[0]!.Session!=b.Session||!ls.Select(l=>l!.Period).SequenceEqual(Enumerable.Range(ls[0]!.Period,ls.Length)))E("Khối cần các tiết cùng phân công, cùng buổi và đúng thứ tự liên tiếp.");}

        bool Slots(Slot[] slots) => slots.Length > 0 && slots.Length <= 60 && slots.All(x => x.Valid) && slots.Select(x => x.Key).Distinct().Count() == slots.Length;
        if (!Slots(s.AllowedSlots)) E("Miền giờ toàn trường phải khai báo rõ trong thứ 2–7, sáng/chiều, tiết 1–5.");
        if (s.MaxSubjectPerClassSession is < 1 or > 10) E("Giới hạn môn/lớp/buổi ngoài miền 1–10; null nghĩa chưa cấu hình luật này.");
        int[] weights = { s.WeightLunch, s.WeightSingle, s.WeightGap, s.WeightSplit, s.WeightLongRun, s.WeightSaturday };
        if (weights.Any(w => w is < 0 or > 1000) || new[] { s.NonTargetMaxScoreIncrease, s.NonTargetMaxLunchIncrease, s.NonTargetMaxSingleIncrease, s.NonTargetMaxLongGapIncrease }.Any(x => x is < 0 or > 1000)) E("Trọng số hoặc ngưỡng bất lợi ngoài miền 0–1000.");
        if (s.ClassDomains.Select(x => x.ClassId).Distinct().Count() != s.ClassDomains.Length || s.ClassDomains.Any(x => !data.Classes.Any(c => c.Id == x.ClassId) || !Slots(x.Allowed) || x.Allowed.Any(t => !s.AllowedSlots.Contains(t)))) E("Miền giờ lớp trùng/ngoài danh mục hoặc ngoài miền giờ trường.");
        if (s.Bans.Any(x => !x.Slot.Valid || (x.EntityType switch { "SCHOOL" => x.EntityId != "", "TEACHER" => !data.Teachers.Any(t => t.Id == x.EntityId), "CLASS" => !data.Classes.Any(t => t.Id == x.EntityId), _ => true }))) E("Khung cấm dùng loại hoặc mã chưa hỗ trợ.");
        if (s.TeacherLimits.Select(x => x.TeacherId).Distinct().Count() != s.TeacherLimits.Length || s.TeacherLimits.Any(x => !data.Teachers.Any(t => t.Id == x.TeacherId) || x.MaxLessonsPerDay is < 1 or > 10 || x.MaxConsecutive is < 1 or > 5 || new[] { x.MaxScoreIncrease, x.MaxLunchIncrease, x.MaxSingleIncrease, x.MaxLongGapIncrease }.Any(n => n is < 0 or > 1000))) E("Giới hạn GV trùng, không rõ mã hoặc sai tham số.");
        if(s.LockedLessonIds.Distinct().Count()!=s.LockedLessonIds.Length||s.LockedLessonIds.Any(id=>!data.Lessons.Any(l=>l.LessonId==id))||s.LockedSubjectIds.Distinct().Count()!=s.LockedSubjectIds.Length||s.LockedSubjectIds.Any(id=>!data.Subjects.Any(x=>x.Id==id)))E("Mã tiết/môn khóa trùng hoặc không có trong dataset.");
        bool Thresholds(Dictionary<string,int>? d)=>d==null||d.All(p=>ProtectedMetrics.Contains(p.Key)&&p.Value is >=0 and <=1000);
        if(!Thresholds(s.NonTargetMetricIncreases)||s.TeacherLimits.Any(t=>!Thresholds(t.MetricIncreases)))E("Tên chỉ số hoặc ngưỡng bất lợi chưa được hỗ trợ.");
        if(s.StandingWishes.Length>500||s.StandingWishes.Select(w=>w.Id).Distinct().Count()!=s.StandingWishes.Length||s.StandingWishes.Any(w=>w.Id==Guid.Empty||w.Week<1||w.Week>53||!data.Scope.Weeks.Contains(w.Week)||w.Type is not("MUST_FREE" or "AVOID_SLOT" or "GROUP_SESSIONS" or "MAX_SESSIONS")))E("Nguyện vọng vận hành theo tuần thiếu mã, sai phạm vi hoặc ngoài khả năng.");
        else foreach(int week in s.StandingWishes.Select(w=>w.Week).Distinct()){
            var draft=StandingDraft(s,week)with{DatasetVersion=new(Guid.Parse("00000000-0000-0000-0000-000000000002"),1,data.NormalizedHash)};
            if(!CommandRules.Validate(draft,data,resourcesVerified:true,maxConstraints:500).CanConfirm)E("Nguyện vọng vận hành chưa được định danh/chốt rõ hoặc mâu thuẫn.");
        }
        foreach (var rules in new[] { s.Rooms, s.Resources })
            if (rules.Select(r => r.ResourceId).Distinct().Count() != rules.Length || rules.Any(r => string.IsNullOrWhiteSpace(r.ResourceId) || r.Capacity is < 1 or > 20 || !Slots(r.Allowed))) E("Danh mục phòng/tài nguyên trùng, thiếu miền giờ hoặc sai sức chứa.");
        if(s.RoomsNotRequired&&(data.Lessons.Any(l=>l.RoomId!="")||s.Rooms.Length>0))E("Đã khai báo không dùng phòng nhưng nguồn có phòng.");
        if(s.ResourcesNotRequired&&(s.Resources.Length>0||s.LessonResources.Length>0))E("Đã khai báo không dùng tài nguyên nhưng nguồn có ánh xạ tài nguyên.");
        if ((data.Lessons.Any(l => l.RoomId != "") || s.Rooms.Length > 0) && (!s.RoomMappingComplete || data.Lessons.Any(l => l.RoomId == "" || !s.Rooms.Any(r => r.ResourceId == l.RoomId)))) E("Có dữ liệu phòng: cần ánh xạ đầy đủ từng tiết và danh mục phòng được xác nhận.");
        if ((s.LessonResources.Length > 0 || s.Resources.Length > 0) && !s.ResourceMappingComplete) E("Ánh xạ tài nguyên chưa được xác nhận đủ.");
        if (s.LessonResources.Select(x => x.LessonId).Distinct().Count() != s.LessonResources.Length || s.LessonResources.Any(x => !data.Lessons.Any(l => l.LessonId == x.LessonId) || x.ResourceIds.Distinct().Count() != x.ResourceIds.Length || x.ResourceIds.Any(id => !s.Resources.Any(r => r.ResourceId == id)))) E("Ánh xạ tiết–tài nguyên sai mã, trùng hoặc thiếu danh mục.");
        return errors.ToArray();
    }

    public static bool Locked(NormalizedLesson lesson,SchoolConfiguration school)=>lesson.Locked||school.LockedLessonIds.Contains(lesson.LessonId)||school.LockedSubjectIds.Contains(lesson.SubjectId);
    public static EngineIssue[] LockConflicts(NormalizedData data, CommandDraft command, SchoolConfiguration school)
    {
        var issues=data.Lessons.Where(l=>Locked(l,school)&&command.Scope.Weeks.Contains(l.Week)&&command.Constraints.Any(c=>c.Type=="MUST_FREE"&&c.TeacherIds.Contains(l.TeacherId)&&c.Days.Except(c.ExceptDays).Contains(l.Day)&&c.Sessions.Contains(l.Session)&&c.Periods.Contains(l.Period))).Select(l=>new EngineIssue("CONFLICT_CONFIG_LOCK",l.LessonId,l.TeacherCell+" / "+l.ClassCell,"Tiết khóa trong cấu hình nằm ở ô yêu cầu bắt buộc rảnh; cần người dùng quyết định.")).ToArray().ToList();
        var kept=command.Constraints.Where(c=>c.Type=="KEEP_LESSONS").SelectMany(c=>c.LessonIds).ToHashSet();
        foreach(var c in command.Constraints.Where(c=>c.Type=="PLACE_LESSON" && c.Strength=="hard" && c.LessonIds.Length==1 && c.Days.Length==1 && c.Sessions.Length==1 && c.Periods.Length==1)){
            var l=data.Lessons.FirstOrDefault(l=>l.LessonId==c.LessonIds[0]);if(l==null)continue;
            var target=new Slot(c.Days[0],c.Sessions[0],c.Periods[0]);
            if(target==new Slot(l.Day,l.Session,l.Period))continue;
            bool fixedLesson(NormalizedLesson lesson)=>Locked(lesson,school)||kept.Contains(lesson.LessonId);
            var occupants=data.Lessons.Where(x=>x.Week==l.Week&&x.Day==target.Day&&x.Session==target.Session&&x.Period==target.Period);
            string? reason=fixedLesson(l)?"Tiết cần dời đã khóa hoặc phải giữ nguyên.":
                occupants.Any(x=>fixedLesson(x)&&(x.ClassId==l.ClassId||x.TeacherId==l.TeacherId))?"Đích có tiết khóa của lớp hoặc giáo viên.":
                data.SourceBlocks(l.ClassId,l.Week,target.Day,target.Session,target.Period)||!school.AllowedSlots.Contains(target)||school.ClassDomains.Any(d=>d.ClassId==l.ClassId&&!d.Allowed.Contains(target))||
                school.Bans.Any(b=>b.Slot==target&&(b.EntityType=="SCHOOL"||b.EntityType=="CLASS"&&b.EntityId==l.ClassId||b.EntityType=="TEACHER"&&b.EntityId==l.TeacherId))?"Đích ngoài miền dạy hoặc bị chặn bởi hoạt động.":
                !school.AllowCrossSession&&target.Session!=l.Session?"Trường yêu cầu giữ nguyên buổi của lớp.":
                school.PreserveEveryBlank&&!occupants.Any(x=>x.ClassId==l.ClassId)?"Ô đích là ô trống của lớp được trường bảo vệ.":null;
            if(reason!=null)issues.Add(new("PLACE_DOMAIN",l.LessonId,l.TeacherCell+" / "+l.ClassCell,reason));
        }
        return issues.ToArray();
    }
    static Slot Time(LessonPlacement l) => new(l.Day, l.Session, l.Period);
    public static LessonPlacement[] Original(NormalizedData data, int week) => data.Lessons.Where(l => l.Week == week).Select(l => new LessonPlacement(l.LessonId, l.TeacherId, l.ClassId, l.SubjectId, l.Week, l.Day, l.Session, l.Period)).ToArray();
    public static EngineIssue[] Policies(NormalizedData data, SchoolConfiguration s, LessonPlacement[] schedule, bool checkStanding = true)
    {
        var errors = new List<EngineIssue>();
        void E(string code, LessonPlacement l, string message)
        {
            var source = data.Lessons.FirstOrDefault(x => x.LessonId == l.LessonId);
            errors.Add(new(code, l.LessonId, $"{l.ClassId} · tuần {l.Week}, thứ {l.Day} {l.Session} tiết {l.Period} · {source?.TeacherCell} / {source?.ClassCell}", message));
        }
        foreach (var l in schedule)
        {
            var t = Time(l); var domain = s.ClassDomains.SingleOrDefault(x => x.ClassId == l.ClassId);
            if (!t.Valid || data.SourceBlocks(l.ClassId,l.Week,t.Day,t.Session,t.Period) || !s.AllowedSlots.Contains(t) || (domain != null && !domain.Allowed.Contains(t))) E("DOMAIN", l, "Ngoài miền giờ trường/lớp đã chốt.");
            if (s.Bans.Any(x => x.Slot == t && (x.EntityType == "SCHOOL" || x.EntityType == "TEACHER" && x.EntityId == l.TeacherId || x.EntityType == "CLASS" && x.EntityId == l.ClassId))) E("SCHOOL_BAN", l, "Tiết nằm trong khung cấm đã cấu hình.");
        }
        foreach (var g in schedule.GroupBy(l => (l.Week, l.Day, l.Session, l.Period, l.TeacherId)).Where(g => g.Count() > 1)) foreach (var l in g) E("TEACHER_COLLISION", l, "Giáo viên trùng thời điểm.");
        foreach (var g in schedule.GroupBy(l => (l.Week, l.Day, l.Session, l.Period, l.ClassId)).Where(g => g.Count() > 1)) foreach (var l in g) E("CLASS_COLLISION", l, "Lớp trùng thời điểm.");
        if (s.MaxSubjectPerClassSession is int max) foreach (var g in schedule.GroupBy(l => (l.Week, l.ClassId, l.SubjectId, l.Day, l.Session)).Where(g => g.Count() > max)) E("CLASS_SUBJECT_LIMIT", g.First(), "Vượt số tiết môn/lớp/buổi đã cấu hình, tính cả tiết khóa.");
        foreach (var limit in s.TeacherLimits)
        {
            var lessons = schedule.Where(l => l.TeacherId == limit.TeacherId).ToArray();
            if (limit.MaxLessonsPerDay is int perDay) foreach (var g in lessons.GroupBy(l => (l.Week, l.Day)).Where(g => g.Count() > perDay)) E("TEACHER_DAY_LIMIT", g.First(), "Vượt số tiết/ngày của GV.");
            if (limit.MaxConsecutive is int run) foreach (var g in lessons.GroupBy(l => (l.Week, l.Day, l.Session))) if (MaxRun(g.Select(x => x.Period)) > run) E("TEACHER_RUN_LIMIT", g.First(), "Vượt số tiết liên tiếp của GV trong một buổi.");
        }
        foreach(var b in s.LessonBlocks){var members=b.LessonIds.Select(id=>schedule.FirstOrDefault(l=>l.LessonId==id)).ToArray();
            if(members.All(l=>l==null))continue;
            if(members.Any(l=>l==null)){E("BLOCK",schedule.First(),"Khối thiếu thành viên.");continue;}
            var first=members[0]!;
            if(members.Where((l,i)=>l!.Day!=first.Day||l.Session!=first.Session||l.Week!=first.Week||l.Period!=first.Period+i).Any())E("BLOCK",first,"Tách hoặc đảo khối tiết.");
        }
        var sourceById=data.Lessons.ToDictionary(x=>x.LessonId);
        var resourceByLesson=s.LessonResources.ToDictionary(x=>x.LessonId);
        var bindings = new List<(string Resource, LessonPlacement Lesson)>();
        foreach (var l in schedule)
        {
            var source = sourceById[l.LessonId];
            if (source.RoomId != "") bindings.Add(("ROOM:" + source.RoomId, l));
            foreach (var id in resourceByLesson.GetValueOrDefault(l.LessonId)?.ResourceIds ?? []) bindings.Add(("RESOURCE:" + id, l));
        }
        foreach (var g in bindings.GroupBy(x => (x.Resource, x.Lesson.Week, x.Lesson.Day, x.Lesson.Session, x.Lesson.Period)))
        {
            bool room = g.Key.Resource.StartsWith("ROOM:", StringComparison.Ordinal);
            string id = g.Key.Resource[(room ? 5 : 9)..]; var rule = (room ? s.Rooms : s.Resources).Single(x => x.ResourceId == id);
            if (g.Count() > rule.Capacity) E("RESOURCE_COLLISION", g.First().Lesson, $"Trùng/vượt sức chứa {g.Key.Resource}.");
            if (!rule.Allowed.Contains(Time(g.First().Lesson))) E("RESOURCE_DOMAIN", g.First().Lesson, $"Ngoài miền giờ {g.Key.Resource}.");
        }
        int week=schedule.FirstOrDefault()?.Week??0;
        foreach(var r in (checkStanding?StandingOutcomes(s,week,schedule,schedule):[]).Where(r=>r.Strength=="hard"&&r.After>0)){
            var l=schedule.First(x=>x.TeacherId==r.TeacherId);E("STANDING_HARD_WISH",l,"Vi phạm nguyện vọng vận hành cứng đã xác nhận: "+r.ConstraintId);
        }
        return errors.ToArray();
    }
    static int MaxRun(IEnumerable<int> source)
    {
        int run = 0, longest = 0, previous = -10;
        foreach (int p in source.Distinct().Order()) { run = p == previous + 1 ? run + 1 : 1; longest = Math.Max(longest, run); previous = p; }
        return longest;
    }
    public static PersonMetrics Measure(LessonPlacement[] schedule, string teacher, SchoolConfiguration s)
    {
        var rows = schedule.Where(l => l.TeacherId == teacher).ToArray(); int gaps = 0, singles = 0, longGaps = 0, lunch = 0, split = 0, maxRun = 0, maxGap = 0;
        foreach (var g in rows.GroupBy(l => (l.Week, l.Day, l.Session)))
        {
            int[] p = g.Select(x => x.Period).Distinct().Order().ToArray(); if (p.Length == 1) singles++;
            gaps += p[^1] - p[0] + 1 - p.Length; maxRun = Math.Max(maxRun, MaxRun(p));
            for (int i = 1; i < p.Length; i++){maxGap=Math.Max(maxGap,p[i]-p[i-1]-1);if (p[i] - p[i - 1] >= 3) longGaps++;}
        }
        foreach (var g in rows.GroupBy(l => (l.Week, l.Day)))
        {
            if (g.Any(l => l.Session == "AM") && g.Any(l => l.Session == "PM")) split++;
            if (g.Any(l => l.Session == "AM" && l.Period == s.MorningLastPeriod) && g.Any(l => l.Session == "PM" && l.Period == s.AfternoonFirstPeriod)) lunch++;
        }
        int score = rows.Count(x => x.Day == 7) * s.WeightSaturday + lunch * s.WeightLunch + singles * s.WeightSingle + gaps * s.WeightGap + split * s.WeightSplit + Math.Max(0, maxRun - 4) * s.WeightLongRun;
        return new(rows.Length, score, gaps, singles, lunch, longGaps, split, maxRun,rows.Select(x=>(x.Day,x.Session)).Distinct().Count(),rows.Select(x=>x.Day).Distinct().Count(),maxGap,rows.Count(x=>x.Day==7));
    }
    public static TeacherImpact[] Impacts(NormalizedData data, CommandDraft command, SchoolConfiguration school, LessonPlacement[] next)
    {
        var old = Original(data, command.Scope.Weeks.Single()); var standing=StandingOutcomes(school,command.Scope.Weeks.Single(),old,next);var locations = old.ToDictionary(x => x.LessonId, Time);
        return old.Select(x => x.TeacherId).Distinct().Order(StringComparer.Ordinal).Select(t => {
            var before = Measure(old, t, school); var after = Measure(next, t, school);
            return new TeacherImpact(t, command.Constraints.Any(c => c.Type is not ("KEEP_LESSONS" or "MAX_MOVED_LESSONS") && c.TeacherIds.Contains(t)), before, after, after.Score - before.Score,
                next.Count(l => l.TeacherId == t && locations.TryGetValue(l.LessonId, out var initial) && initial != Time(l)),standing.Where(r=>r.TeacherId==t&&r.Strength=="soft").Sum(r=>r.Before*r.Weight!.Value),standing.Where(r=>r.TeacherId==t&&r.Strength=="soft").Sum(r=>r.After*r.Weight!.Value),standing.Where(r=>r.TeacherId==t&&r.Strength=="soft"&&r.Type=="AVOID_SLOT").Sum(r=>r.Before),standing.Where(r=>r.TeacherId==t&&r.Strength=="soft"&&r.Type=="AVOID_SLOT").Sum(r=>r.After));
        }).ToArray();
    }
    public static string[] Harm(TeacherImpact[] impacts, SchoolConfiguration s)
    {
        var errors = new List<string>();
        foreach (var p in impacts)
        {
            var limit = s.TeacherLimits.SingleOrDefault(x => x.TeacherId == p.TeacherId);
            if(s.HarmMode=="STRICT_NO_HARM"&&!p.Requested&&(p.After.Gaps>p.Before.Gaps||p.After.TeachingSessions>p.Before.TeachingSessions||p.After.SingleSessions>p.Before.SingleSessions||p.After.LunchBridges>p.Before.LunchBridges||p.SoftAfter>p.SoftBefore||p.SoftAvoidAfter>p.SoftAvoidBefore||Math.Max(0,p.After.MaxRun-4)>Math.Max(0,p.Before.MaxRun-4)))errors.Add("STRICT_NO_HARM: chỉ số đồng nghiệp tăng: "+p.TeacherId);
            // Q77.10 PlanImpact severe criteria, compared per person even for requested teachers.
            if(p.After.TeachingSessions>p.Before.TeachingSessions||p.After.TeachingDays>p.Before.TeachingDays||p.After.SingleSessions>p.Before.SingleSessions||p.After.Gaps-p.Before.Gaps>=2||p.After.LongGapRuns>p.Before.LongGapRuns||p.After.LunchBridges>p.Before.LunchBridges||(p.After.MaxRun>=5&&p.After.MaxRun>p.Before.MaxRun))errors.Add("Bất lợi nghiêm trọng theo tiêu chí Q77.10: "+p.TeacherId);
            var deltas=new Dictionary<string,int>{{"Gaps",p.After.Gaps-p.Before.Gaps},{"TeachingSessions",p.After.TeachingSessions-p.Before.TeachingSessions},{"TeachingDays",p.After.TeachingDays-p.Before.TeachingDays},{"MaxGapRun",p.After.MaxGapRun-p.Before.MaxGapRun},{"SplitDays",p.After.SplitDays-p.Before.SplitDays},{"MaxRun",p.After.MaxRun-p.Before.MaxRun},{"SaturdayLessons",p.After.SaturdayLessons-p.Before.SaturdayLessons},{"SoftUnmet",p.SoftAfter-p.SoftBefore}};
            foreach(var metric in deltas){int? cap=limit?.MetricIncreases?.TryGetValue(metric.Key,out int threshold)==true?threshold:p.Requested?null:s.NonTargetMetricIncreases.GetValueOrDefault(metric.Key);if(cap.HasValue&&metric.Value>cap.Value)errors.Add("Vượt ngưỡng "+metric.Key+" của "+p.TeacherId);}
            int? score = limit?.MaxScoreIncrease ?? (p.Requested ? null : s.NonTargetMaxScoreIncrease);
            int? lunch = limit?.MaxLunchIncrease ?? (p.Requested ? null : s.NonTargetMaxLunchIncrease);
            int? single = limit?.MaxSingleIncrease ?? (p.Requested ? null : s.NonTargetMaxSingleIncrease);
            int? gaps = limit?.MaxLongGapIncrease ?? (p.Requested ? null : s.NonTargetMaxLongGapIncrease);
            if (score.HasValue && p.ScoreIncrease > score || lunch.HasValue && p.After.LunchBridges - p.Before.LunchBridges > lunch || single.HasValue && p.After.SingleSessions - p.Before.SingleSessions > single || gaps.HasValue && p.After.LongGapRuns - p.Before.LongGapRuns > gaps) errors.Add("Vượt ngưỡng bất lợi cá nhân: " + p.TeacherId);
        }
        return errors.ToArray();
    }
    public static ConstraintOutcome[] Requirements(CommandDraft command, LessonPlacement[] old, LessonPlacement[] next)
    {
        int Units(CommandConstraint c, string teacher, LessonPlacement[] schedule)
        {
            var activeDays=c.Days.Except(c.ExceptDays).Where(day=>c.EffectiveFrom==null||command.Calendar!.Dates.Any(d=>command.Scope.Weeks.Contains(d.Week)&&d.Day==day&&d.Date>=c.EffectiveFrom&&d.Date<=c.EffectiveTo)).ToArray();
            if(c.Type=="ALLOWED_DAYS")return schedule.Count(l=>command.Scope.Weeks.Contains(l.Week)&&l.TeacherId==teacher&&!activeDays.Contains(l.Day));
            var scoped = schedule.Where(l => command.Scope.Weeks.Contains(l.Week) && l.TeacherId == teacher && activeDays.Contains(l.Day) && c.Sessions.Contains(l.Session) && c.Periods.Contains(l.Period)).ToArray();
            if (c.Type is "AVOID_SLOT" or "MUST_FREE") return scoped.Length;
            if (c.Type == "PLACE_LESSON") return c.LessonIds.Count(id=>!old.Any(b=>b.LessonId==id && scoped.Any(l=>l.LessonId==id && l.ClassId==b.ClassId && l.SubjectId==b.SubjectId && l.TeacherId==b.TeacherId)));
            if (c.Type == "MAX_DAYS") return Math.Max(0,scoped.Select(l=>l.Day).Distinct().Count()-c.Limit!.Value);
            if (c.Type is "MAX_PER_SESSION" or "MAX_RUN"){
                var peaks=scoped.GroupBy(l=>(l.Day,l.Session)).Select(g=>c.Type=="MAX_RUN"?MaxRun(g.Select(l=>l.Period)):g.Count());
                return Math.Max(0,peaks.DefaultIfEmpty().Max()-c.Limit!.Value);
            }
            if (c.Type == "MAX_SESSIONS") return Math.Max(0, scoped.Select(l => (l.Day, l.Session)).Distinct().Count() - c.Limit!.Value);
            if (c.Type == "KEEP_LESSONS") return c.LessonIds.Count(id => old.Any(a => a.LessonId == id && a.TeacherId == teacher) && !schedule.Any(b => b.LessonId == id && Time(b) == Time(old.Single(a => a.LessonId == id))));
            if (c.Type == "MAX_MOVED_LESSONS") return Math.Max(0, schedule.Count(b => old.Any(a => a.LessonId == b.LessonId && Time(a) != Time(b))) - c.Limit!.Value);
            if(c.GroupMetric=="NO_LUNCH_BRIDGE")return scoped.GroupBy(l=>l.Day).Count(g=>g.Any(l=>l.Session=="AM"&&l.Period==(command.Calendar?.MorningLastPeriod??5))&&g.Any(l=>l.Session=="PM"&&l.Period==(command.Calendar?.AfternoonFirstPeriod??1)));
            if (c.Type == "GROUP_SESSIONS") return scoped.GroupBy(l => (l.Day, l.Session)).Sum(g => c.GroupMetric == "NO_SINGLE_SESSION" ? (g.Count() == 1 ? 1 : 0) : Enumerable.Range(g.Min(l=>l.Period),g.Max(l=>l.Period)-g.Min(l=>l.Period)+1).Count(period=>!g.Any(l=>l.Period==period)&&(command.Calendar==null||command.Calendar.Slots.Contains(new(g.Key.Day,g.Key.Session,period)))&&c.ProtectedBreaks?.Contains(new(g.Key.Day,g.Key.Session,period))!=true));
            throw new InvalidDataException("Loại yêu cầu ngoài khả năng engine.");
        }
        return command.Constraints.SelectMany(c => (c.Type == "MAX_MOVED_LESSONS" ? new[] { "ALL" } : c.TeacherIds).Select(t => new ConstraintOutcome(c.ConstraintId, c.Type, t, c.Strength, c.Weight, Units(c, t, old), Units(c, t, next)))).ToArray();
    }
}
