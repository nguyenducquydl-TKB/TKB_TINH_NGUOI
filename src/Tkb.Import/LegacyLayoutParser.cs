using System;
using System.Collections.Generic;

using System.Globalization;
using System.IO;
using System.Linq;

using System.Text.RegularExpressions;

namespace TKBTinhNguoi
{
    public static partial class WorkbookImport
    {
        private static string Text(object[,] values, int row, int col)
        {
            if (values == null) return "";
            if (row < values.GetLowerBound(0) || row > values.GetUpperBound(0) || col < values.GetLowerBound(1) || col > values.GetUpperBound(1)) return "";
            object value = values[row, col];
            if (value == null) return "";
            return Convert.ToString(value, CultureInfo.CurrentCulture).Trim();
        }

        private static bool LabelEquals(string value, string expected)
        {
            return TkbConst.Compact(value) == TkbConst.Compact(expected);
        }

        private static bool IsBlankMarker(string subject)
        {
            string n = TkbConst.Compact(subject);
            return n == "khonghoc" || n == "nghi" || n == "off" || n == "trong";
        }

        private static bool IsHardSubject(string subject, AppSettings settings)
        {
            if (String.IsNullOrWhiteSpace(subject)) return false;
            foreach (string s in settings.HardSubjects)
                if (TkbConst.Compact(s) == TkbConst.Compact(subject)) return true;
            string n = TkbConst.Compact(subject);
            return n == "chaoco" || n == "sinhhoat" || n == "shcn" || n == "hdtnhn";
        }

        private static object FindSheet(ArrayWorkbook workbook, string canonical, string keyword)
        {
            string target = TkbConst.Compact(canonical);
            object fallback = null;
            foreach (object item in workbook.Worksheets)
            {
                ArraySheet sheet = (ArraySheet)item;
                string name = Convert.ToString(sheet.Name);
                string n = TkbConst.Compact(name);
                if (n == target) return item;
                if (fallback == null && n.Contains(keyword)) fallback = item;
            }
            return fallback;
        }

        private static int FindLabelCol(object[,] values, int row, string label, int maxCols)
        {
            int low = values.GetLowerBound(1);
            int high = Math.Min(values.GetUpperBound(1), low + maxCols - 1);
            for (int col = low; col <= high; col++) if (LabelEquals(Text(values, row, col), label)) return col;
            return -1;
        }

        private static int FindSessionRow(object[,] values, int startRow, int endRow, string session)
        {
            string token = TkbConst.Compact(session);
            endRow = Math.Min(endRow, values.GetUpperBound(0));
            for (int row = startRow; row <= endRow; row++)
            {
                int maxCol = Math.Min(values.GetUpperBound(1), values.GetLowerBound(1) + 7);
                for (int col = values.GetLowerBound(1); col <= maxCol; col++)
                {
                    string n = TkbConst.Compact(Text(values, row, col));
                    if (n.Contains("buoi" + token) || n == token) return row;
                }
            }
            return -1;
        }

        private static int FindDayHeaderRow(object[,] values, int startRow, int endRow)
        {
            endRow = Math.Min(endRow, values.GetUpperBound(0));
            for (int row = startRow; row <= endRow; row++)
            {
                int matches = 0;
                for (int col = values.GetLowerBound(1); col <= values.GetUpperBound(1); col++)
                {
                    string n = TkbConst.Compact(Text(values, row, col));
                    if (Regex.IsMatch(n, @"^(thu|t)?[2-7]$")) matches++;
                }
                if (matches >= 3) return row;
            }
            return -1;
        }

        private static Dictionary<int, string> DayColumns(object[,] values, int headerRow)
        {
            Dictionary<int, string> result = new Dictionary<int, string>();
            int fallback = 0;
            for (int col = values.GetLowerBound(1); col <= values.GetUpperBound(1); col++)
            {
                string raw = Text(values, headerRow, col);
                string n = TkbConst.Compact(raw);
                Match m = Regex.Match(n, @"^(?:thu|t)?([2-7])$");
                if (!m.Success) continue;
                int day = Convert.ToInt32(m.Groups[1].Value);
                result[col] = "Thứ " + day.ToString();
                fallback++;
            }
            return result;
        }

        private static int AbsoluteRow(ArrayRange usedRange, int valueRow)
        {
            return Convert.ToInt32(usedRange.Row) + valueRow - 1;
        }

        private static int AbsoluteCol(ArrayRange usedRange, int valueCol)
        {
            return Convert.ToInt32(usedRange.Column) + valueCol - 1;
        }

