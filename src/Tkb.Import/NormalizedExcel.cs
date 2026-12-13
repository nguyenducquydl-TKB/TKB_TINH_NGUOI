using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;
namespace Tkb.Data;
public static class NormalizedExcel {
 public static string[] Required=>new[]{"LessonKey","TeacherId","ClassId","SubjectId","Week","Day","Session","Period","Locked"};
 public static string[] Optional=>new[]{"TeacherName","ClassName","SubjectName","RoomId"};
 internal sealed record Sheet(string Name,Dictionary<string,string> Cells,string[] Merges){public string Get(int row,int col)=>Cells.GetValueOrDefault(Address(row,col),"");}
 sealed record Row(string Key,string Teacher,string Class,string Subject,int Week,int Day,string Session,int Period,string Room,bool Locked,string Sheet,string Cell,string TeacherName,string ClassName,string SubjectName);
 public static string Address(int row,int col){string s="";for(;col>0;col=(col-1)/26)s=(char)('A'+(col-1)%26)+s;return s+row;}
 internal static Dictionary<string,Sheet> Open(byte[] bytes){
  if(bytes.Length==0||bytes.Length>8*1024*1024)throw new InvalidDataException("Chỉ nhận .xlsx tối đa 8 MiB.");
  using var zip=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read);
  if(zip.Entries.Count>256||zip.Entries.Sum(x=>x.Length)>32*1024*1024||zip.Entries.Select(x=>x.FullName).Distinct().Count()!=zip.Entries.Count||zip.Entries.Any(x=>x.FullName.EndsWith("vbaProject.bin",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("XLSX vượt giới hạn hoặc chứa macro/thành phần trùng.");
  XDocument Read(string path){var e=zip.GetEntry(path)??throw new InvalidDataException("Thiếu thành phần XLSX.");using var s=e.Open();using var reader=XmlReader.Create(s,new(){DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=32*1024*1024});return XDocument.Load(reader);}
  XNamespace ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main",rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
  var strings=zip.GetEntry("xl/sharedStrings.xml")==null?Array.Empty<string>():Read("xl/sharedStrings.xml").Descendants(ns+"si").Select(x=>string.Concat(x.Descendants(ns+"t").Select(t=>t.Value))).ToArray();
  var links=Read("xl/_rels/workbook.xml.rels").Root.Elements().ToDictionary(x=>(string)x.Attribute("Id"));var result=new Dictionary<string,Sheet>(StringComparer.Ordinal);
  foreach(var sheet in Read("xl/workbook.xml").Descendants(ns+"sheet")){
   var name=(string)sheet.Attribute("name");var link=links[(string)sheet.Attribute(rel+"id")];
   if((string)link.Attribute("TargetMode")=="External")throw new InvalidDataException("Không nhận liên kết ngoài.");
   var uri=new Uri(new Uri("https://workbook.invalid/xl/workbook.xml"),(string)link.Attribute("Target"));
   if(uri.Host!="workbook.invalid"||!uri.AbsolutePath.StartsWith("/xl/"))throw new InvalidDataException("Đường dẫn sheet không hợp lệ.");
   var xml=Read(uri.AbsolutePath.TrimStart('/'));var cells=new Dictionary<string,string>();
   foreach(var c in xml.Descendants(ns+"c")){
    var address=(string)c.Attribute("r")??"";if(!Regex.IsMatch(address,"^[A-Z]{1,2}[1-9][0-9]{0,4}$"))throw new InvalidDataException(name+"!"+address+": tọa độ không hỗ trợ.");
    int row=int.Parse(Regex.Match(address,"[0-9]+$").Value);int col=address.TakeWhile(char.IsLetter).Aggregate(0,(a,v)=>a*26+v-'A'+1);if(row>20001||col>32||cells.Count>=400000)throw new InvalidDataException(name+"!"+address+": vượt giới hạn 20.000 dòng tiết / 32 cột.");
    string t=(string)c.Attribute("t")??"",value=c.Element(ns+"v")?.Value??"";
    if(c.Element(ns+"f")!=null)value="\0FORMULA";else if(t=="e")value="\0ERROR";else if(t=="s"){if(!int.TryParse(value,out int i)||i<0||i>=strings.Length)throw new InvalidDataException(name+"!"+address+": chỉ số chuỗi lỗi.");value=strings[i];}else if(t=="inlineStr")value=string.Concat(c.Descendants(ns+"t").Select(x=>x.Value));
    if(value.Length>WorkbookTextLimits.ForSheet(name))throw new InvalidDataException(name+"!"+address+": nội dung ô vượt giới hạn độ dài của bảng.");
    if(!cells.TryAdd(address,value.Trim()))throw new InvalidDataException(name+"!"+address+": ô trùng.");
   }
   if(!result.TryAdd(name,new(name,cells,xml.Descendants(ns+"mergeCell").Select(x=>(string)x.Attribute("ref")).ToArray())))throw new InvalidDataException("Tên sheet trùng.");
  }return result;
 }
 public static SheetInfo[] Inspect(byte[] bytes)=>Open(bytes).Values.Select(s=>new SheetInfo(s.Name,Enumerable.Range(1,32).Select(c=>s.Get(1,c)).ToArray())).ToArray();
 public static ImportMapping Default(ImportScope scope)=>new(new("TKB_GV",Required.Concat(Optional).ToDictionary(x=>x,x=>x)),new("TKB_HS",Required.Concat(Optional).ToDictionary(x=>x,x=>x)),scope,false);
 public static NormalizedData Read(byte[] bytes,ImportMapping map){
  if(MatrixTimetableImport.Selected(map))return MatrixTimetableImport.Read(bytes,map);
  if(map.Layout is not (null or "rows"))throw new InvalidDataException("Chưa hỗ trợ kiểu bố cục đã chọn.");
  var issues=new List<DataIssue>();var sheets=Open(bytes);var originalCells=sheets.ToDictionary(p=>p.Key,p=>new Dictionary<string,string>(p.Value.Cells));
  void Error(string code,string sheet,string cell,string reason,string fix)=>issues.Add(new(code,sheet,cell,reason,fix){Value=originalCells.TryGetValue(sheet,out var origin)?origin.GetValueOrDefault(cell,""):""});
  if(map.Layout!="rows"&&!NormalizedAdapter.Supported(map.Teachers.Sheet,map.Classes.Sheet))Error("ADAPTER","Workbook","A1","Cặp sheet chưa được xác nhận theo mẫu mỗi dòng một tiết.","Chọn hai sheet danh sách, ánh xạ đầy đủ các cột và xác nhận phạm vi.");
  if(!map.Confirmed)Error("MAPPING_CONFIRM","Workbook","A1","Chưa xác nhận ánh xạ.","Xem hai sheet và các cột rồi xác nhận.");
  if(map.Teachers.Sheet==map.Classes.Sheet)Error("TWO_SOURCES",map.Teachers.Sheet,"A1","Hai nguồn đang trỏ cùng sheet.","Chọn hai sheet độc lập TKB_GV và TKB_HS.");
  bool Id(string s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=64&&Regex.IsMatch(s,"^[A-Za-z0-9][A-Za-z0-9_.:/-]*$");
  if(!map.Scope.CompleteAcknowledged||map.Scope.TeacherIds.Length==0||map.Scope.ClassIds.Length==0||map.Scope.Weeks.Length==0||map.Scope.TeacherIds.Any(x=>!Id(x))||map.Scope.ClassIds.Any(x=>!Id(x))||map.Scope.Weeks.Any(x=>x<1||x>53))Error("SCOPE","Workbook","A1","Chưa có danh sách phạm vi và xác nhận đủ nguồn.","Nhập mã GV, lớp, tuần từ danh mục của trường; xác nhận đủ hai nguồn.");
  List<Row> Rows(SheetMapping mapping){
   var rows=new List<Row>();if(!sheets.TryGetValue(mapping.Sheet,out var sheet)){Error("SHEET",mapping.Sheet,"A1","Thiếu sheet đã chọn.","Cung cấp cả TKB_GV và TKB_HS hoặc xác nhận ánh xạ tên khác.");return rows;}
   foreach(var m in sheet.Merges)Error("MERGED",sheet.Name,m,"Có ô gộp; không tự lan nội dung ô.","Dùng bản sao mỗi dòng một tiết, bỏ gộp và điền giá trị từng dòng.");
   foreach(var cell in sheet.Cells.Where(x=>x.Value.StartsWith('\0')))Error("FORMULA",sheet.Name,cell.Key,"Ô công thức hoặc ô lỗi chưa hỗ trợ.","Giữ tệp gốc; xuất bản sao đã dán giá trị và sửa ô lỗi.");
   var columns=new Dictionary<string,int>();
   foreach(var field in Required.Concat(Optional)){
    if(!mapping.Columns.TryGetValue(field,out var header)||string.IsNullOrWhiteSpace(header)){if(Required.Contains(field))Error("COLUMN",sheet.Name,"A1","Chưa ánh xạ cột "+field,"Chọn cột tương ứng; định dạng ma trận chưa hỗ trợ.");continue;}
    var found=Enumerable.Range(1,32).Where(c=>sheet.Get(1,c)==header).ToArray();if(found.Length!=1){if(Required.Contains(field)||found.Length>1)Error("COLUMN",sheet.Name,"A1","Thiếu hoặc trùng tiêu đề "+header,"Đặt tiêu đề duy nhất ở dòng 1 rồi ánh xạ lại.");}else columns[field]=found[0];
   }
   if(columns.Values.Distinct().Count()!=columns.Count)Error("COLUMN_DUP",sheet.Name,"A1","Nhiều trường dùng chung một cột.","Ánh xạ từng trường vào cột riêng.");
   if(Required.Any(x=>!columns.ContainsKey(x)))return rows;
   int max=sheet.Cells.Keys.Select(x=>int.Parse(Regex.Match(x,"[0-9]+$").Value)).DefaultIfEmpty(1).Max();
   for(int r=2;r<=max;r++){
    string V(string f)=>columns.TryGetValue(f,out int c)?sheet.Get(r,c):"";
    if(columns.Keys.All(f=>V(f)==""))continue;int before=issues.Count;
    foreach(var f in new[]{"LessonKey","TeacherId","ClassId","SubjectId"})if(!Id(V(f)))Error("ID",sheet.Name,Address(r,columns[f]),"Mã "+f+" thiếu hoặc không hợp lệ.","Dùng mã ổn định từ danh mục; không ghép người chỉ theo tên.");
    int Number(string f,int min,int high){if(!int.TryParse(V(f),out int n)||n<min||n>high){Error("NUMBER",sheet.Name,Address(r,columns[f]),f+" ngoài miền hỗ trợ.","Dùng số nguyên trong "+min+"–"+high+".");return 0;}return n;}
    int week=Number("Week",1,53),day=Number("Day",2,7),period=Number("Period",1,5);string session=TKBTinhNguoi.TkbConst.Compact(V("Session")) switch{"sang" or "am"=>"AM","chieu" or "pm"=>"PM",_=>""};
    if(session=="")Error("SESSION",sheet.Name,Address(r,columns["Session"]),"Buổi chưa xác định.","Nhập Sáng/AM hoặc Chiều/PM; tiết 1 của hai buổi khác nhau.");
    if(V("RoomId")!=""&&!Id(V("RoomId")))Error("ROOM_ID",sheet.Name,Address(r,columns.GetValueOrDefault("RoomId",1)),"Mã phòng không hợp lệ.","Ánh xạ đúng mã phòng từ danh mục; không suy đoán phòng.");
    bool locked=V("Locked") is "1" or "true";if(V("Locked") is not("0" or "1" or "true" or "false"))Error("LOCK",sheet.Name,Address(r,columns["Locked"]),"Chưa rõ tiết khóa.","Nhập 1/true nếu khóa, 0/false nếu không khóa; không để trống.");
    if(!map.Scope.TeacherIds.Contains(V("TeacherId"))||!map.Scope.ClassIds.Contains(V("ClassId"))||!map.Scope.Weeks.Contains(week))Error("OUT_OF_SCOPE",sheet.Name,"A"+r,"Tiết nằm ngoài phạm vi đã khai báo.","Bổ sung đúng danh mục phạm vi hoặc sửa nguồn.");
    if(issues.Count==before)rows.Add(new(V("LessonKey"),V("TeacherId"),V("ClassId"),V("SubjectId"),week,day,session,period,V("RoomId"),locked,sheet.Name,"A"+r,V("TeacherName"),V("ClassName"),V("SubjectName")));
   }if(rows.Count==0)Error("EMPTY",sheet.Name,"A2","Không có dòng tiết hợp lệ.","Cung cấp bảng mỗi dòng một tiết có đủ mã và thời điểm.");return rows;
  }
  // Explicit row/cell identity crosswalk. Never infer that equal names identify one person.
  if(map.IdentityDecisions==null)throw new InvalidDataException("Thiếu danh sách quyết định đối chiếu.");
  foreach(var group in map.IdentityDecisions.GroupBy(d=>(d.Sheet,d.Cell))){
   var d=group.First();var mapping=d.Sheet==map.Teachers.Sheet?map.Teachers:d.Sheet==map.Classes.Sheet?map.Classes:null;
   if(group.Count()!=1||!d.Confirmed||!Id(d.TargetId)||mapping==null||!sheets.TryGetValue(d.Sheet,out var sheet)||sheet.Cells.GetValueOrDefault(d.Cell,"")!=d.SourceValue){Error("IDENTITY_DECISION",d.Sheet,d.Cell,"Quyết định đối chiếu chưa xác nhận, trùng hoặc không khớp ô nguồn.","Đối chiếu tệp gốc, chọn một mã đích duy nhất và xác nhận.");continue;}
   var permitted=new[]{"TeacherId","ClassId","SubjectId","LessonKey"}.Where(mapping.Columns.ContainsKey).SelectMany(f=>Enumerable.Range(1,32).Where(col=>sheet.Get(1,col)==mapping.Columns[f]).Select(col=>Address(1,col).TrimEnd('1'))).ToArray();
   if(!Regex.IsMatch(d.Cell,@"^[A-Z]+[2-9][0-9]*$|^[A-Z]+1[0-9]+$")||!permitted.Contains(Regex.Match(d.Cell,"^[A-Z]+").Value)){Error("IDENTITY_COLUMN",d.Sheet,d.Cell,"Chỉ đối chiếu mã GV/lớp/môn/tiết ở dòng dữ liệu.","Chọn đúng ô mã; không dùng ánh xạ để sửa thời gian.");continue;}
   sheet.Cells[d.Cell]=d.TargetId;
  }
  var gv=Rows(map.Teachers);var hs=Rows(map.Classes);
  var catalogTeachers=new List<DataEntity>();
  if(sheets.TryGetValue("DANH_MUC_GV",out var catalogSheet)){
   if(catalogSheet.Get(1,1)!="TeacherId"||catalogSheet.Get(1,2)!="TeacherName")throw new InvalidDataException("Danh mục GV sai cột.");
   for(int r=2;r<=401;r++){string id=catalogSheet.Get(r,1),name=catalogSheet.Get(r,2);if(id==""&&name=="")break;if(!Id(id)||name==""||catalogTeachers.Any(t=>t.Id==id))throw new InvalidDataException("Danh mục GV thiếu/trùng mã hoặc tên.");catalogTeachers.Add(new(id,name));}
  }
  string Tuple(Row r)=>DataJson.Write(new{r.Teacher,r.Class,r.Subject,r.Week,r.Day,r.Session,r.Period,r.Room,r.Locked});
  foreach(var group in gv.Concat(hs).GroupBy(x=>x.Sheet+"|"+x.Key).Where(x=>x.Count()>1))foreach(var r in group)Error("DUPLICATE_LESSON",r.Sheet,r.Cell,"LessonKey trùng trong nguồn.","Mỗi tiết cần mã riêng, kể cả cùng môn/lớp.");
  foreach(var source in new[]{gv,hs}){
   foreach(var group in source.GroupBy(Tuple).Where(x=>x.Count()>1))foreach(var r in group)Error("DUPLICATE_SLOT",r.Sheet,r.Cell,"Trùng tiết và thời điểm.","Xóa dòng nhập lặp sau khi đối chiếu bản gốc.");
   foreach(var group in source.GroupBy(x=>x.Teacher+"|"+x.Week+"|"+x.Day+"|"+x.Session+"|"+x.Period).Where(x=>x.Count()>1))foreach(var r in group)Error("TEACHER_COLLISION",r.Sheet,r.Cell,"Giáo viên có hai tiết cùng thời điểm.","Sửa lịch gốc; không bỏ qua xung đột.");
   foreach(var group in source.GroupBy(x=>x.Class+"|"+x.Week+"|"+x.Day+"|"+x.Session+"|"+x.Period).Where(x=>x.Count()>1))foreach(var r in group)Error("CLASS_COLLISION",r.Sheet,r.Cell,"Lớp có hai tiết cùng thời điểm.","Sửa lịch gốc.");
   // Room capacity belongs to the acknowledged school policy, checked against the full baseline before search.
  }
  var gvByTuple=gv.GroupBy(Tuple).ToDictionary(g=>g.Key,g=>g.ToArray());var hsByTuple=hs.GroupBy(Tuple).ToDictionary(g=>g.Key,g=>g.ToArray());
  foreach(var key in gvByTuple.Keys.Union(hsByTuple.Keys)){var a=gvByTuple.GetValueOrDefault(key,Array.Empty<Row>());var b=hsByTuple.GetValueOrDefault(key,Array.Empty<Row>());if(a.Length!=b.Length)foreach(var r in a.Concat(b))Error("MULTISET",r.Sheet,r.Cell,$"Hai nguồn lệch số tiết: GV={a.Length}, HS={b.Length}.","Đối chiếu giáo viên, lớp, môn, tuần, thứ, buổi, tiết phòng và trạng thái khóa trong cả hai sheet.");}
  var gvTeachers=gv.Select(x=>x.Teacher).ToHashSet();var hsTeachers=hs.Select(x=>x.Teacher).ToHashSet();var gvClasses=gv.Select(x=>x.Class).ToHashSet();var hsClasses=hs.Select(x=>x.Class).ToHashSet();
  foreach(var id in map.Scope.TeacherIds)foreach(var src in new[]{gv,hs})if(!(src==gv?gvTeachers:hsTeachers).Contains(id)&&!catalogTeachers.Any(t=>t.Id==id))Error("MISSING_TEACHER",src==gv?map.Teachers.Sheet:map.Classes.Sheet,"A2","Thiếu GV trong phạm vi: "+id,"Bổ sung đầy đủ lịch hoặc sửa danh mục phạm vi có xác nhận.");
  foreach(var id in map.Scope.ClassIds)foreach(var src in new[]{gv,hs})if(!(src==gv?gvClasses:hsClasses).Contains(id))Error("MISSING_CLASS",src==gv?map.Teachers.Sheet:map.Classes.Sheet,"A2","Thiếu lớp trong phạm vi: "+id,"Bổ sung đủ nguồn lớp liên quan.");
  foreach(var week in map.Scope.Weeks)if(!gv.Any(x=>x.Week==week)||!hs.Any(x=>x.Week==week))Error("MISSING_WEEK","Workbook","A1","Thiếu dữ liệu tuần "+week,"Cung cấp dữ liệu của toàn phạm vi tuần đã chốt.");
  DataEntity[] Entities(Func<Row,string> id,Func<Row,string> name){return gv.Concat(hs).GroupBy(id).OrderBy(x=>x.Key,StringComparer.Ordinal).Select(g=>{var names=g.Select(name).Where(x=>x!="").Distinct().ToArray();if(names.Length>1)foreach(var r in g)Error("NAME_MAPPING",r.Sheet,r.Cell,"Một mã có nhiều tên: "+g.Key,"Xác minh danh mục tên–mã rồi sửa hai nguồn.");return new DataEntity(g.Key,names.FirstOrDefault()??g.Key);}).ToArray();}
  var teachers=Entities(x=>x.Teacher,x=>x.TeacherName);var classes=Entities(x=>x.Class,x=>x.ClassName);var subjects=Entities(x=>x.Subject,x=>x.SubjectName);
  if(catalogTeachers.Count>0){
   foreach(var t in teachers)if(!catalogTeachers.Any(c=>c==t))Error("TEACHER_CATALOG","DANH_MUC_GV","A1","Danh mục GV không khớp tên/mã nguồn tiết.","Đối chiếu mã và danh tính; không tự gộp.");
   teachers=catalogTeachers.OrderBy(t=>t.Id,StringComparer.Ordinal).ToArray();
  }
  var hsByKey=hs.GroupBy(x=>x.Key).ToDictionary(g=>g.Key,g=>g.ToArray());
  var lessons=gv.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(r=>{var other=hsByKey.GetValueOrDefault(r.Key,Array.Empty<Row>()).Where(x=>Tuple(x)==Tuple(r)).ToArray();if(other.Length!=1)Error("LESSON_MATCH",r.Sheet,r.Cell,"Mã tiết không khớp hai nguồn.","Giữ cùng LessonKey cho cùng một tiết trong hai sheet.");return new NormalizedLesson("L-"+DataJson.Hash("lesson-v1|"+r.Key)[..24],r.Key,r.Teacher,r.Class,r.Subject,r.Week,r.Day,r.Session,r.Period,r.Room,r.Locked,r.Sheet+"!"+r.Cell,other.Length==1?other[0].Sheet+"!"+other[0].Cell:"");}).ToArray();
  var data=new NormalizedData("tkb.normalized.v1",DataJson.Hash(bytes),DataJson.Hash(DataJson.Write(map)),"",teachers,classes,subjects,lessons,issues.ToArray(),map.Scope);
  if(sheets.TryGetValue("HOAT_DONG_CO_DINH",out var activitySheet)){
   string[] headers=["ActivityId","Hoạt động","Tuần","Thứ","Buổi","Tiết","Đối tượng","Mã đối tượng","Ô nguồn"];
   if(!headers.Select((h,i)=>activitySheet.Get(1,i+1)==h).All(x=>x))throw new InvalidDataException("Sheet hoạt động không đúng hợp đồng.");
   var activityRows=new List<string[]>();
   for(int row=2;row<=20001;row++){var values=Enumerable.Range(1,9).Select(col=>activitySheet.Get(row,col)).ToArray();if(values.All(string.IsNullOrEmpty))break;activityRows.Add(values);}
   var activities=new List<SourceActivity>();
   foreach(var group in activityRows.GroupBy(r=>r[0])){
    var cls=group.Where(r=>r[6]=="CLASS").ToArray();if(cls.Length==0||group.Any(r=>r[6] is not("CLASS" or "TEACHER"))||cls.Select(r=>r[7]).Distinct().Count()!=cls.Length||group.Select(r=>string.Join('|',r.Take(6))).Distinct().Count()!=1)throw new InvalidDataException("Hoạt động thiếu/trùng đối tượng hoặc thời điểm không nhất quán.");
    var first=cls[0];activities.Add(new(first[0],first[1],int.Parse(first[2]),int.Parse(first[3]),first[4],int.Parse(first[5]),cls.Select(r=>r[7]).ToArray(),cls.Select(r=>r[8]).ToArray()));
   }
   data=data with{Activities=activities.OrderBy(a=>a.ActivityId,StringComparer.Ordinal).ToArray()};
  }
  if(sheets.TryGetValue(SourceRestrictedCell.Sheet,out var domainSheet)){
   if(!SourceRestrictedCell.Columns.Select((v,i)=>domainSheet.Get(1,i+1)==v).All(v=>v))throw new InvalidDataException("Sai tiêu đề bảng miền ô lớp.");
   var domains=new List<SourceRestrictedCell>();var seen=new HashSet<(string,int,int,string,int)>();
   for(int row=2;row<=20001;row++){
    var v=Enumerable.Range(1,7).Select(col=>domainSheet.Get(row,col)).ToArray();if(v.All(string.IsNullOrEmpty))break;
    if(!map.Scope.ClassIds.Contains(v[0])||!int.TryParse(v[1],out int w)||!map.Scope.Weeks.Contains(w)||!int.TryParse(v[2],out int d)||d is <2 or >7||v[3] is not ("AM" or "PM")||!int.TryParse(v[4],out int p)||p is <1 or >5||v[5] is not ("NOT_ALLOWED" or "UNREADABLE")||!seen.Add((v[0],w,d,v[3],p))||lessons.Any(l=>l.ClassId==v[0]&&l.Week==w&&l.Day==d&&l.Session==v[3]&&l.Period==p))throw new InvalidDataException($"Miền ô lớp sai, trùng hoặc có tiết ở dòng {row}.");
    domains.Add(new(v[0],w,d,v[3],p,v[5],v[6]));
   }
   data=data with{RestrictedCells=domains.ToArray()};
  }
  return data with{NormalizedHash=SnapshotHash(data)};
 }
 static string SnapshotHash(NormalizedData data){
  var scope=new{TeacherIds=data.Scope.TeacherIds.Order(StringComparer.Ordinal).ToArray(),ClassIds=data.Scope.ClassIds.Order(StringComparer.Ordinal).ToArray(),Weeks=data.Scope.Weeks.Order().ToArray(),data.Scope.CompleteAcknowledged};
  var lessons=data.Lessons.OrderBy(l=>l.SourceKey,StringComparer.Ordinal).ThenBy(l=>l.LessonId,StringComparer.Ordinal).Select(l=>new{l.LessonId,l.SourceKey,l.TeacherId,l.ClassId,l.SubjectId,l.Week,l.Day,l.Session,l.Period,l.RoomId,l.Locked}).ToArray();
  var hash=DataJson.Hash(DataJson.Write(new{Schema="tkb.normalized.v1",Scope=scope,Teachers=data.Teachers.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray(),Classes=data.Classes.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray(),Subjects=data.Subjects.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray(),Lessons=lessons}));
  return data.BindSourceCells(data.Activities.Length==0?hash:DataJson.Hash(hash+"|source-activities.v1|"+DataJson.Write(data.Activities.OrderBy(a=>a.ActivityId,StringComparer.Ordinal).ToArray())));
 }
}
