using TKBTinhNguoi;
namespace Tkb.Data;
public static class NormalizedCoreAdapter {
 public static (ParsedWorkbook Workbook,AppSettings Settings) Build(NormalizedData data,WishDraft draft,bool resourcesVerified=false){
  draft=VietnameseWishes.Validate(draft,data);if(!data.Ready||!draft.CanConfirm)throw new InvalidDataException("Dữ liệu/lệnh chưa đủ điều kiện.");
  var weeks=draft.Requests.SelectMany(x=>x.Weeks).Distinct().ToArray();if(weeks.Length!=1)throw new InvalidDataException("Bản dữ liệu lưu được nhiều tuần; lượt tìm hiện hỗ trợ một tuần. Chốt riêng từng tuần.");
  var lessons=data.Lessons.Where(x=>x.Week==weeks[0]).ToArray();if(!resourcesVerified&&lessons.Any(x=>x.RoomId!=""))throw new InvalidDataException("Tìm với phòng phải qua cấu hình và kiểm định tài nguyên của Tkb.Engine.");
  var book=new ParsedWorkbook{State=new SchoolState(),SourcePath="immutable:"+data.SourceHash};
  foreach(var id in lessons.Select(x=>x.ClassId).Distinct()){
   var cl=new SchoolClass{Name=id};foreach(var day in Enumerable.Range(2,6))foreach(var session in new[]{"AM","PM"})foreach(int period in Enumerable.Range(1,5))cl.Slots[TkbConst.Slot(session=="AM"?"Sáng":"Chiều","Thứ "+day,period)]=null;book.State.Classes[id]=cl;
  }
  foreach(var l in lessons){string key=TkbConst.Slot(l.Session=="AM"?"Sáng":"Chiều","Thứ "+l.Day,l.Period);book.State.Classes[l.ClassId].Slots[key]=new(){LessonId=l.LessonId,ClassName=l.ClassId,Subject=l.SubjectId,Teacher=l.TeacherId,Hard=l.Locked,OriginalKey=key,OriginalClassCellRef=l.ClassCell,OriginalTeacherCellRef=l.TeacherCell};book.State.TeacherNames.Add(l.TeacherId);}
  book.ClassCount=book.State.Classes.Count;book.TeacherCount=book.State.TeacherNames.Count;
  foreach(var teacher in data.Teachers)book.State.TeacherNames.Add(teacher.Id);
  var settings=new AppSettings{SearchSeconds=30,SearchNodeLimit=12000};
  foreach(var r in draft.Requests){if(!book.State.TeacherNames.Contains(r.TeacherId))throw new InvalidDataException("Giáo viên không có dữ liệu trong tuần đã chốt.");var con=new TeacherConstraint{Teacher=r.TeacherId,OriginalText="Structured command v1"};foreach(int day in r.Days.Except(r.ExceptDays))foreach(var session in r.Sessions)foreach(int period in r.Periods){var key=TkbConst.Slot(session=="AM"?"Sáng":"Chiều","Thứ "+day,period);if(r.Priority=="HARD")con.HardUnavailable.Add(key);else con.SoftAvoid.Add(key);}con.Recognized.Add($"{r.TeacherId}: {r.Priority}, tuần {weeks[0]}, {con.HardUnavailable.Count+con.SoftAvoid.Count} ô");
   var existing=settings.Constraints.SingleOrDefault(x=>x.Teacher==r.TeacherId);if(existing==null)settings.Constraints.Add(con);else{existing.HardUnavailable.UnionWith(con.HardUnavailable);existing.SoftAvoid.UnionWith(con.SoftAvoid);existing.Recognized.AddRange(con.Recognized);}settings.TargetTeachers.Add(r.TeacherId);
  }return(book,settings);
 }
}