        private static string Ref(string sheetName, int row, int col)
        {
            int n = col;
            string letters = "";
            while (n > 0)
            {
                int rem = (n - 1) % 26;
                letters = ((char)('A' + rem)).ToString() + letters;
                n = (n - 1) / 26;
            }
            string safe = sheetName.Contains(" ") ? "'" + sheetName.Replace("'", "''") + "'" : sheetName;
            return safe + "!" + letters + row.ToString();
        }

        private static SchoolClass GetClass(SchoolState state, string className)
        {
            SchoolClass c;
            if (!state.Classes.TryGetValue(className, out c))
            {
                c = new SchoolClass { Name = className };
                state.Classes[className] = c;
            }
            return c;
        }

        private static bool ParseTeacherValue(string value, out string className, out string subject)
        {
            className = null; subject = null;
            Match m = Regex.Match(value ?? "", @"^\s*([0-9]{1,2}(?:\s*/\s*[\p{L}0-9]+|[\p{L}]+[0-9]+))\s*[-–]\s*(.+?)\s*$", RegexOptions.Singleline);
            if (!m.Success) return false;
            className = Regex.Replace(m.Groups[1].Value, @"\s+", "");
            subject = m.Groups[2].Value.Trim();
            return className.Length > 0 && subject.Length > 0;
        }

        private static IEnumerable<(string Session,int Header,int Periods,Dictionary<int,string> Days)> Sections(
            object[,] values, string sheet, int labelRow, int nextLabel)
        {
            var starts=new List<(int Row,string Name)>();
            for(int row=labelRow+1; row<nextLabel; row++)
                foreach(string name in new[]{"Sáng","Chiều"})
                    if(FindSessionRow(values,row,row,name)==row) starts.Add((row,name));
            if(starts.Count==0 || starts.GroupBy(s=>s.Name).Any(g=>g.Count()>1))
                throw new InvalidDataException($"{sheet}!A{labelRow}: khối lịch thiếu buổi hoặc lặp buổi; cần đúng một bảng cho mỗi buổi đã khai báo.");
            for(int i=0;i<starts.Count;i++){
                int end=i+1<starts.Count ? starts[i+1].Row : nextLabel;
                int header=FindDayHeaderRow(values,starts[i].Row,Math.Min(end-1,starts[i].Row+3));
                if(header<0)throw new InvalidDataException($"{sheet}!A{starts[i].Row}: không nhận ra hàng tiêu đề thứ 2–7.");
                var days=DayColumns(values,header);
                if(days.Values.Distinct().Count()!=days.Count)
                    throw new InvalidDataException($"{sheet}!A{header}: thứ bị lặp trong cùng buổi.");
                for(int col=1;col<=values.GetUpperBound(1);col++){
                    string title=TkbConst.Compact(Text(values,header,col));
                    if(title.Length>0 && !days.ContainsKey(col) && !(col==1 && title=="tiet"))
                        throw new InvalidDataException($"{Ref(sheet,header,col)}: cột ngày chưa hỗ trợ. Lịch hiện nhận thứ 2 đến thứ 7.");
                }
                int count=Math.Min(5,end-header-1);
                int periodColumn=days.Keys.Min()-1;
                bool numbered=periodColumn>0 && Text(values,header+1,periodColumn)!="";
                if(numbered){
                    int firstPeriod=int.TryParse(Text(values,header+1,periodColumn),out var first)?first:0;
                    int offset=starts[i].Name=="Chiều" && firstPeriod==6 ? 5 : 0;
                    count=0;
                    for(int row=header+1;row<end;row++){
                        string label=Text(values,row,periodColumn);
                        bool occupied=days.Keys.Any(c=>Text(values,row,c)!="");
                        if(!int.TryParse(label,out int period)){
                            if(occupied)throw new InvalidDataException($"{sheet}!A{row}: có dữ liệu ngoài các dòng tiết đã nhận. Kiểm tra mẫu.");
                            continue;
                        }
                        if(count>=5 || period!=offset+count+1 || row!=header+count+1)
                            throw new InvalidDataException($"{sheet}!A{row}: thứ tự tiết {period} không khớp. Mỗi buổi cần một dãy 1–5 hoặc riêng buổi chiều 6–10.");
                        count++;
                    }
                }else{
                    for(int row=header+count+1;row<end;row++)
                        if(days.Keys.Any(c=>Text(values,row,c)!=""))
                            throw new InvalidDataException($"{sheet}!A{row}: có dữ liệu sau tiết thứ 5; cần cấu hình bố cục khác.");
                }
                if(count==0)throw new InvalidDataException($"{sheet}!A{header}: chưa tìm được dòng tiết.");
                yield return(starts[i].Name,header,count,days);
            }
        }

