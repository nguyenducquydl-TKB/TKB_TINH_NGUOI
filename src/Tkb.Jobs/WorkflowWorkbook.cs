using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Tkb.Data;
using Tkb.Engine;
namespace Tkb.Web.Security;

public sealed record ReportCell(string Value,bool Numeric=false)
{
    public static ReportCell Text(object? v)=>new(Convert.ToString(v,CultureInfo.InvariantCulture)??"");
    public static ReportCell Number(long v)=>new(v.ToString(CultureInfo.InvariantCulture),true);
}
public sealed record ReportSheet(string Name,ReportCell[][] Rows){public int[] RowStyles{get;init;}=[];}
public sealed record WorkbookProjection(string Schema,Guid ExportId,Guid TenantId,Guid DraftId,string Kind,ReportSheet[] Sheets){public WorkbookExpectation? Expectation{get;init;}}

// Small OOXML serializer: no COM, macros, formulas, external relationships, or client-supplied paths.
// Independent read-back below compares every cell/type and checks the two timetable projections.
public static class WorkflowWorkbook
{
    const string Ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string Rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public static byte[] Write(WorkbookProjection p)
    {
        if(p.Sheets.Length is <1 or >16||p.Sheets.Select(s=>s.Name).Distinct().Count()!=p.Sheets.Length||p.Sheets.Any(s=>s.Rows.Length>20001||s.Rows.Any(r=>r.Length>32||r.Any(c=>c.Value.Length>WorkbookTextLimits.ForSheet(s.Name)))))throw new InvalidDataException("Báo cáo vượt giới hạn xuất; không cắt bỏ bằng chứng.");
        using var memory=new MemoryStream();using(var zip=new ZipArchive(memory,ZipArchiveMode.Create,true)){
            void Xml(string name,Action<XmlWriter> body){using var stream=zip.CreateEntry(name,CompressionLevel.Optimal).Open();using var w=XmlWriter.Create(stream,new(){Encoding=new UTF8Encoding(false),CloseOutput=false});w.WriteStartDocument();body(w);w.WriteEndDocument();}
            Xml("[Content_Types].xml",w=>{w.WriteStartElement("Types","http://schemas.openxmlformats.org/package/2006/content-types");foreach(var (ext,type) in new[]{("rels","application/vnd.openxmlformats-package.relationships+xml"),("xml","application/xml")}){w.WriteStartElement("Default");w.WriteAttributeString("Extension",ext);w.WriteAttributeString("ContentType",type);w.WriteEndElement();}foreach(var (part,type) in new[]{("/xl/workbook.xml","application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"),("/xl/styles.xml","application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml")}.Concat(p.Sheets.Select((s,i)=>("/xl/worksheets/sheet"+(i+1)+".xml","application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")))){w.WriteStartElement("Override");w.WriteAttributeString("PartName",part);w.WriteAttributeString("ContentType",type);w.WriteEndElement();}w.WriteEndElement();});
            void Links(XmlWriter w,IEnumerable<(string id,string type,string target)> rows){w.WriteStartElement("Relationships","http://schemas.openxmlformats.org/package/2006/relationships");foreach(var r in rows){w.WriteStartElement("Relationship");w.WriteAttributeString("Id",r.id);w.WriteAttributeString("Type",Rel+"/"+r.type);w.WriteAttributeString("Target",r.target);w.WriteEndElement();}w.WriteEndElement();}
            Xml("_rels/.rels",w=>Links(w,[("rId1","officeDocument","xl/workbook.xml")]));
            Xml("xl/_rels/workbook.xml.rels",w=>Links(w,p.Sheets.Select((s,i)=>("rId"+(i+1),"worksheet","worksheets/sheet"+(i+1)+".xml")).Append(("styles","styles","styles.xml"))));
            Xml("xl/workbook.xml",w=>{w.WriteStartElement("workbook",Ns);w.WriteStartElement("sheets");for(int i=0;i<p.Sheets.Length;i++){w.WriteStartElement("sheet");w.WriteAttributeString("name",p.Sheets[i].Name);w.WriteAttributeString("sheetId",(i+1).ToString());w.WriteAttributeString("r","id",Rel,"rId"+(i+1));w.WriteEndElement();}w.WriteEndElement();w.WriteStartElement("definedNames");for(int i=0;i<p.Sheets.Length;i++){w.WriteStartElement("definedName");w.WriteAttributeString("name","_xlnm.Print_Titles");w.WriteAttributeString("localSheetId",i.ToString());w.WriteString("\'"+p.Sheets[i].Name+"\'!$1:$1");w.WriteEndElement();w.WriteStartElement("definedName");w.WriteAttributeString("name","_xlnm.Print_Area");w.WriteAttributeString("localSheetId",i.ToString());w.WriteString("'"+p.Sheets[i].Name+"'!$A$1:$"+NormalizedExcel.Address(1,p.Sheets[i].Rows.Max(r=>r.Length)).TrimEnd('1')+"$"+p.Sheets[i].Rows.Length);w.WriteEndElement();}w.WriteEndElement();w.WriteEndElement();});
            Xml("xl/styles.xml",w=>{
                XDocument.Parse("""
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <fonts count="2"><font><sz val="11"/><name val="Arial"/><color rgb="FF0F172A"/></font><font><b/><sz val="11"/><name val="Arial"/><color rgb="FFFFFFFF"/></font></fonts>
                  <fills count="5"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FF2563EB"/><bgColor indexed="64"/></patternFill></fill><fill><patternFill patternType="solid"><fgColor rgb="FFDCFCE7"/><bgColor indexed="64"/></patternFill></fill><fill><patternFill patternType="solid"><fgColor rgb="FFF1F5F9"/><bgColor indexed="64"/></patternFill></fill></fills>
                  <borders count="2"><border/><border><right style="hair"><color rgb="FFCBD5E1"/></right><bottom style="hair"><color rgb="FFE2E8F0"/></bottom></border></borders><cellStyleXfs count="1"><xf/></cellStyleXfs>
                  <cellXfs count="4"><xf fontId="0" fillId="0" borderId="1" xfId="0"><alignment vertical="center" wrapText="1"/></xf><xf fontId="1" fillId="2" borderId="0" xfId="0" applyFill="1" applyFont="1"><alignment vertical="center" horizontal="center" wrapText="1"/></xf><xf fontId="0" fillId="3" borderId="1" xfId="0" applyFill="1"><alignment vertical="center" wrapText="1"/></xf><xf fontId="0" fillId="4" borderId="1" xfId="0" applyFill="1"><alignment vertical="center" wrapText="1"/></xf></cellXfs>
                  <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
                </styleSheet>
                """).Root!.WriteTo(w);
            });
            for(int index=0;index<p.Sheets.Length;index++){var sheet=p.Sheets[index];var widths=Enumerable.Range(0,sheet.Rows.Max(r=>r.Length)).Select(col=>Math.Min(sheet.Rows[0].Length<=2?96:52,Math.Max(14,sheet.Rows.Max(r=>col<r.Length?r[col].Value.Length:0)+2))).ToArray();Xml("xl/worksheets/sheet"+(index+1)+".xml",w=>{
                w.WriteStartElement("worksheet",Ns);w.WriteStartElement("sheetViews");w.WriteStartElement("sheetView");w.WriteAttributeString("workbookViewId","0");w.WriteAttributeString("showGridLines","0");w.WriteStartElement("pane");w.WriteAttributeString("ySplit","1");w.WriteAttributeString("topLeftCell","A2");w.WriteAttributeString("activePane","bottomLeft");w.WriteAttributeString("state","frozen");w.WriteEndElement();w.WriteEndElement();w.WriteEndElement();
                w.WriteStartElement("cols");for(int col=1;col<=sheet.Rows.Max(r=>r.Length);col++){w.WriteStartElement("col");w.WriteAttributeString("min",col.ToString());w.WriteAttributeString("max",col.ToString());w.WriteAttributeString("width",widths[col-1].ToString());w.WriteAttributeString("customWidth","1");w.WriteEndElement();}w.WriteEndElement();
                w.WriteStartElement("sheetData");for(int row=0;row<sheet.Rows.Length;row++){w.WriteStartElement("row");w.WriteAttributeString("r",(row+1).ToString());int lines=sheet.Rows[row].Select((c,i)=>(int)Math.Ceiling(c.Value.Length/(double)Math.Max(1,widths[i]-2))).DefaultIfEmpty(1).Max();w.WriteAttributeString("ht",Math.Max(row==0?36:30,lines*16+12).ToString());w.WriteAttributeString("customHeight","1");for(int col=0;col<sheet.Rows[row].Length;col++){var c=sheet.Rows[row][col];w.WriteStartElement("c");w.WriteAttributeString("r",NormalizedExcel.Address(row+1,col+1));w.WriteAttributeString("s",row==0?"1":sheet.RowStyles.ElementAtOrDefault(row-1).ToString());if(c.Numeric){if(!long.TryParse(c.Value,NumberStyles.Integer,CultureInfo.InvariantCulture,out _))throw new InvalidDataException("Ô số không hợp lệ.");w.WriteElementString("v",Ns,c.Value);}else{w.WriteAttributeString("t","inlineStr");w.WriteStartElement("is");w.WriteStartElement("t");w.WriteAttributeString("xml","space","http://www.w3.org/XML/1998/namespace","preserve");w.WriteString(c.Value);w.WriteEndElement();w.WriteEndElement();}w.WriteEndElement();}w.WriteEndElement();}w.WriteEndElement();
                if(sheet.Rows.Length>0){w.WriteStartElement("autoFilter");w.WriteAttributeString("ref","A1:"+NormalizedExcel.Address(sheet.Rows.Length,sheet.Rows.Max(r=>r.Length)));w.WriteEndElement();}w.WriteStartElement("pageMargins");foreach(var side in new[]{"left","right","top","bottom","header","footer"})w.WriteAttributeString(side,side is "header" or "footer"?"0.2":"0.35");w.WriteEndElement();w.WriteStartElement("pageSetup");w.WriteAttributeString("orientation","landscape");w.WriteAttributeString("paperSize",sheet.Rows[0].Length>10?"8":"9");w.WriteAttributeString("scale","100");w.WriteEndElement();w.WriteEndElement();});}
        }
        var bytes=memory.ToArray();if(bytes.Length>8*1024*1024)throw new InvalidDataException("Báo cáo vượt 8 MiB.");return bytes;
    }
    public static void Check(byte[] bytes,WorkbookProjection expected)
    {
        using var zip=new ZipArchive(new MemoryStream(bytes));if(zip.Entries.Sum(e=>e.Length)>32*1024*1024||zip.Entries.Select(e=>e.FullName).Distinct().Count()!=zip.Entries.Count)throw new InvalidDataException("Gói xuất không hợp lệ.");
        XDocument Read(string name){using var stream=(zip.GetEntry(name)??throw new InvalidDataException("Thiếu sheet báo cáo.")).Open();using var reader=XmlReader.Create(stream,new(){DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=32*1024*1024});return XDocument.Load(reader);}
        XNamespace ns=Ns;var workbook=Read("xl/workbook.xml");if(!workbook.Descendants(ns+"sheet").Select(s=>(string?)s.Attribute("name")).SequenceEqual(expected.Sheets.Select(s=>s.Name)))throw new InvalidDataException("Danh sách sheet không khớp.");
        for(int i=0;i<expected.Sheets.Length;i++){var xml=Read("xl/worksheets/sheet"+(i+1)+".xml");if(xml.Descendants(ns+"f").Any())throw new InvalidDataException("Báo cáo không được chứa công thức.");var cells=xml.Descendants(ns+"c").ToDictionary(c=>(string)c.Attribute("r")!);var rows=expected.Sheets[i].Rows;if(cells.Count!=rows.Sum(r=>r.Length))throw new InvalidDataException("Số ô báo cáo khác bằng chứng.");for(int r=0;r<rows.Length;r++)for(int c=0;c<rows[r].Length;c++){var value=rows[r][c];if(!cells.TryGetValue(NormalizedExcel.Address(r+1,c+1),out var cell)||(value.Numeric?(string?)cell.Element(ns+"v"):string.Concat(cell.Descendants(ns+"t").Select(t=>t.Value)))!=value.Value||(!value.Numeric&&(string?)cell.Attribute("t")!="inlineStr"))throw new InvalidDataException("Nội dung ô báo cáo không khớp.");}}
    }
}
