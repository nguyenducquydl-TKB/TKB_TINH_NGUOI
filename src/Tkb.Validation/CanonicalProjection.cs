using Tkb.Data;
namespace Tkb.Engine;
public static class CanonicalProjection {
 public static CanonicalTimetable Build(Guid tenant,Guid dataset,Guid batch,NormalizedData data,SchoolConfiguration school,string adapterVersion=NormalizedAdapter.Version){
  var issues=data.Issues.Concat(SchoolVerifier.Configuration(data,school,tenant).Select(e=>new DataIssue(e.Code,"Cấu hình",e.Location,e.Message,"Xác nhận cấu hình trường trước khi commit lịch chuẩn."))).ToList();
  foreach(var b in school.LessonBlocks){
   var ls=b.LessonIds.Select(id=>data.Lessons.SingleOrDefault(l=>l.LessonId==id)).ToArray();
   if(b.Length<2||b.Length!=b.LessonIds.Length||ls.Any(l=>l==null)||ls.Any(l=>l!.Session!=b.Session)||ls.Where(l=>l!=null).Select(l=>(l!.TeacherId,l.ClassId,l.SubjectId,l.Week,l.Day)).Distinct().Count()!=1||!ls.Where(l=>l!=null).Select(l=>l!.Period).SequenceEqual(Enumerable.Range(ls.FirstOrDefault()?.Period??1,b.Length)))issues.Add(new("BLOCK","Cấu hình",b.BlockId,"Khối tiết thiếu thành viên, sai thứ tự/độ dài/buổi hoặc khác GV/lớp/môn/ngày.","Khai báo các LessonId theo thứ tự liên tiếp trong cùng buổi."));
  }
  if(school.LessonBlocks.SelectMany(b=>b.LessonIds).GroupBy(x=>x).Any(g=>g.Count()>1))issues.Add(new("BLOCK_DUP","Cấu hình","Blocks","Một tiết thuộc nhiều khối.","Chọn duy nhất một khối cho mỗi tiết."));
  SourceCellRef Ref(string cell){int p=cell.LastIndexOf('!');return new(data.SourceHash,p<0?"":cell[..p],p<0?cell:cell[(p+1)..]);}
  var lessons=data.Lessons.OrderBy(l=>l.LessonId,StringComparer.Ordinal).Select(l=>new CanonicalLesson(l.LessonId,l.TeacherId,l.ClassId,l.SubjectId,l.Week,new(l.Day,l.Session,l.Period),l.Locked?"SOURCE_LOCK":school.LockedLessonIds.Contains(l.LessonId)?"CONFIGURED_LESSON_LOCK":school.LockedSubjectIds.Contains(l.SubjectId)?"CONFIGURED_SUBJECT_LOCK":null,school.LessonBlocks.OrderBy(b=>b.BlockId,StringComparer.Ordinal).FirstOrDefault(b=>b.LessonIds.Contains(l.LessonId))?.BlockId,(l.RoomId==""?Array.Empty<string>():[l.RoomId]).Concat(school.LessonResources.Where(x=>x.LessonId==l.LessonId).SelectMany(x=>x.ResourceIds).Order(StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),Ref(l.TeacherCell),Ref(l.ClassCell))).ToArray();
  var cells=new List<CanonicalCell>();
  foreach(var cl in data.Classes.OrderBy(x=>x.Id,StringComparer.Ordinal))foreach(int week in data.Scope.Weeks.Order())foreach(int day in Enumerable.Range(2,6))foreach(string session in new[]{"AM","PM"})foreach(int period in Enumerable.Range(1,5)){
   var slot=new Slot(day,session,period);var l=data.Lessons.FirstOrDefault(l=>l.ClassId==cl.Id&&l.Week==week&&l.Day==day&&l.Session==session&&l.Period==period);
   bool allowed=school.AllowedSlots.Contains(slot)&&(school.ClassDomains.FirstOrDefault(d=>d.ClassId==cl.Id)?.Allowed.Contains(slot)??true)&&!school.Bans.Any(b=>b.Slot==slot&&(b.EntityType=="SCHOOL"||b.EntityType=="CLASS"&&b.EntityId==cl.Id));
   var activity=data.Activities.FirstOrDefault(a=>a.Week==week&&a.ClassIds.Contains(cl.Id)&&a.Day==day&&a.Session==session&&a.Period==period);
   var restriction=data.RestrictedCells?.FirstOrDefault(c=>c.ClassId==cl.Id&&c.Week==week&&c.Day==day&&c.Session==session&&c.Period==period);
   cells.Add(new(cl.Id,week,new(day,session,period),activity!=null?"ACTIVITY":l!=null?(SchoolVerifier.Locked(l,school)?"LOCKED":"OCCUPIED"):restriction?.State??(issues.Count>0?"UNREADABLE":!allowed?"NOT_ALLOWED":school.PreserveEveryBlank?"PROTECTED_BLANK":"EMPTY"),l?.LessonId){ActivityId=activity?.ActivityId});
  }
  var result=new CanonicalTimetable(tenant,school.AcademicYear,school.Version,dataset,batch,data.SourceHash,adapterVersion,school.RoomMappingComplete&&school.ResourceMappingComplete?"TeacherClassRoomResource":"TeacherClassOnly",lessons,school.LessonBlocks.OrderBy(b=>b.BlockId,StringComparer.Ordinal).ToArray(),cells.ToArray(),issues.ToArray(),"");
  result=result with{Activities=data.Activities.OrderBy(a=>a.ActivityId,StringComparer.Ordinal).ToArray()};return result with{Hash=DataJson.Hash(DataJson.Write(result))};
 }
}