        private static void ReadTeacherBlock(object[,] values, ArrayRange usedRange, string sheetName, int teacherRow, int nextTeacherRow, string teacher, ParsedWorkbook parsed, AppSettings settings)
        {
            foreach(var (session,header,periods,dayCols) in Sections(values,sheetName,teacherRow,nextTeacherRow))
            for (int p = 1; p <= periods; p++)
            {
                int row = header+p;
                if (row > values.GetUpperBound(0) || row >= nextTeacherRow) break;
                foreach (KeyValuePair<int, string> dc in dayCols)
                {
                    string key = TkbConst.Slot(session, dc.Value, p);
                    int absRow = AbsoluteRow(usedRange, row);
                    int absCol = AbsoluteCol(usedRange, dc.Key);
                    string cellRef = Ref(sheetName, absRow, absCol);
                    parsed.TeacherSlotRefs[teacher + "|" + key] = cellRef;
                    string value = Text(values, row, dc.Key);
                    if (String.IsNullOrWhiteSpace(value)) continue;
                    string className, subject;
                    if (!ParseTeacherValue(value, out className, out subject))
                    {
                        parsed.Issues.Add(new ParseIssue { Sheet=sheetName, Cell=cellRef[(cellRef.LastIndexOf('!')+1)..], SourceValue=value, ClassName = "", Session = session, Day = dc.Value, Period = p, Subject = value, Message = "Ô TKB giáo viên không theo dạng Lớp - Môn." });
                        continue;
                    }
                    SchoolClass c = GetClass(parsed.State, className);
                    ClassCell existing;
                    if (c.Slots.TryGetValue(key, out existing) && existing != null)
                    {
                        if (!TkbConst.SameText(existing.Teacher, teacher))
                            parsed.Issues.Add(new ParseIssue { Sheet=sheetName, Cell=cellRef[(cellRef.LastIndexOf('!')+1)..], SourceValue=value, ClassName = className, Session = session, Day = dc.Value, Period = p, Subject = subject, Message = "Hai giáo viên cùng xuất hiện ở một ô lớp." });
                        continue;
                    }
                    c.Slots[key] = new ClassCell
                    {
                        ClassName = className,
                        Subject = subject,
                        Teacher = teacher,
                        Hard = IsHardSubject(subject, settings),
                        OriginalKey = key,
                        OriginalTeacherCellRef = cellRef
                    };
                }
            }
        }

        private static void ParseTeacherSheet(ArraySheet sheet, ParsedWorkbook parsed, AppSettings settings)
        {
            ArrayRange used = sheet.UsedRange;
            object[,] values = used.Value2 as object[,];
            if (values == null) throw new InvalidDataException("Sheet TKB giáo viên không có dữ liệu dạng bảng.");
            List<Tuple<int, int, string>> headers = new List<Tuple<int, int, string>>();
            for (int row = values.GetLowerBound(0); row <= values.GetUpperBound(0); row++)
            {
                int col = FindLabelCol(values, row, "Giáo viên", 8);
                if (col < 0) continue;
                string teacher = Text(values, row, col + 1);
                if (String.IsNullOrWhiteSpace(teacher)) throw new InvalidDataException($"{sheet.Name}!A{row}: nhãn giáo viên chưa có tên.");
                headers.Add(Tuple.Create(row, col, teacher));
            }
            if (headers.Count == 0) throw new InvalidDataException("Không nhận diện được các khối ‘Giáo viên’ trong sheet TKB giáo viên.");
            foreach(var group in headers.GroupBy(h=>TkbConst.Compact(h.Item3)).Where(g=>g.Count()>1))
                foreach(var h in group)parsed.Issues.Add(new ParseIssue{Sheet=sheet.Name, Cell=Tkb.Data.NormalizedExcel.Address(h.Item1,h.Item2+1),SourceValue=h.Item3,Message="Tên GV trùng giữa các khối; cần đối chiếu mã riêng, không tự gộp danh tính."});
            string sheetName = Convert.ToString(sheet.Name);
            for (int i = 0; i < headers.Count; i++)
            {
                int row = headers[i].Item1;
                int next = i + 1 < headers.Count ? headers[i + 1].Item1 : values.GetUpperBound(0) + 1;
                string teacher = headers[i].Item3.Trim();
                parsed.State.TeacherNames.Add(teacher);
                ReadTeacherBlock(values, used, sheetName, row, next, teacher, parsed, settings);
            }
            
        }

