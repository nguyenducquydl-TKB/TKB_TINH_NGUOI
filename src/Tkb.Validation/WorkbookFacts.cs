using Tkb.Data;
namespace Tkb.Engine;

// Operational report values are derived from a freshly checked plan, never AI explanations or cached engine scores.
public static class WorkbookFacts
{
    public static object?[][] Activities(ValidationContext c)=>c.Snapshot.Activities.OrderBy(a=>a.ActivityId,StringComparer.Ordinal).SelectMany(a=>
        a.ClassIds.Select((id,i)=>new object?[]{a.ActivityId,a.Label,a.Week,a.Day,a.Session,a.Period,"CLASS",id,a.SourceCells[i]})
        .Concat((c.School.ActivityParticipants.FirstOrDefault(p=>p.ActivityId==a.ActivityId)?.TeacherIds??[]).Order(StringComparer.Ordinal).Select(id=>new object?[]{a.ActivityId,a.Label,a.Week,a.Day,a.Session,a.Period,"TEACHER",id,""}))).ToArray();
    public static object?[][] Commands(ValidationContext c,PlanValidationReport report)=>report.Requirements.Select(r=>{
        var constraint=c.Command.Draft.Constraints.Concat(SchoolVerifier.Standing(c.School,c.Command.Draft.Scope.Weeks.Single())).Single(x=>x.ConstraintId==r.ConstraintId);
        return new object?[]{r.ConstraintId,r.TeacherId,CommandTypes.Describe(constraint with{TeacherIds=r.TeacherId=="ALL"?[]:[r.TeacherId]},c.Command.Draft.Scope),r.Type,r.Strength,r.Weight,
            string.Join(",",c.Command.Draft.Scope.Weeks),string.Join(",",constraint.Days),string.Join(",",constraint.Sessions),string.Join(",",constraint.Periods),string.Join(",",constraint.ExceptDays),constraint.Limit,constraint.GroupMetric,string.Join(",",constraint.LessonIds),r.Before,r.After,r.After==0?"Đạt":"Chưa đạt"};
    }).ToArray();
    public static object?[][] Impacts(ValidationContext c,PlanDocument plan,PlanValidationReport report)
    {
        int week=c.Command.Draft.Scope.Weeks.Single();var before=SchoolVerifier.Original(c.Snapshot,week);var after=plan.Placements;var old=before.ToDictionary(l=>l.LessonId);
        int Boundary(LessonPlacement[] all,string id,bool first)=>all.Count(l=>l.TeacherId==id&&l.Period==(first?c.School.AllowedSlots.Where(s=>s.Day==l.Day&&s.Session==l.Session).Min(s=>s.Period):c.School.AllowedSlots.Where(s=>s.Day==l.Day&&s.Session==l.Session).Max(s=>s.Period)));
        return c.Snapshot.Teachers.OrderBy(t=>t.Id,StringComparer.Ordinal).Select(t=>{
            var a=SchoolVerifier.Measure(before,t.Id,c.School);var b=SchoolVerifier.Measure(after,t.Id,c.School);var wishes=report.Requirements.Where(r=>r.TeacherId==t.Id).ToArray();
            return new object?[]{t.Id,t.Name,week,a.Lessons,b.Lessons,a.TeachingSessions,b.TeachingSessions,Boundary(before,t.Id,true),Boundary(after,t.Id,true),Boundary(before,t.Id,false),Boundary(after,t.Id,false),a.Gaps,b.Gaps,
                after.Count(l=>l.TeacherId==t.Id&&new Slot(l.Day,l.Session,l.Period)!=new Slot(old[l.LessonId].Day,old[l.LessonId].Session,old[l.LessonId].Period)),wishes.Count(r=>r.Before==0),wishes.Count(r=>r.Before>0),wishes.Count(r=>r.After==0),wishes.Count(r=>r.After>0),a.Score,b.Score,b.Score-a.Score,a.SingleSessions,b.SingleSessions,a.LunchBridges,b.LunchBridges,a.TeachingDays,b.TeachingDays,a.MaxRun,b.MaxRun};
        }).ToArray();
    }
    public static object?[][] Methods(ValidationContext c)=>new object?[][]{
        ["Phạm vi","TAC_DONG chỉ tuần "+string.Join(",",c.Command.Draft.Scope.Weeks)+"; mỗi GV trong danh mục nguồn có một hàng. Các sheet TKB gồm toàn bộ tuần của snapshot."],
        ["Buổi","Số cặp (tuần, thứ, AM/PM) khác nhau có ít nhất một tiết của GV."],
        ["Tiết đầu / cuối","Số tiết GV ở tiết nhỏ nhất / lớn nhất của AllowedSlots theo (thứ, AM/PM). Không dùng tiết đầu/cuối riêng của GV. Một khung chỉ có 1 tiết được tính ở cả hai."],
        ["Miền giờ",string.Join("; ",c.School.AllowedSlots.GroupBy(s=>(s.Day,s.Session)).OrderBy(g=>g.Key.Day).ThenBy(g=>g.Key.Session).Select(g=>$"T{g.Key.Day} {g.Key.Session}: {g.Min(s=>s.Period)}–{g.Max(s=>s.Period)}"))],
        ["Tiết trống","Cộng max(tiết)-min(tiết)+1-số tiết trong từng (tuần, thứ, AM/PM); không tính đầu/cuối buổi hoặc nghỉ trưa."],
        ["Tiết chuyển","Đếm LessonId có vị trí cuối khác vị trí gốc (thứ, AM/PM, tiết), mỗi tiết tính một lần; không đếm số thao tác GỠ/ĐẶT."],
        ["Nguyện vọng","Đạt khi số đơn vị vi phạm = 0; chưa đạt khi >0. Đếm mỗi ConstraintId/GV một lần, gồm hard và soft. Ràng buộc ALL xem LENH_DA_CHOT, không cộng vào từng GV."],
        ["Bất lợi","Thứ7*wSaturday + nối trưa*wLunch + buổi1tiết*wSingle + trống*wGap + ngày2buổi*wSplit + max(0,chuỗi dài nhất-4)*wLongRun. Không dùng tổng điểm thay kiểm tra bất lợi từng người."],
        ["wSaturday",c.School.WeightSaturday],["wLunch",c.School.WeightLunch],["wSingle",c.School.WeightSingle],["wGap",c.School.WeightGap],["wSplit",c.School.WeightSplit],["wLongRun",c.School.WeightLongRun],
        ["Nối trưa",$"Ngày có AM tiết {c.School.MorningLastPeriod} và PM tiết {c.School.AfternoonFirstPeriod}. Ngày 2 buổi có ít nhất một tiết AM và một tiết PM. Chuỗi dài nhất tính trong từng buổi."],
        ["Quy ước thời gian","Thứ 2–7; AM=sáng, PM=chiều; tiết 1 AM khác tiết 1 PM. UTC là thời gian nhật ký ISO 8601, không phải giờ tiết học."],
        ["Màu trạng thái","DONE: xanh lá / Đã làm; UNDONE: xám / Đã hoàn tác; PENDING: nền trắng / Chưa làm. Chọn hàng và Đang xử lý là trạng thái UI, không giả ghi nhận trong tệp."],
        ["Đồng bộ","Màu và trạng thái chụp tại DraftRevision/thời điểm xuất. Muốn trạng thái mới phải xuất lại; tệp không có macro và không tự cập nhật."],
        ["Kiểm định",string.Join("; ",new[]{c.School.RoomsNotRequired?"Trường xác nhận không ràng buộc phòng":c.School.RoomMappingComplete?"Kiểm tra phòng đã khai báo":"Chưa chứng nhận phòng",c.School.ResourcesNotRequired?"Trường xác nhận không ràng buộc tài nguyên":c.School.ResourceMappingComplete?"Kiểm tra tài nguyên đã khai báo":"Chưa chứng nhận tài nguyên"})]
    };
}
