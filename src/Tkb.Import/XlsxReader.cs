using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace TKBTinhNguoi;

// Limited STKB layout adapter, not a general Excel engine. Never evaluates formulas/macros.
public static partial class WorkbookImport
{
    public static ParsedWorkbook ReadXlsx(Stream input, string filename, AppSettings settings, string teacherSheet = null, string classSheet = null)
    {
        if (!filename.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Bản thử hỗ trợ .xlsx. Hãy lưu bản sao .xlsx từ Excel; giữ nguyên file gốc.");
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, true);
        if (zip.Entries.Count > 256 || zip.Entries.Sum(x => x.Length) > 32 * 1024 * 1024 ||
            zip.Entries.Any(x=>x.FullName.EndsWith("vbaProject.bin",StringComparison.OrdinalIgnoreCase)) ||
            zip.Entries.Select(x=>x.FullName).Distinct().Count()!=zip.Entries.Count)
            throw new InvalidDataException("Workbook vượt giới hạn 32 MB sau giải nén hoặc 256 thành phần.");
        XDocument Read(string path)
        {
            var e = zip.GetEntry(path) ?? throw new InvalidDataException("Thiếu thành phần XLSX: " + path);
            using var stream = e.Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 32 * 1024 * 1024 });
            return XDocument.Load(reader);
        }
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var strings = zip.GetEntry("xl/sharedStrings.xml") == null ? Array.Empty<string>() : Read("xl/sharedStrings.xml").Descendants(ns + "si").Select(si => string.Concat(si.Descendants(ns + "t").Select(t => t.Value))).ToArray();
        var relations = Read("xl/_rels/workbook.xml.rels").Root!.Elements().ToDictionary(e => (string)e.Attribute("Id")!, e => e);
        var workbook = new ArrayWorkbook();
        foreach (var sheet in Read("xl/workbook.xml").Descendants(ns + "sheet"))
        {
            string name = (string)sheet.Attribute("name")!;
            string normalized = TkbConst.Compact(name);
            if (teacherSheet != null ? name != teacherSheet && name != classSheet : !normalized.Contains("giaovien") && !normalized.Contains("tkblop")) continue;
            var link = relations[(string)sheet.Attribute(rel + "id")!];
            if ((string)link.Attribute("TargetMode") == "External") throw new InvalidDataException("Không đọc liên kết ngoài.");
            var uri = new Uri(new Uri("https://workbook.invalid/xl/workbook.xml"), (string)link.Attribute("Target")!);
            if (uri.Host != "workbook.invalid" || !uri.AbsolutePath.StartsWith("/xl/")) throw new InvalidDataException("Đường dẫn sheet không hợp lệ.");
            var cells = new List<(int Row, int Col, string Value)>();
            var seen = new HashSet<string>();
            var xml=Read(uri.AbsolutePath.TrimStart('/'));
            if(xml.Descendants(ns+"mergeCell").FirstOrDefault() is XElement merge)
                throw new InvalidDataException($"{name}!{((string)merge.Attribute("ref")??"A1").Split(':')[0]}: mẫu bảng khối hiện chưa kiểm định ô gộp; hãy cung cấp bản sao với nội dung được đối chiếu ở từng ô.");
            foreach (var cell in xml.Descendants(ns + "c"))
            {
                string address = (string)cell.Attribute("r") ?? "";
                var match = Regex.Match(address, "^([A-Z]{1,2})([1-9][0-9]{0,4})$");
                if (!match.Success || !seen.Add(address)) throw new InvalidDataException("Tọa độ ô thiếu, trùng hoặc không hỗ trợ.");
                int col = match.Groups[1].Value.Aggregate(0, (a, c) => a * 26 + c - 'A' + 1);
                int row = int.Parse(match.Groups[2].Value);
                if (row > 10000 || col > 32 || cells.Count >= 300000) throw new InvalidDataException("Sheet vượt giới hạn 10.000 hàng / 32 cột.");
                if (cell.Element(ns + "f") != null) throw new InvalidDataException($"{name}!{address}: có công thức. Cần bản sao đã dán giá trị để tránh đọc kết quả cũ.");
                string type = (string)cell.Attribute("t") ?? "";
                string value = cell.Element(ns + "v")?.Value ?? "";
                if (type == "e") throw new InvalidDataException($"{name}!{address}: ô Excel có lỗi.");
                if (type == "s") {
                    if (!int.TryParse(value, out int index) || index < 0 || index >= strings.Length) throw new InvalidDataException("Chỉ số chuỗi Excel không hợp lệ.");
                    value = strings[index];
                }
                if (type == "inlineStr") value = string.Concat(cell.Descendants(ns + "t").Select(t => t.Value));
                cells.Add((row, col, value));
            }
            if (cells.Count == 0) throw new InvalidDataException("Sheet rỗng: " + name);
            var values = (object[,])Array.CreateInstance(typeof(object), new[] { cells.Max(c => c.Row), cells.Max(c => c.Col) }, new[] { 1, 1 });
            foreach (var cell in cells) values[cell.Row, cell.Col] = cell.Value;
            workbook.Worksheets.Add(new ArraySheet { Name = name, UsedRange = new ArrayRange { Value2 = values } });
        }
        if (workbook.Worksheets.Count != 2) throw new InvalidDataException("Cần đúng một sheet giáo viên và một sheet lớp; hãy làm rõ tên sheet trùng trước khi nhập.");
        return ReadArrays(workbook, settings, teacherSheet, classSheet);
    }
}