        private static void ParseClassSheet(ArraySheet sheet, ParsedWorkbook parsed, AppSettings settings)
        {
            ArrayRange used = sheet.UsedRange;
            object[,] values = used.Value2 as object[,];
            if (values == null) {  return; }
            string sheetName = Convert.ToString(sheet.Name);
            for (int row = values.GetLowerBound(0); row <= values.GetUpperBound(0); row++)
            {
                int col = FindLabelCol(values, row, "Lớp", 8);
                if (col < 0) continue;
                string className = Text(values, row, col + 1);
                if (!Regex.IsMatch(className,@"^[0-9]{1,2}(?:/[\p{L}0-9]+|[\p{L}]+[0-9]+)$"))
                    throw new InvalidDataException($"{sheetName}!A{row}: mã lớp chưa hỗ trợ. Ví dụ hợp lệ: 12/1 hoặc 12A1.");
                int nextClass = values.GetUpperBound(0) + 1;
                for (int r = row + 1; r <= values.GetUpperBound(0); r++)
                {
                    int c2 = FindLabelCol(values, r, "Lớp", 8);
                    if (c2 >= 0) { nextClass = r; break; }
                }
                SchoolClass cl = GetClass(parsed.State, className);
                foreach(var (session,header,periods,dayCols) in Sections(values,sheetName,row,nextClass))
                for (int p = 1; p <= periods; p++)
                {
                    int rr = header + p;
                    if (rr > values.GetUpperBound(0) || rr >= nextClass) break;
                    foreach (KeyValuePair<int, string> dc in dayCols)
                    {
                        string key = TkbConst.Slot(session, dc.Value, p);
                        int absRow = AbsoluteRow(used, rr);
                        int absCol = AbsoluteCol(used, dc.Key);
                        string cellRef = Ref(sheetName, absRow, absCol);
                        if(!parsed.ClassSlotRefs.TryAdd(className + "|" + key,cellRef))
                            throw new InvalidDataException($"{cellRef}: lịch lớp trùng buổi, thứ và tiết với một khối khác.");
                        string subject = Text(values, rr, dc.Key);
                        if (TkbConst.Compact(subject) is "nghi" or "off" or "khonghoc") parsed.ClosedClassSlots.Add(className+"|"+key);
                        ClassCell cell;
                        if (String.IsNullOrWhiteSpace(subject) || IsBlankMarker(subject))
                        {
                            if(cl.Slots.TryGetValue(key,out cell)&&cell!=null)
                                parsed.Issues.Add(new ParseIssue {TeacherLessonAtBlankClassSlot=String.IsNullOrWhiteSpace(subject),Sheet=sheetName,Cell=Tkb.Data.NormalizedExcel.Address(absRow,absCol),SourceValue=subject,ClassName=className,Session=session,Day=dc.Value,Period=p,Subject=cell.Subject,Message="Bảng giáo viên có tiết nhưng bảng lớp ghi trống/nghỉ."});
                            continue;
                        }
                        if (cl.Slots.TryGetValue(key, out cell) && cell != null)
                        {
                            cell.OriginalClassCellRef = cellRef;
                            if (TkbConst.Compact(subject)=="tdqp" && TkbConst.Compact(cell.Subject) is "gdtc" or "gdqp")
                                cell.Hard = true;
                            else if (!TkbConst.Compact(cell.Subject).Equals(TkbConst.Compact(subject)))
                                parsed.Issues.Add(new ParseIssue { Sheet=sheetName,Cell=Tkb.Data.NormalizedExcel.Address(absRow,absCol),SourceValue=subject,ClassName = className, Session = session, Day = dc.Value, Period = p, Subject = subject, Message = "Môn ở bảng lớp khác tên với môn ở bảng giáo viên." });
                        }
                        else
                        {
                            bool hard = IsHardSubject(subject, settings);
                            cl.Slots[key] = new ClassCell
                            {
                                ClassName = className,
                                Subject = subject,
                                Teacher = null,
                                Hard = true,
                                OriginalKey = key,
                                OriginalClassCellRef = cellRef
                            };
                            if (!hard)
                                parsed.Issues.Add(new ParseIssue { Sheet=sheetName,Cell=Tkb.Data.NormalizedExcel.Address(absRow,absCol),SourceValue=subject,ClassName = className, Session = session, Day = dc.Value, Period = p, Subject = subject, Message = "Không tìm thấy giáo viên dạy tiết này; kiểm tra bảng phân công và bổ sung nguồn." });
                        }
                    }
                }
            }
            
        }

