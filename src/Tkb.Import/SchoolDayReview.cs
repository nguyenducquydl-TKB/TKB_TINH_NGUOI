#nullable enable
using TKBTinhNguoi;

namespace Tkb.Data;

public sealed record DayConflict(string Key,string ClassName,string Subject,string Teacher,string Session,
    string TeacherDay,string ClassDay,int[] Periods,string[] TeacherCells,string[] ClassCells,bool CanUseClassDay);

internal static class SchoolDayReview
{
    private sealed record Match(ParseIssue Issue,SchoolClass Class,string TeacherSlot,string ClassSlot,
        ClassCell Lesson,ClassCell Activity,string ClassDay);

    internal static DayConflict[] Reconcile(ParsedWorkbook book,Dictionary<string,string>? decisions,string sourceHash,
        List<DataIssue> errors,List<string> notes)
    {
        var matches=new List<Match>();
        foreach(var issue in book.Issues.Where(i=>i.TeacherLessonAtBlankClassSlot)){
            var cl=book.State.Classes[issue.ClassName];
            string slot=TkbConst.Slot(issue.Session,issue.Day,issue.Period);
            var lesson=cl.Slots[slot];
            // Only pair the same fixed subject, class, session and period across two days.
            if(!lesson.Hard)continue;
            var alternatives=new List<Match>();
            foreach(var (otherSlot,other) in cl.Slots){
                if(other?.Teacher!=null || other==null || !other.Hard || !TkbConst.SameText(other.Subject,lesson.Subject))continue;
                TkbConst.DecodeSlot(otherSlot,out var session,out var day,out var period);
                if(session==issue.Session && day!=issue.Day && period==issue.Period)
                    alternatives.Add(new(issue,cl,slot,otherSlot,lesson,other,day));
            }
            if(alternatives.Count==1)matches.Add(alternatives[0]);
        }
        var conflicts=new List<DayConflict>();
        var occupied=book.State.Classes.Values.SelectMany(c=>c.Slots.Where(k=>k.Value?.Teacher!=null)
            .Select(k=>(k.Value.Teacher,k.Key))).ToHashSet();
        var unique=matches.GroupBy(m=>(m.Class.Name,m.ClassSlot)).Where(g=>g.Count()==1).Select(g=>g.Single());
        foreach(var group in unique.GroupBy(m=>(m.Class.Name,m.Lesson.Subject,m.Lesson.Teacher,m.Issue.Session,m.Issue.Day,m.ClassDay))){
            var rows=group.OrderBy(m=>m.Issue.Period).ToArray();
            var (cl,subject,teacher,session,teacherDay,classDay)=group.Key;
            var teacherCells=rows.Select(m=>m.Lesson.OriginalTeacherCellRef).ToArray();
            var classCells=rows.Select(m=>m.Activity.OriginalClassCellRef).ToArray();
            string key=DataJson.Hash(DataJson.Write(new{sourceHash,teacherCells,classCells}));
            bool free=rows.All(m=>!occupied.Contains((teacher,m.ClassSlot)) && book.TeacherSlotRefs.ContainsKey(teacher+"|"+m.ClassSlot));
            var periods=rows.Select(m=>m.Issue.Period).ToArray();
            conflicts.Add(new(key,cl,subject,teacher,session,teacherDay,classDay,periods,teacherCells,classCells,free));
            string? choice=decisions?.GetValueOrDefault(key);
            if(choice is not ("teacher" or "class") || (choice=="class" && !free))continue;
            foreach(var m in rows){
                // Both references point to the original nonempty cells, including when the days disagree.
                m.Lesson.OriginalClassCellRef=m.Activity.OriginalClassCellRef;
                m.Class.Slots.Remove(m.ClassSlot);
                if(choice=="class"){
                    m.Class.Slots.Remove(m.TeacherSlot);
                    m.Lesson.OriginalKey=m.ClassSlot;
                    m.Class.Slots[m.ClassSlot]=m.Lesson;
                }
                book.Issues.Remove(m.Issue);
            }
            notes.Add($"{cl} · {subject} · {teacher} · {session}, tiết {string.Join(", ",periods)}. Bảng lớp ghi {classDay} ({string.Join(", ",classCells)}), bảng giáo viên ghi {teacherDay} ({string.Join(", ",teacherCells)}). Quản trị viên chọn {(choice=="class"?classDay:teacherDay)}.");
        }
        if(decisions?.Keys.Except(conflicts.Select(c=>c.Key)).Any()==true)
            errors.Add(new("DAY_DECISION","Workbook","A1","Lựa chọn khác tệp hoặc khác ô đang nhập.","Chọn lại tệp và đối chiếu ngày dạy."));
        if(book.State.Classes.Values.SelectMany(c=>c.Slots.Where(s=>s.Value?.Teacher!=null).Select(s=>(s.Value.Teacher,s.Key)))
            .GroupBy(s=>s).Any(g=>g.Count()>1))
            errors.Add(new("TEACHER_OVERLAP","Workbook","A1","Lựa chọn làm giáo viên trùng tiết.","Kiểm tra lại các ngày ở hai bảng."));
        return conflicts.ToArray();
    }
}
