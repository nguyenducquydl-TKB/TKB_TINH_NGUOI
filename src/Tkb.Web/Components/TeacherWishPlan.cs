using Tkb.Data;

namespace Tkb.Web.Components;

public sealed record TeacherWish(Guid Id, string TeacherId, int Week, string Preset, string Strength,
    int Day = 0, string Session = "ALL", string LessonId = "", int Limit = 4, int Weight = 10, int FromPeriod = 1, int ToPeriod = 1, int DayMask = 0)
{
    public int ExceptDayMask {get;init;}
    public int[] ExceptDays=>Enumerable.Range(2,6).Where(d=>(ExceptDayMask & (1<<d))!=0).ToArray();
    public CalendarSlot[]? Breaks {get;init;}
    public static readonly (string Key, string Label)[] Presets = [
        ("FREE_LESSON","Rảnh một tiết đang dạy"), ("PLACE_LESSON","Dời một tiết đến giờ cụ thể"),
        ("TIME_RANGE","Rảnh một khoảng tiết"), ("FREE_SESSION","Rảnh một buổi"), ("FREE_DAY","Rảnh cả ngày"),
        ("FIRST_AM","Không dạy tiết 1 sáng"), ("ALLOWED_DAYS","Chỉ dạy vào những ngày đã chọn"),
        ("NO_LUNCH","Tránh dạy nối trưa"), ("NO_GAPS","Gom tiết, giảm tiết trống"), ("NO_SINGLE","Tránh buổi chỉ dạy một tiết"),
        ("MAX_SESSIONS","Giới hạn số buổi dạy"), ("MAX_DAYS","Giới hạn số ngày dạy"),
        ("MAX_PER_SESSION","Giới hạn số tiết mỗi buổi"), ("MAX_RUN","Giới hạn số tiết liên tiếp"),
        ("KEEP_LESSON","Giữ nguyên một tiết khi đổi các tiết khác")
    ];
    public static string Group(string key)=>key switch{
        "FREE_LESSON" or "PLACE_LESSON" or "TIME_RANGE" or "FREE_SESSION" or "FREE_DAY" or "FIRST_AM" or "ALLOWED_DAYS"=>"Chọn thời gian",
        "NO_LUNCH" or "NO_GAPS" or "NO_SINGLE"=>"Sắp xếp buổi dạy",
        "KEEP_LESSON"=>"Giữ tiết cố định", _=>"Giới hạn khối lượng"
    };
    public static bool UsesLesson(string key)=>key is "FREE_LESSON" or "PLACE_LESSON" or "KEEP_LESSON";
    public static int MaxLimit(string key)=>key switch{"MAX_SESSIONS"=>12,"MAX_DAYS"=>6,"MAX_PER_SESSION" or "MAX_RUN"=>5,_=>0};
    public int[] SelectedDays=>Enumerable.Range(2,6).Where(d=>(DayMask & (1<<d))!=0).ToArray();
    public static string SessionName(string session) => session switch { "AM"=>"sáng", "PM"=>"chiều", _=>"cả hai buổi" };
    public string? Problem(NormalizedData data, WishCalendar? calendar=null)
    {
        if (!data.Teachers.Any(t=>t.Id==TeacherId)) return "Chọn một giáo viên trong danh sách.";
        if (!data.Scope.Weeks.Contains(Week)) return "Chọn một tuần có trong lịch trường.";
        if (!data.Lessons.Any(l=>l.TeacherId==TeacherId && l.Week==Week)) return "Giáo viên này chưa có tiết trong tuần đã chọn.";
        if (!Presets.Any(p=>p.Key==Preset)) return "Chọn loại nguyện vọng.";
        if (Strength is not ("hard" or "soft") || (Strength=="soft" && Weight is <1 or >100)) return "Kiểm tra mức ưu tiên.";
        if(ExceptDays.Length>0 && (Day!=0 || Preset is "ALLOWED_DAYS" or "FREE_LESSON" or "KEEP_LESSON" or "PLACE_LESSON" || !(calendar?.Days??[2,3,4,5,6,7]).Except(ExceptDays).Any()))return "Chọn ít nhất một ngày áp dụng và kiểm tra các ngày ngoại lệ.";
        if(Preset=="NO_GAPS" && Breaks==null)return "Có khoảng nghỉ cần giữ không? Xác nhận trước khi gom lịch.";
        if(Preset=="NO_GAPS" && Breaks!.Any(b=>!(Day==0||Day==b.Day)||ExceptDays.Contains(b.Day)||(Session!="ALL"&&Session!=b.Session)||(calendar!=null&&!calendar.Slots.Contains(b))))return "Khoảng nghỉ phải thuộc phạm vi đang chọn.";
        if (UsesLesson(Preset))
        {
            var lesson = data.Lessons.FirstOrDefault(l=>l.LessonId==LessonId && l.TeacherId==TeacherId && l.Week==Week);
            if (lesson==null) return "Chọn tiết muốn rảnh trên lịch của giáo viên.";
            if (lesson.Locked && Preset!="KEEP_LESSON") return "Tiết cố định không thể đổi.";
        }
        if (Day!=0 && Day is <2 or >7) return "Chọn thứ trong tuần.";
        if (Session is not ("ALL" or "AM" or "PM")) return "Chọn buổi dạy.";
        if (Preset=="FREE_SESSION" && (Day==0 || Session=="ALL")) return "Chọn thứ và buổi muốn rảnh.";
        if (MaxLimit(Preset)>0 && (Limit<1 || Limit>MaxLimit(Preset))) return "Chọn lại giới hạn phù hợp.";
        if(Preset is "KEEP_LESSON" or "ALLOWED_DAYS" && Strength!="hard")return "Lựa chọn này cần mức bắt buộc.";
        if(Preset=="FREE_DAY" && Day==0)return "Chọn ngày muốn rảnh.";
        if(Preset=="ALLOWED_DAYS" && SelectedDays.Length==0)return "Chọn ít nhất một ngày có thể dạy.";
        if(Preset is "TIME_RANGE" or "PLACE_LESSON" && (Session=="ALL" || FromPeriod is <1 or >5))return "Chọn buổi và tiết.";
        if(Preset=="TIME_RANGE" && (ToPeriod<FromPeriod || ToPeriod>5))return "Tiết kết thúc phải bằng hoặc sau tiết bắt đầu.";
        if(Preset=="PLACE_LESSON"){
            var l=data.Lessons.Single(x=>x.LessonId==LessonId && x.Week==Week && x.TeacherId==TeacherId);
            if(Strength=="hard" && data.Lessons.Any(x=>x.Week==Week && x.LessonId!=LessonId && x.Locked && x.Day==Day && x.Session==Session && x.Period==FromPeriod && (x.TeacherId==TeacherId || x.ClassId==l.ClassId)))return "Giờ đến có tiết khóa của lớp hoặc giáo viên. Chọn giờ khác.";
            if(Day==0 || (l.Day==Day && l.Session==Session && l.Period==FromPeriod))return "Chọn giờ đến khác giờ đang dạy.";
        }
        return null;
    }

    public string Describe(NormalizedData data, WishCalendar? calendar=null)
    {
        string day=Day==0 ? "cả tuần" : $"thứ {Day}";
        if(ExceptDays.Length>0)day+=" trừ "+string.Join(", ",ExceptDays.Select(d=>$"thứ {d}"));
        string time=$"{day}, {SessionName(Session)}";
        if(UsesLesson(Preset)){
            var l=data.Lessons.FirstOrDefault(l=>l.LessonId==LessonId && l.TeacherId==TeacherId && l.Week==Week);
            var action=Preset switch{"PLACE_LESSON"=>"Dời","KEEP_LESSON"=>"Giữ nguyên",_=>"Rảnh"};
            string dest=Preset=="PLACE_LESSON"?$" → tiết {FromPeriod} {SessionName(Session)} thứ {Day}":"";
            return l==null ? action+" một tiết đang dạy" : $"{action} tiết {l.Period} {SessionName(l.Session)} thứ {l.Day} · {data.Classes.FirstOrDefault(c=>c.Id==l.ClassId)?.Name??l.ClassId} · {data.Subjects.FirstOrDefault(s=>s.Id==l.SubjectId)?.Name??l.SubjectId}{dest}"+(Preset=="FREE_LESSON"?" · rảnh ở mọi lớp":"");
        }
        return Preset switch {
            "FREE_DAY"=>$"Rảnh cả ngày thứ {Day}",
            "TIME_RANGE"=>$"Rảnh tiết {FromPeriod} đến {ToPeriod} buổi {SessionName(Session)}, {day}",
            "ALLOWED_DAYS"=>"Chỉ dạy "+string.Join(", ", SelectedDays.Select(d=>$"thứ {d}")),
            "MAX_DAYS"=>$"Dạy tối đa {Limit} ngày, {time}",
            "MAX_PER_SESSION"=>$"Tối đa {Limit} tiết mỗi buổi, {time}",
            "MAX_RUN"=>$"Tối đa {Limit} tiết liên tiếp mỗi buổi, {time}",
            "FIRST_AM"=>$"Rảnh tiết 1 sáng, {day}",
            "FREE_SESSION"=>$"Rảnh buổi {SessionName(Session)} thứ {Day}",
            "NO_LUNCH"=>$"Tránh dạy cả tiết {calendar?.MorningLastPeriod??5} sáng và tiết {calendar?.AfternoonFirstPeriod??1} chiều trong cùng ngày, {day}",
            "NO_GAPS"=>$"{(Strength=="hard"?"Không có":"Giảm")} tiết trống giữa buổi, {time}"+(Breaks is {Length:>0}?" · giữ rảnh "+string.Join(", ",Breaks.Select(b=>$"thứ {b.Day} {SessionName(b.Session)} tiết {b.Period}")):" · không có khoảng nghỉ riêng"),
            "NO_SINGLE"=>$"Tránh buổi chỉ dạy một tiết, {time}",
            "MAX_SESSIONS"=>$"Dạy tối đa {Limit} buổi, {time}",
            _=>throw new InvalidDataException("Loại nguyện vọng không hợp lệ.")
        };
    }

    public CommandConstraint ToConstraint(NormalizedData data, WishCalendar? calendar, string evidence, int offset)
    {
        if (Problem(data,calendar) is string problem) throw new InvalidDataException(problem);
        string type=Preset switch {
            "MAX_SESSIONS" or "MAX_DAYS" or "MAX_PER_SESSION" or "MAX_RUN" or "PLACE_LESSON" or "ALLOWED_DAYS"=>Preset,
            "KEEP_LESSON"=>"KEEP_LESSONS",
            "NO_SINGLE" or "NO_GAPS" or "NO_LUNCH"=>"GROUP_SESSIONS",
            _=>Strength=="hard" ? "MUST_FREE" : "AVOID_SLOT"
        };
        string metric=Preset switch { "NO_SINGLE"=>"NO_SINGLE_SESSION", "NO_LUNCH"=>"NO_LUNCH_BRIDGE", "NO_GAPS"=>"NO_GAPS", _=>"" };
        int[] days=Day==0 ? calendar?.Days ?? [2,3,4,5,6,7] : [Day];
        string[] sessions=Preset switch {
            "FIRST_AM"=>["AM"], "NO_LUNCH"=>["AM","PM"], _=>Session=="ALL" ?
                calendar?.Slots.Select(s=>s.Session).Distinct().Order().ToArray() ?? ["AM","PM"] : [Session]
        };
        int[] periods=Preset=="FIRST_AM" ? [1] : calendar?.Slots.Where(s=>sessions.Contains(s.Session)).Select(s=>s.Period).Distinct().Order().ToArray() ?? [1,2,3,4,5];
        if(Preset=="ALLOWED_DAYS")days=SelectedDays;
        if(Preset=="PLACE_LESSON")periods=[FromPeriod];
        if(Preset=="TIME_RANGE")periods=Enumerable.Range(FromPeriod,ToPeriod-FromPeriod+1).ToArray();
        if(Preset is "FREE_LESSON" or "KEEP_LESSON")
        {
            var l=data.Lessons.Single(x=>x.LessonId==LessonId && x.TeacherId==TeacherId && x.Week==Week);
            days=[l.Day]; sessions=[l.Session]; periods=[l.Period];
        }
        return new(Id,type,[TeacherId],Preset is "PLACE_LESSON" or "KEEP_LESSON"?[LessonId]:[],days,sessions,periods,ExceptDays,Strength,Strength=="soft"?Weight:null,
            MaxLimit(Preset)>0?Limit:null,metric,evidence,offset){ProtectedBreaks=Preset=="NO_GAPS" && Breaks is {Length:>0}?Breaks:null};
    }
}