        private static void AssignLessonIds(ParsedWorkbook parsed)
        {
            int n = 1;
            foreach (SchoolClass c in parsed.State.Classes.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                foreach (KeyValuePair<string, ClassCell> pair in c.Slots.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                {
                    if (pair.Value == null) continue;
                    pair.Value.LessonId = "M" + n.ToString("000");
                    pair.Value.ClassName = c.Name;
                    pair.Value.OriginalKey = pair.Key;
                    if (String.IsNullOrWhiteSpace(pair.Value.OriginalClassCellRef))
                    {
                        string r;
                        if (parsed.ClassSlotRefs.TryGetValue(c.Name + "|" + pair.Key, out r)) pair.Value.OriginalClassCellRef = r;
                    }
                    if (!String.IsNullOrWhiteSpace(pair.Value.Teacher) && String.IsNullOrWhiteSpace(pair.Value.OriginalTeacherCellRef))
                    {
                        string r;
                        if (parsed.TeacherSlotRefs.TryGetValue(pair.Value.Teacher + "|" + pair.Key, out r)) pair.Value.OriginalTeacherCellRef = r;
                    }
                    n++;
                }
            }
        }

        public static ParsedWorkbook ReadArrays(ArrayWorkbook workbook, AppSettings settings, string teacherSheet = null, string classSheet = null) {
            var teacher = teacherSheet==null ? FindSheet(workbook,"TKBGiaovien","giaovien") as ArraySheet : workbook.Worksheets.SingleOrDefault(s=>s.Name==teacherSheet);
            var classes = classSheet==null ? FindSheet(workbook,"TKBLop","tkblop") as ArraySheet : workbook.Worksheets.SingleOrDefault(s=>s.Name==classSheet);
            if(teacher == null || classes == null) throw new InvalidDataException("Cần hai sheet TKBGiaovien và TKBLop; chưa đủ dữ liệu để GỠ/ĐẶT.");
            var parsed = new ParsedWorkbook { State = new SchoolState() };
            foreach(var sheet in new[]{teacher,classes}){
                var values=sheet.UsedRange.Value2;
                for(int row=1;row<=values.GetUpperBound(0);row++){
                    for(int col=1;col<=Math.Min(4,values.GetUpperBound(1));col++){
                        string raw=Text(values,row,col);
                        if(raw.Length==0)continue;
                        string label=TkbConst.Compact(raw);
                        if(label is not ("truong" or "hocky" or "namhoc" or "cotacdungtungay"))continue;
                        string value="";
                        for(int next=col+1;next<=values.GetUpperBound(1) && value=="";next++)value=Text(values,row,next);
                        if(value=="")continue;
                        if(parsed.Header.TryGetValue(label,out var previous) && !TkbConst.SameText(previous,value))
                            throw new InvalidDataException($"{Ref(sheet.Name,row,col)}: thông tin {raw} khác giữa các khối lịch ({previous} / {value}).");
                        parsed.Header[label]=value;
                    }
                }
            }
            ParseTeacherSheet(teacher,parsed,settings); ParseClassSheet(classes,parsed,settings);
            AssignLessonIds(parsed);
            parsed.ClassCount=parsed.State.Classes.Count; parsed.TeacherCount=parsed.State.TeacherNames.Count;
            if(parsed.ClassCount==0||parsed.TeacherCount==0||parsed.ClassSlotRefs.Count==0) throw new InvalidDataException("Không nhận diện đủ khối lớp/giáo viên và ngày, buổi, tiết.");
            foreach(var cl in parsed.State.Classes.Values) foreach(var pair in cl.Slots) {
                if(pair.Value!=null&&!parsed.ClassSlotRefs.ContainsKey(cl.Name+"|"+pair.Key)) parsed.Issues.Add(new ParseIssue {ClassName=cl.Name,Message="Tiết giáo viên nằm ngoài các ô lớp đã đọc: "+pair.Key});
            }
            parsed.SheetNotes.Add("Đọc XLSX không dùng Excel COM; mã M được cấp theo thứ tự nhập, chỉ có hiệu lực trong bản dữ liệu này.");
            return parsed;
        }
    }
    public sealed class ArrayWorkbook { public List<ArraySheet> Worksheets {get;set;} = new(); }
    public sealed class ArraySheet { public string Name {get;set;} public ArrayRange UsedRange {get;set;} }
    public sealed class ArrayRange { public int Row {get;set;}=1; public int Column {get;set;}=1; public object[,] Value2 {get;set;} }
}
