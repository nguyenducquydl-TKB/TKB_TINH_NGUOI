#nullable enable
using System.Globalization;
using System.Text.RegularExpressions;
using TKBTinhNguoi;

namespace Tkb.Data;

public sealed record WorkbookIntake(SheetInfo[] Sheets, string TeacherSheet, string ClassSheet,
    bool IsMatrix, string[] TeacherIds, string[] ClassIds, int[] Weeks,
    int LessonCount, int ActivityCells, string Message)
{
    public DayConflict[] DayConflicts {get;init;}=[];
    public string School {get;init;}="";
    public string Semester {get;init;}="";
    public string AcademicYear {get;init;}="";
    public string EffectiveFrom {get;init;}="";
}

public static class TimetableIntake
{
    // Name the format only after inspecting the cells. Filename supplies a tentative
    // week, never the date of a lesson or a decision that coverage is complete.
    public static WorkbookIntake Inspect(byte[] bytes, string filename,
        string? teacherSheet=null, string? classSheet=null)
    {
        if (!Path.GetExtension(filename).Equals(".xlsx",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Cần tệp .xlsx; với .xls hoặc .xlsm, hãy lưu một bản sao .xlsx chứa giá trị.");
        var sheets=NormalizedExcel.Open(bytes);
        var headers=sheets.Values.Select(s=>new SheetInfo(s.Name,
            Enumerable.Range(1,32).Select(c=>s.Get(1,c)).ToArray())).ToArray();
        string[] MatrixSources(string identity) => sheets.Values.Where(s=>{
            bool hasLabel=false, hasSession=false, hasDays=false;
            foreach(var cell in s.Cells.Values){
                string token=TkbConst.Compact(cell);
                hasLabel|=token==identity;
                hasSession|=token is "sang" or "chieu" or "buoisang" or "buoichieu";
                hasDays|=token is "thu2" or "t2" or "2";
                if(hasLabel && hasSession && hasDays) return true;
            }
            return false;
        }).Select(s=>s.Name).ToArray();
        var teacherMatrices=MatrixSources("giaovien");
        var classMatrices=MatrixSources("lop");
        string Only(string[] names) => names.Length==1 ? names[0] : "";
        var rowPairs=(from t in headers from c in headers where NormalizedAdapter.Supported(t.Name,c.Name)
            && NormalizedExcel.Required.All(f=>t.Headers.Contains(f)&&c.Headers.Contains(f)) select (t.Name,c.Name)).ToArray();
        string chosenT=teacherSheet??Only(teacherMatrices), chosenC=classSheet??Only(classMatrices);
        if(teacherSheet is null && classSheet is null && chosenT=="" && chosenC=="" && rowPairs.Length==1)
            (chosenT,chosenC)=rowPairs[0];
        bool isMatrix=teacherMatrices.Contains(chosenT) && classMatrices.Contains(chosenC) && chosenT!=chosenC;
        WorkbookIntake Empty(string message)=>new(headers,chosenT,chosenC,false,[],[],[],0,0,message);
        if(isMatrix){
            var map=new ImportMapping(new(chosenT,new()),new(chosenC,new()),new([],[],[1],false),false){Layout=MatrixTimetableImport.Version};
            var preview=MatrixTimetableImport.Read(bytes,map,out var conflicts,out var meta);
            var found=Regex.Matches(Path.GetFileNameWithoutExtension(filename),@"(?i)(?<![\p{L}\d])tu[aầ]n[ _-]*(\d{1,2})(?!\d)")
                .Select(m=>int.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture)).Where(w=>w is >=1 and <=53).Distinct().ToArray();
            int[] weeks=found.Length==1 ? found : [];
            var first=preview.Issues.FirstOrDefault(i=>i.Code is not ("MAPPING" or "SCOPE_COVERAGE"));
            string message=conflicts.Length>0 ? "Hai bảng có tiết ghi khác ngày. Đối chiếu bên dưới trước khi xác nhận." : first!=null ? $"Cần đối chiếu hai bảng: {first.Cause}" :
                "Đã nhận diện hai bảng theo từng giáo viên và lớp. Kiểm tra tuần và danh mục trước khi nhập.";
            return new(headers,chosenT,chosenC,true,preview.Teachers.Select(t=>t.Id).ToArray(),
                preview.Classes.Select(c=>c.Id).ToArray(),weeks,preview.Lessons.Length,
                preview.Activities.Sum(a=>a.SourceCells.Length),message)
                {DayConflicts=conflicts,School=meta.GetValueOrDefault("truong",""),Semester=meta.GetValueOrDefault("hocky",""),AcademicYear=meta.GetValueOrDefault("namhoc",""),EffectiveFrom=meta.GetValueOrDefault("cotacdungtungay","")};
        }
        if(chosenT==chosenC || !sheets.TryGetValue(chosenT,out var teachers) || !sheets.TryGetValue(chosenC,out var classes))
            return Empty("Chọn riêng bảng giáo viên và bảng lớp. Nếu tệp có bố cục khác, kiểm tra bố cục theo tệp mẫu của trường.");
        if(teacherMatrices.Contains(chosenT) || classMatrices.Contains(chosenC))
            return Empty("Hai bảng chưa cùng bố cục. Chọn đủ cặp bảng giáo viên và lớp tương ứng.");
        var selected=new[]{teachers,classes};
        if(selected.Any(s=>!NormalizedExcel.Required.All(f=>Enumerable.Range(1,32).Count(c=>s.Get(1,c)==f)==1)))
            return Empty("Chưa nhận diện đầy đủ tiêu đề. Với bảng mỗi dòng một tiết, chọn cột tương ứng trong phần ánh xạ.");
        static string[] Values(NormalizedExcel.Sheet s,string field) {
            int column=Enumerable.Range(1,32).Single(c=>s.Get(1,c)==field);
            string prefix=NormalizedExcel.Address(1,column).TrimEnd('1');
            return s.Cells.Where(p=>p.Key.StartsWith(prefix,StringComparison.Ordinal) &&
                p.Key.Length>prefix.Length && char.IsDigit(p.Key[prefix.Length]) && p.Key!=prefix+"1" &&
                p.Value.Length>0 && !p.Value.StartsWith('\0')).Select(p=>p.Value).ToArray();
        }
        var ids=selected.SelectMany(s=>Values(s,"TeacherId"));
        if(sheets.TryGetValue("DANH_MUC_GV",out var roster) && roster.Get(1,1)=="TeacherId")
            ids=ids.Concat(Values(roster,"TeacherId"));
        return new(headers,chosenT,chosenC,false,ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            selected.SelectMany(s=>Values(s,"ClassId")).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            selected.SelectMany(s=>Values(s,"Week")).Select(v=>int.TryParse(v,out int w)?w:0)
                .Where(w=>w is >=1 and <=53).Distinct().Order().ToArray(),Values(teachers,"LessonKey").Length,0,
            "Đã nhận diện hai bảng danh sách. Số tiết xem trước lấy từ bảng giáo viên; khi nhập app sẽ đối chiếu từng dòng với bảng lớp.");
    }
}
