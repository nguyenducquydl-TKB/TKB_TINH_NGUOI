using Tkb.Data;
using Tkb.Engine;
namespace Tkb.Web.Security;
public static class CanonicalPackage {
 // The same row adapter reads this operational package. It is not an official timetable export.
 public static byte[] Write(Guid tenant,Guid dataset,NormalizedData data){
  string[] fields=NormalizedExcel.Required.Concat(NormalizedExcel.Optional).ToArray();
  var rows=new List<ReportCell[]>{fields.Select(ReportCell.Text).ToArray()};
  foreach(var l in data.Lessons){var values=new Dictionary<string,string>{{"LessonKey",l.SourceKey},{"TeacherId",l.TeacherId},{"ClassId",l.ClassId},{"SubjectId",l.SubjectId},{"Week",l.Week.ToString()},{"Day",l.Day.ToString()},{"Session",l.Session},{"Period",l.Period.ToString()},{"Locked",l.Locked?"1":"0"},{"TeacherName",data.Teachers.Single(t=>t.Id==l.TeacherId).Name},{"ClassName",data.Classes.Single(t=>t.Id==l.ClassId).Name},{"SubjectName",data.Subjects.Single(t=>t.Id==l.SubjectId).Name},{"RoomId",l.RoomId}};rows.Add(fields.Select(f=>ReportCell.Text(values[f])).ToArray());}
  var sheets=new List<ReportSheet>{new("TKB_GV",rows.ToArray()),new("TKB_HS",rows.ToArray())};
  if(data.Activities.Length>0){var activities=new List<ReportCell[]>{WorkbookColumns.Activities.Select(ReportCell.Text).ToArray()};foreach(var a in data.Activities)foreach(var p in a.ClassIds.Select((id,i)=>(id,i)))activities.Add(new object?[]{a.ActivityId,a.Label,a.Week,a.Day,a.Session,a.Period,"CLASS",p.id,a.SourceCells[p.i]}.Select(ReportCell.Text).ToArray());sheets.Add(new(WorkbookColumns.ActivitySheet,activities.ToArray()));}
  if(data.Activities.Length>0)sheets.Add(new(WorkbookColumns.TeacherCatalogSheet,new[]{new[]{ReportCell.Text("TeacherId"),ReportCell.Text("TeacherName")}}.Concat(data.Teachers.Select(t=>new[]{ReportCell.Text(t.Id),ReportCell.Text(t.Name)})).ToArray()));
  if(data.RestrictedCells is {Length:>0} cells){
   var domains=new List<ReportCell[]>{SourceRestrictedCell.Columns.Select(ReportCell.Text).ToArray()};
   domains.AddRange(cells.Select(c=>c.Values().Select(ReportCell.Text).ToArray()));
   sheets.Add(new(SourceRestrictedCell.Sheet,domains.ToArray()));
  }
  var result=WorkflowWorkbook.Write(new("tkb.canonical-package.v1",Guid.NewGuid(),tenant,dataset,"DATA_PACKAGE",sheets.ToArray()));
  var read=NormalizedExcel.Read(result,NormalizedExcel.Default(data.Scope)with{Confirmed=true});if(!read.Ready||read.NormalizedHash!=data.NormalizedHash)throw new InvalidDataException("Gói dữ liệu không qua đối chiếu đọc lại.");return result;
 }
}
