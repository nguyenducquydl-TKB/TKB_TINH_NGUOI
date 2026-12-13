#nullable enable
using TKBTinhNguoi;
namespace Tkb.Data;

// Exact, bounded STKB block layout already parsed by the local desktop adapter.
// Unassigned source cells remain activities, never fabricated teacher lessons.
public static class MatrixTimetableImport
{
 public const string Version="tkb.stkb-blocks.v3";
 public static bool Supports(string teacherSheet,string classSheet)=>teacherSheet=="TKBGiaovien"&&classSheet=="TKBLop";
 public static bool Selected(ImportMapping map)=>(map.Layout==Version || map.Layout=="tkb.stkb-blocks.v2")||(map.Layout==null&&Supports(map.Teachers.Sheet,map.Classes.Sheet));
 static string Id(string prefix,string value)=>prefix+DataJson.Hash(value.Normalize(System.Text.NormalizationForm.FormC))[..20];
 public static NormalizedData Preview(byte[] bytes,string teacherSheet="TKBGiaovien",string classSheet="TKBLop")=>Read(bytes,new(new(teacherSheet,new()),new(classSheet,new()),new([],[],[1],false),false){Layout=Version});
 public static NormalizedData Read(byte[] bytes,ImportMapping map)=>Read(bytes,map,out _,out _);
 internal static NormalizedData Read(byte[] bytes,ImportMapping map,out DayConflict[] conflicts,out Dictionary<string,string> header){
  var issues=new List<DataIssue>();void Error(string code,string cell,string message)=>issues.Add(new(code,"Workbook",cell,message,"Đối chiếu hai nguồn hoặc điều chỉnh phạm vi trước khi tìm."));
  if(map.Teachers.Sheet==map.Classes.Sheet || (map.Layout!=Version&&map.Layout!="tkb.stkb-blocks.v2"&&!Supports(map.Teachers.Sheet,map.Classes.Sheet)))throw new InvalidDataException("Chọn hai sheet ma trận độc lập cho giáo viên và lớp.");
  if(!map.Confirmed)Error("MAPPING","A1","Chưa xác nhận hai nguồn ma trận.");
  if(map.Scope.Weeks.Length!=1||map.Scope.Weeks[0] is <1 or >53)Error("WEEK","A1","Ma trận mẫu tuần cần đúng một tuần từ 1 đến 53 do người dùng chọn.");
  var settings=new AppSettings();settings.HardSubjects.Clear();settings.SpecialRoomSubjects.Clear();
  using var stream=new MemoryStream(bytes);var parsed=WorkbookImport.ReadXlsx(stream,"source.xlsx",settings,map.Teachers.Sheet,map.Classes.Sheet);
  header=parsed.Header;
  var notes=new List<string>();
  conflicts=SchoolDayReview.Reconcile(parsed,map.DayDecisions,DataJson.Hash(bytes),issues,notes);
  foreach(var issue in parsed.Issues)issues.Add(new("MATRIX_RECONCILIATION",issue.Sheet??"Workbook",issue.Cell??"A1",issue.Message,"Đối chiếu ô nguồn trên hai bảng và sửa bản sao của tệp."){Value=issue.SourceValue??""});
  var teachers=parsed.State.TeacherNames.Order(StringComparer.Ordinal).Select(n=>new DataEntity(Id("GV-",n),n)).ToArray();
  var classes=parsed.State.Classes.Keys.Order(StringComparer.Ordinal).Select(n=>new DataEntity(Id("LOP-",n),n)).ToArray();
  var teacherMap=teachers.ToDictionary(t=>t.Name,t=>t.Id,StringComparer.Ordinal);var classMap=classes.ToDictionary(t=>t.Name,t=>t.Id,StringComparer.Ordinal);
  var cells=parsed.State.Classes.Values.SelectMany(c=>c.Slots.Where(k=>k.Value!=null).Select(k=>(Class:c.Name,Slot:k.Key,Value:k.Value))).ToArray();
  var subjects=cells.Where(c=>!string.IsNullOrWhiteSpace(c.Value.Teacher)).Select(c=>c.Value.Subject).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(n=>new DataEntity(Id("MON-",n),n)).ToArray();
  var subjectMap=subjects.ToDictionary(x=>x.Name,x=>x.Id,StringComparer.Ordinal);int week=map.Scope.Weeks.FirstOrDefault();
  var lessons=new List<NormalizedLesson>();var events=new List<(string Label,int Day,string Session,int Period,string Class,string Cell)>();
  foreach(var c in cells){TkbConst.DecodeSlot(c.Slot,out string session,out string day,out int period);int d=int.Parse(day.Replace("Thứ ",""));string s=session=="Sáng"?"AM":"PM";
   if(string.IsNullOrWhiteSpace(c.Value.Teacher)){events.Add((c.Value.Subject,d,s,period,classMap[c.Class],c.Value.OriginalClassCellRef??""));continue;}
   if(!teacherMap.TryGetValue(c.Value.Teacher,out string? teacher)){Error("TEACHER_IDENTITY",c.Value.OriginalTeacherCellRef??"","Giáo viên không khớp danh mục nguồn.");continue;}
   string key="STKB-"+DataJson.Hash(c.Value.OriginalTeacherCellRef+"|"+c.Value.OriginalClassCellRef)[..24];
   lessons.Add(new("L-"+DataJson.Hash("lesson-v1|"+key)[..24],key,teacher,classMap[c.Class],subjectMap[c.Value.Subject],week,d,s,period,"",c.Value.Hard,c.Value.OriginalTeacherCellRef??"",c.Value.OriginalClassCellRef??""));
  }
  var activities=events.GroupBy(e=>(e.Label,e.Day,e.Session,e.Period)).Select(g=>{var rows=g.OrderBy(x=>x.Class,StringComparer.Ordinal).ToArray();return new SourceActivity(Id("ACT-",string.Join("|",rows.Select(x=>x.Cell))),g.Key.Label,week,g.Key.Day,g.Key.Session,g.Key.Period,rows.Select(x=>x.Class).ToArray(),rows.Select(x=>x.Cell).ToArray());}).OrderBy(a=>a.ActivityId,StringComparer.Ordinal).ToArray();
  if(!map.Scope.TeacherIds.ToHashSet().SetEquals(teachers.Select(t=>t.Id))||!map.Scope.ClassIds.ToHashSet().SetEquals(classes.Select(t=>t.Id)))Error("SCOPE_COVERAGE","A1","Danh mục xác nhận khác GV/lớp thực đọc; không cắt mất nguồn.");
  var restricted=new List<SourceRestrictedCell>();
  foreach(var cl in classes)foreach(int day in Enumerable.Range(2,6))foreach(var session in new[]{"AM","PM"})foreach(int period in Enumerable.Range(1,5)){
   string key=cl.Name+"|"+TkbConst.Slot(session=="AM"?"Sáng":"Chiều","Thứ "+day,period);
   if(!parsed.ClassSlotRefs.TryGetValue(key,out var address))restricted.Add(new(cl.Id,week,day,session,period,"UNREADABLE",""));
   else if(parsed.ClosedClassSlots.Contains(key))restricted.Add(new(cl.Id,week,day,session,period,"NOT_ALLOWED",address));
  }
  var data=new NormalizedData("tkb.normalized.v1",DataJson.Hash(bytes),DataJson.Hash(DataJson.Write(map)+Version),"",teachers,classes,subjects,lessons.OrderBy(l=>l.SourceKey,StringComparer.Ordinal).ToArray(),issues.ToArray(),map.Scope){RestrictedCells=restricted.Count==0?null:restricted.ToArray(),Activities=activities,ImportNotes=notes.ToArray(),AcademicYear=header.GetValueOrDefault("namhoc",""),Semester=header.GetValueOrDefault("hocky","")};
  return data with{NormalizedHash=SnapshotHash(data)};
 }
 // Same wire hash as SnapshotIntegrity, without a reverse dependency on Validation.
 static string SnapshotHash(NormalizedData data){
  var scope=new{TeacherIds=data.Scope.TeacherIds.Order(StringComparer.Ordinal).ToArray(),ClassIds=data.Scope.ClassIds.Order(StringComparer.Ordinal).ToArray(),Weeks=data.Scope.Weeks.Order().ToArray(),data.Scope.CompleteAcknowledged};
  var lessons=data.Lessons.OrderBy(l=>l.SourceKey,StringComparer.Ordinal).ThenBy(l=>l.LessonId,StringComparer.Ordinal).Select(l=>new{l.LessonId,l.SourceKey,l.TeacherId,l.ClassId,l.SubjectId,l.Week,l.Day,l.Session,l.Period,l.RoomId,l.Locked}).ToArray();
  var hash=DataJson.Hash(DataJson.Write(new{Schema="tkb.normalized.v1",Scope=scope,Teachers=data.Teachers.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray(),Classes=data.Classes.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray(),Subjects=data.Subjects.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray(),Lessons=lessons}));
  return data.BindSourceCells(data.Activities.Length==0?hash:DataJson.Hash(hash+"|source-activities.v1|"+DataJson.Write(data.Activities.OrderBy(a=>a.ActivityId,StringComparer.Ordinal).ToArray())));
 }
}
