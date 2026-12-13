namespace TKBTinhNguoi;

// Structural/replay verifier. No calls to the search, heuristic, cached validation or scoring.
// SchoolVerifier adds source-bound policy, wish, resource and per-person checks.
public static class IndependentVerifier
{
    public static List<string> Check(SchoolState before, OptimizationResult result)
    {
        var errors = new List<string>();
        if(before==null||result?.FinalState==null||result.Settings==null||result.Actions==null||result.Groups==null){errors.Add("Thiếu lịch trước/sau, cấu hình hoặc chuỗi thao tác.");return errors;}
        bool Valid(string key){TkbConst.DecodeSlot(key,out var s,out var d,out int p);return TkbConst.Days.Contains(d)&&TkbConst.Sessions.Contains(s)&&p is >=1 and <=5&&TkbConst.Slot(s,d,p)==key;}
        var old = before.Classes.Values.SelectMany(c => c.Slots.Where(p => p.Value != null).Select(p => (Class: c.Name, Key: p.Key, Cell: p.Value))).ToList();
        var next = result.FinalState.Classes.Values.SelectMany(c => c.Slots.Where(p => p.Value != null).Select(p => (Class: c.Name, Key: p.Key, Cell: p.Value))).ToList();
        if(old.Concat(next).Any(x=>!Valid(x.Key)||x.Cell.ClassName!=x.Class||string.IsNullOrWhiteSpace(x.Cell.Subject)||string.IsNullOrWhiteSpace(x.Cell.Teacher)))errors.Add("Ô/lớp/môn/GV không hợp lệ.");
        if(old.Any(x=>string.IsNullOrWhiteSpace(x.Cell.LessonId))||old.Select(x=>x.Cell.LessonId).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=old.Count){errors.Add("Mã tiết đầu vào thiếu hoặc trùng.");return errors;}
        if (old.Count != next.Count || next.Select(x => x.Cell.LessonId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != next.Count) errors.Add("Mất hoặc trùng mã tiết.");
        if (!before.Classes.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(result.FinalState.Classes.Keys)) errors.Add("Tập lớp thay đổi.");
        foreach (var a in old)
        {
            var matches = next.Where(b => string.Equals(a.Cell.LessonId, b.Cell.LessonId, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count != 1) { errors.Add("Mã tiết không còn duy nhất: " + a.Cell.LessonId); continue; }
            var b = matches[0];
            if (a.Class != b.Class || a.Cell.Teacher != b.Cell.Teacher || a.Cell.Subject != b.Cell.Subject || a.Cell.Hard != b.Cell.Hard) errors.Add("Đổi danh tính/khóa: " + a.Cell.LessonId);
            if (a.Cell.Hard && a.Key != b.Key) errors.Add("Dời tiết khóa: " + a.Cell.LessonId);
            if (result.Settings.ClassSlotDomain.TryGetValue(b.Class, out var domain) && !domain.Contains(b.Key)) errors.Add("Ngoài miền giờ: " + a.Cell.LessonId);
        }
        if (result.Settings.PreserveEveryBlank && !old.Select(x => (x.Class, x.Key)).ToHashSet().SetEquals(next.Select(x => (x.Class, x.Key)))) errors.Add("Thay đổi ô trống lớp.");
        if (next.GroupBy(x => (Teacher: x.Cell.Teacher.ToUpperInvariant(), x.Key)).Any(g => g.Count() > 1)) errors.Add("Trùng giờ giáo viên.");
        var replay = old.ToDictionary(x => (x.Class, x.Key), x => x.Cell);
        var held = new Dictionary<string,ClassCell>(StringComparer.OrdinalIgnoreCase);
        var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);var placed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var moves = result.Groups.SelectMany(g => g.Lessons).ToList();
        if(moves.Select(m=>m.LessonId).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=moves.Count||moves.Any(m=>m.OldKey==m.NewKey||!Valid(m.OldKey)||!Valid(m.NewKey))||result.Actions.Count!=moves.Count*2){errors.Add("Mã dời lặp, vị trí sai hoặc thiếu/thừa cặp GỠ/ĐẶT.");return errors;}
        bool placing = false;int step=0;
        foreach (var action in result.Actions)
        {
            var entries = moves.Where(m => m.LessonId == action.LessonId).ToList();
            if (entries.Count != 1||action.Step!=++step) { errors.Add("Thao tác không có ánh xạ/thứ tự duy nhất."); break; }
            var m = entries[0];
            if (action.Teacher != m.Teacher || action.Subject != m.Subject || action.ClassName != m.ClassName||result.Groups.Count(g=>g.Group==action.Group&&g.Lessons.Contains(m))!=1) errors.Add("Sai danh tính/nhóm trong thao tác.");
            if (action.Action == "GỠ") {
                if (placing || !replay.TryGetValue((m.ClassName,m.OldKey), out var cell) || cell.LessonId != m.LessonId || cell.Teacher!=m.Teacher||cell.Subject!=m.Subject||cell.Hard||!removed.Add(cell.LessonId)||action.OldTime!=TkbConst.SlotDisplay(m.OldKey)||!string.IsNullOrEmpty(action.NewTime)||action.ClassCellRef!=m.OldClassRef||action.TeacherCellRef!=m.OldTeacherRef) { errors.Add("Sai bước GỠ."); break; }
                held.Add(m.LessonId,cell);replay.Remove((m.ClassName,m.OldKey));
            } else if (action.Action == "ĐẶT") {
                placing = true;
                if (!held.TryGetValue(m.LessonId,out var cell)||!placed.Add(m.LessonId)||replay.ContainsKey((m.ClassName,m.NewKey))||replay.Any(x=>x.Key.Item2==m.NewKey&&string.Equals(x.Value.Teacher,cell.Teacher,StringComparison.OrdinalIgnoreCase))||action.NewTime!=TkbConst.SlotDisplay(m.NewKey)||!string.IsNullOrEmpty(action.OldTime)||action.ClassCellRef!=m.NewClassRef||action.TeacherCellRef!=m.NewTeacherRef) { errors.Add("Sai bước ĐẶT."); break; }
                replay.Add((m.ClassName,m.NewKey),cell);held.Remove(m.LessonId);
            } else errors.Add("Loại thao tác lạ.");
        }
        if (held.Count > 0 || removed.Count!=moves.Count||placed.Count!=moves.Count||replay.Count != next.Count || next.Any(x => !replay.TryGetValue((x.Class,x.Key),out var cell) || cell.LessonId != x.Cell.LessonId||cell.Teacher!=x.Cell.Teacher||cell.Subject!=x.Cell.Subject||cell.Hard!=x.Cell.Hard)) errors.Add("Phát lại không khớp lịch cuối.");
        if(result.Settings.MaxMovedLessons is int maxMoved){
            var locations=old.ToDictionary(x=>x.Cell.LessonId,x=>x.Key,StringComparer.OrdinalIgnoreCase);
            if(next.Count(x=>locations.TryGetValue(x.Cell.LessonId,out var original)&&original!=x.Key)>maxMoved)errors.Add("Vượt số mã tiết chuyển đã chốt.");
        }
        return errors;
    }
}