public static class TeacherWishPlan
{
    public static CommandSubmission Submit(Guid dataset, NormalizedData data, IReadOnlyList<TeacherWish> wishes, Guid? parent, WishCalendar? calendar=null)
    {
        if(wishes.Count is <1 or >20) throw new InvalidDataException("Danh sách cần từ 1 đến 20 nguyện vọng.");
        var week=wishes[0].Week;
        if(wishes.Any(w=>w.Week!=week)) throw new InvalidDataException("Mỗi lượt tìm chỉ xét một tuần.");
        if(wishes.Select(w=>w.Id).Distinct().Count()!=wishes.Count) throw new InvalidDataException("Có nguyện vọng trùng mã.");
        var source=new System.Text.StringBuilder();
        var rules=new List<CommandConstraint>();
        foreach(var wish in wishes){
            string level=wish.Strength=="hard"?"Bắt buộc":$"Ưu tiên {wish.Weight}";
            string evidence=$"{wish.TeacherId}: {level} · {wish.Describe(data,calendar)} · tuần {week}.";
            if(source.Length>0)source.Append('\n');
            rules.Add(wish.ToConstraint(data,calendar,evidence,source.Length));
            if(wish.Preset=="NO_GAPS" && wish.Breaks!=null)
                foreach(var block in wish.Breaks.GroupBy(b=>(b.Day,b.Session)))
                    rules.Add(new(Guid.NewGuid(),"MUST_FREE",[wish.TeacherId],[],[block.Key.Day],[block.Key.Session],block.Select(b=>b.Period).Order().ToArray(),[],"hard",null,null,"",evidence,source.Length));
            source.Append(evidence);
        }
        if(rules.Count>20)throw new InvalidDataException("Danh sách gồm hơn 20 điều kiện kể cả các khoảng nghỉ. Hãy thu gọn phạm vi.");
        if(source.Length>2000) throw new InvalidDataException("Nội dung vượt 2.000 ký tự. Hãy chia danh sách thành các lượt ngắn hơn.");
        return new(dataset,parent,source.ToString(),new CommandScope([week],"ALL_RELATED_TEACHERS"),rules.ToArray());
    }

    public static (int Lessons,int Sessions,int Singles,int Gaps) Metrics(IEnumerable<NormalizedLesson> lessons)
    {
        var sessions=lessons.GroupBy(l=>(l.Week,l.Day,l.Session)).Select(g=>g.Select(l=>l.Period).Distinct().ToArray()).ToArray();
        return (sessions.Sum(g=>g.Length),sessions.Length,sessions.Count(g=>g.Length==1),sessions.Sum(g=>g.Max()-g.Min()+1-g.Length));
    }
}
