using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Tkb.Data;
namespace Tkb.Engine;

public sealed record WorkbookCheck(string Code,string Name,bool Required,bool Passed,string Error);
public sealed record WorkbookExpectation(Guid ExportId,Guid DraftId,string Kind,long DraftRevision,int Cursor,int MaxCursor,DateTimeOffset ExportedAt,string PlanHash){public int ImpactLayout{get;init;} public string CertificateHash{get;init;}="";}
public sealed record WorkbookValidationReport(string Schema,string Version,bool Valid,string FileHash,ValidationBinding? Binding,WorkbookCheck[] Checks,PlanValidationReport? PlanValidation);

// Independent OOXML reader: this assembly references only Contracts, never the writer, jobs or UI.
public sealed class WorkbookEvidence
{
    public const string Namespace="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public IReadOnlyDictionary<string,string[][]> Sheets {get;}
    public IReadOnlyDictionary<string,int[][]> Styles {get;}
    WorkbookEvidence(Dictionary<string,string[][]> sheets,Dictionary<string,int[][]> styles){Sheets=sheets;Styles=styles;}
    public static WorkbookEvidence Read(byte[] bytes)
    {
        if(bytes.Length>8*1024*1024)throw new InvalidDataException("Tệp vượt 8 MiB.");
        using var zip=new ZipArchive(new MemoryStream(bytes));
        if(zip.Entries.Count>100||zip.Entries.Sum(e=>e.Length)>32*1024*1024||zip.Entries.Select(e=>e.FullName).Distinct(StringComparer.Ordinal).Count()!=zip.Entries.Count)throw new InvalidDataException("Gói OOXML vượt giới hạn hoặc trùng entry.");
        XDocument ReadXml(string name){using var stream=(zip.GetEntry(name)??throw new InvalidDataException("Thiếu "+name)).Open();using var r=XmlReader.Create(stream,new(){DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=32*1024*1024});return XDocument.Load(r);}
        var all=zip.Entries.ToDictionary(e=>e.FullName,e=>ReadXml(e.FullName));
        var allowed=new HashSet<string>(["[Content_Types].xml","_rels/.rels","xl/workbook.xml","xl/styles.xml","xl/_rels/workbook.xml.rels"],StringComparer.Ordinal);
        XNamespace n=Namespace,rn="http://schemas.openxmlformats.org/package/2006/relationships",rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var links=all["xl/_rels/workbook.xml.rels"].Descendants(rn+"Relationship").ToDictionary(e=>(string)e.Attribute("Id")!,e=>(string)e.Attribute("Target")!);
        foreach(var xml in all.Values){
            if(xml.Descendants().Any(e=>e.Name.LocalName is "f" or "hyperlink" or "externalReference" or "oleObject"))throw new InvalidDataException("Không cho phép công thức, hyperlink hoặc liên kết ngoài.");
            foreach(var link in xml.Descendants(rn+"Relationship"))if(link.Attribute("TargetMode")!=null||((string?)link.Attribute("Target")) is not string target||target.Contains(':')||target.Contains("..")||target.StartsWith('/'))throw new InvalidDataException("Quan hệ gói không được ra ngoài tệp.");
        }
        var sheets=new Dictionary<string,string[][]>(StringComparer.Ordinal);
        var styles=new Dictionary<string,int[][]>(StringComparer.Ordinal);
        if(all["[Content_Types].xml"].Descendants().Attributes("ContentType").Any(a=>a.Value.Contains("macro",StringComparison.OrdinalIgnoreCase)||a.Value.Contains("vba",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("Không cho phép kiểu nội dung macro.");
        foreach(var s in all["xl/workbook.xml"].Descendants(n+"sheet")){
            string name=(string)s.Attribute("name")!,path="xl/"+links[(string)s.Attribute(rel+"id")!];
            if(!path.StartsWith("xl/worksheets/sheet",StringComparison.Ordinal)||!path.EndsWith(".xml",StringComparison.Ordinal)||!allowed.Add(path))throw new InvalidDataException("Đường dẫn sheet không hợp lệ.");
            var xml=all[path];var rows=new List<string[]>();int rowNumber=1;
            foreach(var row in xml.Descendants(n+"sheetData").Elements(n+"row")){
                if(rows.Count>20000||(string?)row.Attribute("r")!=rowNumber.ToString(CultureInfo.InvariantCulture))throw new InvalidDataException("Dòng không liên tục hoặc vượt giới hạn.");
                var cells=new List<string>();foreach(var c in row.Elements(n+"c")){
                    if(cells.Count>=32||(string?)c.Attribute("r")!=Address(rowNumber,cells.Count+1))throw new InvalidDataException("Ô bị thiếu, lặp hoặc sai vị trí.");
                    string? type=(string?)c.Attribute("t");string value;
                    if(type=="inlineStr"&&c.Element(n+"v")==null&&c.Element(n+"is")!=null)value=string.Concat(c.Descendants(n+"t").Select(t=>t.Value));
                    else if(type==null&&c.Element(n+"is")==null&&c.Elements(n+"v").Count()==1&&long.TryParse(c.Element(n+"v")!.Value,NumberStyles.Integer,CultureInfo.InvariantCulture,out _))value=c.Element(n+"v")!.Value;
                    else throw new InvalidDataException("Kiểu ô không thuộc hợp đồng xuất.");
                    if(value.Length>WorkbookTextLimits.ForSheet(name))throw new InvalidDataException("Ô vượt giới hạn độ dài của bảng "+name+".");cells.Add(value);
                }
                rows.Add(cells.ToArray());rowNumber++;
            }
            if(rows.Count==0||rows[0].Length==0||rows.Any(x=>x.Length!=rows[0].Length)||rows[0].Distinct().Count()!=rows[0].Length)throw new InvalidDataException("Bảng thiếu header hoặc sai số cột.");
            sheets.Add(name,rows.ToArray());
            styles.Add(name,xml.Descendants(n+"sheetData").Elements(n+"row").Select(row=>row.Elements(n+"c").Select(cell=>int.Parse((string?)cell.Attribute("s")??"0",CultureInfo.InvariantCulture)).ToArray()).ToArray());
        }
        if(sheets.Count is <1 or >16||!zip.Entries.Select(e=>e.FullName).ToHashSet(StringComparer.Ordinal).SetEquals(allowed))throw new InvalidDataException("Gói chứa phần ngoài hợp đồng (macro, liên kết hoặc entry lạ).");
        var defined=all["xl/workbook.xml"].Descendants(n+"definedName").ToArray();
        if(defined.Length!=sheets.Count*2)throw new InvalidDataException("Thiếu/thừa vùng in và tiêu đề.");
        for(int i=0;i<sheets.Count;i++){var (name,rows)=sheets.ElementAt(i);var local=defined.Where(d=>(string?)d.Attribute("localSheetId")==i.ToString(CultureInfo.InvariantCulture)).ToArray();var area="'"+name+"'!$A$1:$"+Address(1,rows[0].Length).TrimEnd('1')+"$"+rows.Length;
            if(local.Length!=2||!local.Any(d=>(string?)d.Attribute("name")=="_xlnm.Print_Titles"&&d.Value=="'"+name+"'!$1:$1")||!local.Any(d=>(string?)d.Attribute("name")=="_xlnm.Print_Area"&&d.Value==area))throw new InvalidDataException("Vùng in/tiêu đề không khớp bảng hoặc có công thức ngoài.");}

        var fills=all["xl/styles.xml"].Descendants(n+"fills").Elements(n+"fill").ToArray();var formats=all["xl/styles.xml"].Descendants(n+"cellXfs").Elements(n+"xf").ToArray();
        if(formats.Length!=4||(string?)fills[int.Parse((string)formats[2].Attribute("fillId")!,CultureInfo.InvariantCulture)].Descendants(n+"fgColor").Single().Attribute("rgb")!="FFDCFCE7"||(string?)fills[int.Parse((string)formats[3].Attribute("fillId")!,CultureInfo.InvariantCulture)].Descendants(n+"fgColor").Single().Attribute("rgb")!="FFF1F5F9")throw new InvalidDataException("Sai bảng màu trạng thái.");
        return new(sheets,styles);
    }
    public string[][] Rows(string sheet,string[] headers){if(!Sheets.TryGetValue(sheet,out var rows)||!rows[0].SequenceEqual(headers))throw new InvalidDataException("Sai sheet/cột "+sheet);return rows.Skip(1).ToArray();}
    static string Address(int row,int col){string s="";while(col>0){col--;s=(char)('A'+col%26)+s;col/=26;}return s+row;}
}

public static class WorkbookColumns
{
    public const string ActivitySheet="HOAT_DONG_CO_DINH";
    public static string[] Activities=>["ActivityId","Hoạt động","Tuần","Thứ","Buổi","Tiết","Đối tượng","Mã đối tượng","Ô nguồn"];
    public const string TeacherCatalogSheet="DANH_MUC_GV";
    public static string[] Timetable=>["LessonKey","TeacherId","ClassId","SubjectId","Week","Day","Session","Period","Locked","TeacherName","ClassName","SubjectName","RoomId","LessonId"];
    public static string[] Steps=>["STT","StepId","Nhóm giao dịch","GỠ/ĐẶT","LessonId","TeacherId","Giáo viên","ClassId","SubjectId","Tuần","Thứ nguồn","Buổi nguồn","Tiết nguồn","Thứ đích","Buổi đích","Tiết đích","Bước tiên quyết","Trạng thái","Nhãn trạng thái","Thực hiện UTC","Hoàn tác UTC","Ghi chú"];
    public static string[] Command=>["ConstraintId","TeacherId","Diễn giải đã chốt","Loại","Hard/soft","Trọng số","Tuần","Thứ","Buổi","Tiết","Trừ thứ","Giới hạn","Tiêu chí","LessonIds","Vi phạm trước","Vi phạm sau","Kết quả"];
    public static string[] Impact=>[..LegacyImpact,"Buổi một tiết trước","Buổi một tiết sau","Nối trưa trước","Nối trưa sau","Ngày dạy trước","Ngày dạy sau","Chuỗi dài nhất trước","Chuỗi dài nhất sau"];
    public static string[] LegacyImpact=>["TeacherId","Giáo viên","Phạm vi tuần","Tổng tiết trước","Tổng tiết sau","Buổi trước","Buổi sau","Tiết đầu trước","Tiết đầu sau","Tiết cuối trước","Tiết cuối sau","Trống trước","Trống sau","Tiết chuyển","Đạt trước","Chưa đạt trước","Đạt sau","Chưa đạt sau","Bất lợi trước","Bất lợi sau","Tăng bất lợi"];
    public static string[] Checks=>["Mã kiểm tra","Phép kiểm tra","Bắt buộc","Kết quả","Lỗi","ValidatorVersion","WorkbookValidatorVersion","DatasetId","DatasetRevision","NormalizedHash","CommandHash","PlanHash","PolicyHash"];
    public static string[] Audit=>["EventId","ActorId","Người thao tác","Thời gian UTC","Hành động","StepId","Revision trước","Revision sau","Bước trước","Bước sau","Trạng thái trước","Trạng thái sau","PreviousHash","Hash"];
    public static string[] Required=>["TONG_QUAN","LENH_DA_CHOT","GO_DAT_TUNG_BUOC","TKB_GV_TRUOC","TKB_GV_SAU","TKB_HS_TRUOC","TKB_HS_SAU","TAC_DONG","KIEM_DINH","TKB_NHAP","VUNG_TAM","NHAT_KY","CONG_THUC"];
}
