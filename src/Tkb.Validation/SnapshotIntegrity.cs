using System.Text.RegularExpressions;
using Tkb.Data;
namespace Tkb.Engine;

public static class SnapshotIntegrity
{
    // Existing confirmations may carry the pre-canonical hash. Keep that
    // representation readable while all new imports use the stable hash above.
    public static bool Matches(NormalizedData data, string expected) =>
        expected == Hash(data) || expected == LegacyHash(data);

    static string LegacyHash(NormalizedData data) => DataJson.Hash(DataJson.Write(new
    {
        Schema = "tkb.normalized.v1", data.Scope, data.Teachers, data.Classes, data.Subjects,
        Lessons = data.Lessons.Select(l => new { l.LessonId, l.SourceKey, l.TeacherId, l.ClassId, l.SubjectId, l.Week, l.Day, l.Session, l.Period, l.RoomId, l.Locked }).ToArray()
    }));

    public static string Hash(NormalizedData data) {
        // The normalized hash is a semantic snapshot identity. Importers and
        // workbook readers are allowed to enumerate rows in a different order,
        // so every unordered collection must be canonicalized before hashing.
        // LessonId is derived from SourceKey and remains the stable tie breaker.
        var scope = new
        {
            TeacherIds = data.Scope.TeacherIds.Order(StringComparer.Ordinal).ToArray(),
            ClassIds = data.Scope.ClassIds.Order(StringComparer.Ordinal).ToArray(),
            Weeks = data.Scope.Weeks.Order().ToArray(),
            data.Scope.CompleteAcknowledged
        };
        string lessonsHash=DataJson.Hash(DataJson.Write(new
        {
            Schema = "tkb.normalized.v1", Scope = scope,
            Teachers = data.Teachers.OrderBy(x => x.Id, StringComparer.Ordinal).ToArray(),
            Classes = data.Classes.OrderBy(x => x.Id, StringComparer.Ordinal).ToArray(),
            Subjects = data.Subjects.OrderBy(x => x.Id, StringComparer.Ordinal).ToArray(),
            Lessons = data.Lessons
                .OrderBy(l => l.SourceKey, StringComparer.Ordinal)
                .ThenBy(l => l.LessonId, StringComparer.Ordinal)
                .Select(l => new { l.LessonId, l.SourceKey, l.TeacherId, l.ClassId, l.SubjectId, l.Week, l.Day, l.Session, l.Period, l.RoomId, l.Locked })
                .ToArray()
        }));
        return data.BindSourceCells(data.Activities.Length==0?lessonsHash:DataJson.Hash(lessonsHash+"|source-activities.v1|"+DataJson.Write(data.Activities.OrderBy(a=>a.ActivityId,StringComparer.Ordinal).ToArray())));
    }
    public static EngineIssue[] Check(NormalizedData data)
    {
        var errors = new List<EngineIssue>();
        void E(string code, NormalizedLesson? l, string text) => errors.Add(new(code, l?.LessonId ?? "", l == null ? "Snapshot" : $"{l.TeacherCell} / {l.ClassCell}", text));
        if (data.Schema != "tkb.normalized.v1" || !data.Ready) E("SNAPSHOT_NOT_VALIDATED", null, "Hai nguồn chưa được đối chiếu hoặc còn lỗi trọng yếu.");
        if (!Matches(data, data.NormalizedHash)) E("SNAPSHOT_HASH", null, "Nội dung snapshot không khớp hash đã kiểm tra.");
        if (data.Lessons.Length > 4000 || data.Classes.Length > 160 || data.Teachers.Length > 400) E("SNAPSHOT_LIMIT", null, "Gói dự thi hỗ trợ tối đa 4.000 tiết, 160 lớp và 400 GV trong snapshot.");
        bool Id(string s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 80 && Regex.IsMatch(s, @"^[\p{L}\p{N}_./-]+$");
        foreach (var catalog in new[] { data.Teachers, data.Classes, data.Subjects })
            if (catalog.Any(x => !Id(x.Id)) || catalog.Select(x => x.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != catalog.Length) E("CATALOG", null, "Danh mục mã thiếu, trùng hoặc sai định dạng.");
        if(!data.Scope.TeacherIds.ToHashSet().SetEquals(data.Teachers.Select(t=>t.Id))||!data.Scope.ClassIds.ToHashSet().SetEquals(data.Classes.Select(c=>c.Id))||!data.Scope.Weeks.ToHashSet().SetEquals(data.Lessons.Select(l=>l.Week)))E("SCOPE_COVERAGE",null,"Danh mục phạm vi có GV/lớp/tuần thiếu trong nguồn; không được tự coi dữ liệu đã đủ.");
        foreach (var l in data.Lessons)
        {
            if (string.IsNullOrWhiteSpace(l.TeacherCell) || string.IsNullOrWhiteSpace(l.ClassCell))
                E("SOURCE_COVERAGE", l, "Thiếu dấu vết đối chiếu nguồn GV hoặc lớp; cần nhập và kiểm tra lại trước khi tìm.");
            if (l.LessonId != "L-" + DataJson.Hash("lesson-v1|" + l.SourceKey)[..24] || !Id(l.SourceKey)) E("LESSON_ID", l, "LessonId phải ổn định từ mã tiết nguồn hợp lệ.");
            if (!data.Teachers.Any(x => x.Id == l.TeacherId) || !data.Classes.Any(x => x.Id == l.ClassId) || !data.Subjects.Any(x => x.Id == l.SubjectId)) E("IDENTITY", l, "Mã GV/lớp/môn ngoài danh mục đã kiểm tra.");
            if (l.Week is < 1 or > 53 || !new Slot(l.Day, l.Session, l.Period).Valid || !data.Scope.Weeks.Contains(l.Week) || !data.Scope.TeacherIds.Contains(l.TeacherId) || !data.Scope.ClassIds.Contains(l.ClassId)) E("SCOPE", l, "Thời điểm hoặc mã ngoài phạm vi đã xác nhận.");
        }
        foreach(var a in data.Activities){
            if(string.IsNullOrWhiteSpace(a.ActivityId)||string.IsNullOrWhiteSpace(a.Label)||!new Slot(a.Day,a.Session,a.Period).Valid||!data.Scope.Weeks.Contains(a.Week)||a.ClassIds.Length==0||a.SourceCells.Length!=a.ClassIds.Length||a.SourceCells.Any(string.IsNullOrWhiteSpace)||a.ClassIds.Any(id=>!data.Classes.Any(c=>c.Id==id)))E("ACTIVITY_SOURCE",null,"Hoạt động phải giữ đầy đủ lớp, ô nguồn và thời điểm.");
            if(data.Lessons.Any(l=>l.Week==a.Week&&l.Day==a.Day&&l.Session==a.Session&&l.Period==a.Period&&a.ClassIds.Contains(l.ClassId)))E("ACTIVITY_CLASS_COLLISION",null,"Tiết học trùng ô hoạt động cố định của lớp.");
        }
        if(data.Activities.Select(a=>a.ActivityId).Distinct().Count()!=data.Activities.Length)E("ACTIVITY_DUPLICATE",null,"Định danh hoạt động bị lặp.");
        foreach (var group in data.Lessons.GroupBy(l => l.LessonId).Where(g => g.Count() != 1)) foreach (var l in group) E("DUPLICATE_ID", l, "Mã tiết bị lặp; chặn luồng điều chỉnh.");
        foreach (var group in data.Lessons.GroupBy(l => (l.Week, l.Day, l.Session, l.Period, l.TeacherId)).Where(g => g.Count() > 1)) foreach (var l in group) E("TEACHER_COLLISION", l, "GV trùng thời điểm; sửa đầu vào trước khi điều chỉnh.");
        foreach (var group in data.Lessons.GroupBy(l => (l.Week, l.Day, l.Session, l.Period, l.ClassId)).Where(g => g.Count() > 1)) foreach (var l in group) E("CLASS_COLLISION", l, "Lớp trùng thời điểm; sửa đầu vào trước khi điều chỉnh.");
        return errors.ToArray();
    }
}
