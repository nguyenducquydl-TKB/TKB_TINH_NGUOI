#nullable enable
namespace Tkb.Data;
public sealed record DatasetVersion(Guid DatasetId,long Revision,string NormalizedHash);
public sealed record CommandScope(int[] Weeks,string Impact)
{
 public int[] ExcludedWeeks {get;init;}=[];
}
public sealed record CommandQuestion(string Code,Guid? ConstraintId,string Message);
public sealed record CommandConstraint(Guid ConstraintId,string Type,string[] TeacherIds,string[] LessonIds,int[] Days,string[] Sessions,int[] Periods,int[] ExceptDays,string Strength,int? Weight,int? Limit,string GroupMetric,string EvidenceQuote,int EvidenceStart) {
 public DateOnly? EffectiveFrom {get;init;}
 public DateOnly? EffectiveTo {get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public CalendarSlot[]? ProtectedBreaks {get;init;}
 public string Origin {get;init;}="EXPLICIT";
};
public sealed record CommandDraft(Guid CommandId,Guid TenantId,string SourceText,DatasetVersion DatasetVersion,CommandScope Scope,string[] TeacherIds,CommandConstraint[] Constraints,CommandQuestion[] UnresolvedQuestions,string SchemaVersion,string Mode,Guid? ParentCommandId) {
 public WishCalendar? Calendar {get;init;}
 public WishSuggestion[] Suggestions {get;init;}=[];
 public string DecisionContractVersion {get;init;}=WishDecisionContract.Version;
 public string DecisionStatus {get;init;}="LOCAL";
 public string DecisionSourceHash {get;init;}="";
 public string DecisionHash {get;init;}="";
 public bool CanConfirm=>Constraints.Length>0&&UnresolvedQuestions.Length==0;
}
public sealed record ConfirmedCommand(Guid ConfirmedCommandId,CommandDraft Draft,Guid ConfirmedBy,DateTimeOffset ConfirmedAt,string ContentHash) {public CompiledWish? Compiled {get;init;}};
public sealed record CommandSubmission(Guid DatasetId,Guid? ParentCommandId,string SourceText,CommandScope Scope,CommandConstraint[] Constraints,string[]? ReviewedQuestionCodes=null);
public static class CommandTypes {
 public static string[] All=>new[]{"AVOID_SLOT","MUST_FREE","GROUP_SESSIONS","PLACE_LESSON","MAX_SESSIONS","MAX_DAYS","MAX_PER_SESSION","MAX_RUN","KEEP_LESSONS","MAX_MOVED_LESSONS","ALLOWED_DAYS"};
 public static string Label(string type)=>type switch{"ALLOWED_DAYS"=>"Chỉ dạy trong các ngày cho phép","AVOID_SLOT"=>"Tránh khung giờ","MUST_FREE"=>"Bắt buộc rảnh","GROUP_SESSIONS"=>"Gom buổi","PLACE_LESSON"=>"Dời tiết đến giờ đã chọn","MAX_DAYS"=>"Giới hạn số ngày dạy","MAX_PER_SESSION"=>"Giới hạn số tiết mỗi buổi","MAX_RUN"=>"Giới hạn số tiết liên tiếp","MAX_SESSIONS"=>"Giới hạn số buổi","KEEP_LESSONS"=>"Giữ nguyên tiết","MAX_MOVED_LESSONS"=>"Giới hạn số tiết chuyển",_=>"Ngoài khả năng"};
 public static string Describe(CommandConstraint c,CommandScope scope,NormalizedData? data=null,WishCalendar? calendar=null){
  string who=string.Join(", ",c.TeacherIds.Select(id=>data?.Teachers.FirstOrDefault(t=>t.Id==id) is {} t?(data.Teachers.Count(x=>x.Name==t.Name)>1?$"{t.Name} ({id})":t.Name):id)),week=string.Join(", ",scope.Weeks)+(scope.ExcludedWeeks.Length>0?$" (trừ tuần {string.Join(", ",scope.ExcludedWeeks)})":""),days=string.Join(", ",c.Days.Except(c.ExceptDays).Select(d=>"thứ "+d)),sessions=string.Join(" và ",c.Sessions.Select(s=>s=="AM"?"sáng":"chiều")),periods=string.Join(", ",c.Periods);
  string level=c.Strength=="hard"?"bắt buộc":c.Strength=="soft"?$"ưu tiên (nhóm {c.Weight}; số lớn được giải quyết trước, không bù bằng nhóm thấp hơn)":"chưa xác định bắt buộc hay ưu tiên";
  string timing=$"trong tuần {week}, các ngày {days}, buổi {sessions}";
  var lessons=string.Join(", ",c.LessonIds.Select(id=>{
    var l=data?.Lessons.FirstOrDefault(x=>x.LessonId==id);if(l==null)return id;
    return $"{data!.Subjects.FirstOrDefault(x=>x.Id==l.SubjectId)?.Name} lớp {data.Classes.FirstOrDefault(x=>x.Id==l.ClassId)?.Name} · tiết {l.Period} {(l.Session=="AM"?"sáng":"chiều")} thứ {l.Day}";
  }));
  var lunch=calendar==null?"không đồng thời có tiết cuối sáng VÀ tiết đầu chiều cùng ngày":$"không đồng thời có tiết {calendar.MorningLastPeriod} sáng VÀ tiết {calendar.AfternoonFirstPeriod} chiều cùng ngày";
  string request=c.Type switch{
   "ALLOWED_DAYS"=>$"{who}: {level} chỉ dạy {timing}; các ngày còn lại của lịch trường không được dạy",
   "AVOID_SLOT"=>$"{who}: {level} tránh tiết {periods} {timing}",
   "MUST_FREE"=>$"{who}: {level} rảnh tiết {periods} {timing}, ở tất cả các lớp",
   "GROUP_SESSIONS"=>$"{who}: {level} sắp xếp để {(c.GroupMetric=="NO_SINGLE_SESSION"?"không có buổi chỉ một tiết":c.GroupMetric=="NO_LUNCH_BRIDGE"?lunch:c.GroupMetric=="NO_GAPS"?"không có khoảng trống giữa các tiết trong buổi":"làm rõ tiêu chí gom buổi")} {timing}",
   "PLACE_LESSON"=>$"{who}: {level} dời đúng tiết {lessons} đến tiết {periods} {timing}",
   "MAX_DAYS"=>$"{who}: {level} tối đa {c.Limit} ngày dạy {timing}",
   "MAX_PER_SESSION"=>$"{who}: {level} tối đa {c.Limit} tiết mỗi buổi {timing}",
   "MAX_RUN"=>$"{who}: {level} tối đa {c.Limit} tiết liên tiếp mỗi buổi {timing}",
   "MAX_SESSIONS"=>$"{who}: {level} không quá {c.Limit?.ToString()??"[chưa rõ]"} buổi dạy {timing}",
   "KEEP_LESSONS"=>$"{who}: {level} giữ nguyên vị trí tiết {lessons} trong tuần {week}",
   "MAX_MOVED_LESSONS"=>$"Toàn bộ phương án tuần {week}: {level} không quá {c.Limit?.ToString()??"[chưa rõ]"} mã tiết đổi vị trí cuối so với lịch gốc, mỗi mã tính một lần",
   _=>"Yêu cầu ngoài khả năng của engine"
  };
  return request+(c.ProtectedBreaks is { Length: >0 } rests ? ". Giữ khoảng nghỉ "+string.Join(", ",rests.Select(s=>$"thứ {s.Day} {(s.Session=="AM"?"sáng":"chiều")} tiết {s.Period}")) : "")+(c.EffectiveFrom is DateOnly from?$". Hiệu lực từ {from:dd/MM/yyyy} đến {c.EffectiveTo:dd/MM/yyyy}":"")+". Đánh giá tác động lên tất cả giáo viên liên quan.";
 }
}
