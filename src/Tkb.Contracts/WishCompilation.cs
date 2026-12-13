using System.Text.Json.Serialization;
namespace Tkb.Data;

public sealed record CalendarDay(int Week,int Day,DateOnly Date);
public sealed record CalendarSlot(int Day,string Session,int Period);
public sealed record WishCalendar(string SchoolYearId,long Version,CalendarSlot[] Slots,CalendarDay[] Dates,int MorningLastPeriod=5,int AfternoonFirstPeriod=1) {
 public int[] Days=>Slots.Select(s=>s.Day).Distinct().Order().ToArray();
}
public sealed record WishSuggestion(string TeacherId,string Origin,string Status,string Message);
public sealed record MeasurablePredicate(string Name,string TeacherId,int[] Weeks,int[] Days,string[] Sessions,int[] Periods,string Operator,int Target) {[JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public CalendarSlot[]? ProtectedBreaks {get;init;} public string[] LessonIds {get;init;}=[];public CalendarSlot[] ActiveSlots {get;init;}=[];public CalendarSlot[] Conjunction {get;init;}=[];}
public sealed record CompiledRule(Guid RuleId,string TeacherId,string RuleType,string Strength,CommandScope Scope,DateOnly? EffectiveFrom,DateOnly? EffectiveTo,int? Priority,string SourceQuote,string Origin,string Status,long RuleVersion,MeasurablePredicate Predicate){public Guid SourceConstraintId {get;init;}}
public sealed record CompiledWish(string Schema,long Revision,string BaselineHash,string SchoolYearId,long CalendarVersion,string RuleVersion,CompiledRule[] Rules,string JsonHash);

public static class WishCompiler {
 public const string Version="tkb.compiler.v2";
  public static CompiledWish Compile(CommandDraft draft){
  if(!draft.CanConfirm)throw new InvalidDataException("Chưa thể biên dịch: còn câu hỏi hoặc thiếu ràng buộc.");
  if(draft.Scope.ExcludedWeeks.Length>0)throw new InvalidDataException("Ngoại lệ tuần chưa được chốt thành một lượt tìm riêng.");
  var rules=new List<CompiledRule>();
  foreach(var c in draft.Constraints)foreach(var teacher in c.Type=="MAX_MOVED_LESSONS"?new[]{"ALL"}:c.TeacherIds){
   string predicate=c.Type switch{"AVOID_SLOT" or "MUST_FREE"=>"CountLessons","ALLOWED_DAYS"=>"CountLessonsOutsideAllowedDays","PLACE_LESSON"=>"CountMisplacedSelectedLessons","MAX_DAYS"=>"CountTeachingDays","MAX_PER_SESSION"=>"MaxLessonsInSession","MAX_RUN"=>"MaxConsecutiveLessons","MAX_SESSIONS"=>"CountTeachingSessions","MAX_MOVED_LESSONS"=>"CountMovedLessonsAllTeachers","KEEP_LESSONS"=>"CountMovedSelectedLessons","GROUP_SESSIONS"=>c.GroupMetric switch{"NO_GAPS"=>"CountInternalGaps","NO_SINGLE_SESSION"=>"CountSingleLessonSessions","NO_LUNCH_BRIDGE"=>"CountLunchConjunctions",_=>throw new InvalidDataException("Tiêu chí chưa có predicate.")},_=>throw new InvalidDataException("Loại chưa có predicate.")};
   var days=c.Days.Except(c.ExceptDays).Order().ToArray();
   if(c.EffectiveFrom!=null){if(draft.Calendar==null)throw new InvalidDataException("Thiếu lịch ngày.");days=days.Where(day=>draft.Calendar.Dates.Any(d=>draft.Scope.Weeks.Contains(d.Week)&&d.Day==day&&d.Date>=c.EffectiveFrom&&d.Date<=c.EffectiveTo)).ToArray();}
   rules.Add(new(new Guid(Convert.FromHexString(DataJson.Hash(c.ConstraintId.ToString("D")+"|"+teacher)[..32])),teacher,c.Type,c.Strength.ToUpperInvariant(),draft.Scope,c.EffectiveFrom,c.EffectiveTo,c.Weight,c.EvidenceQuote,c.Origin,"CONFIRMED",draft.DatasetVersion.Revision,new(predicate,teacher,draft.Scope.Weeks,days,c.Sessions.Order().ToArray(),c.Periods.Order().ToArray(),c.Type is "MAX_SESSIONS" or "MAX_MOVED_LESSONS" or "MAX_DAYS" or "MAX_PER_SESSION" or "MAX_RUN"?"<=":"=",c.Limit??0){ProtectedBreaks=c.ProtectedBreaks,LessonIds=c.LessonIds.Order().ToArray(),ActiveSlots=draft.Calendar?.Slots.Where(s=>days.Contains(s.Day)&&c.Sessions.Contains(s.Session)&&c.Periods.Contains(s.Period)).OrderBy(s=>s.Day).ThenBy(s=>s.Session).ThenBy(s=>s.Period).ToArray()??[],Conjunction=c.GroupMetric=="NO_LUNCH_BRIDGE"?[new(0,"AM",draft.Calendar?.MorningLastPeriod??5),new(0,"PM",draft.Calendar?.AfternoonFirstPeriod??1)]:[]}){SourceConstraintId=c.ConstraintId});
  }
  var result=new CompiledWish("tkb.compiled-wish.v1",draft.DatasetVersion.Revision,draft.DatasetVersion.NormalizedHash,draft.Calendar?.SchoolYearId??"",draft.Calendar?.Version??0,Version,rules.OrderBy(r=>r.RuleId).ThenBy(r=>r.TeacherId,StringComparer.Ordinal).ToArray(),"");
  return result with{JsonHash=DataJson.Hash(DataJson.Write(result))};
 }
 public static string Describe(CompiledRule r)=>$"{r.TeacherId}: {r.Predicate.Name} = {r.Predicate.Target} (phép so sánh {r.Predicate.Operator}); tuần {string.Join(',',r.Predicate.Weeks)}{(r.Scope.ExcludedWeeks.Length>0?$" (trừ {string.Join(',',r.Scope.ExcludedWeeks)})":"")}, thứ {string.Join(',',r.Predicate.Days)}, buổi {string.Join(',',r.Predicate.Sessions)}, tiết {string.Join(',',r.Predicate.Periods)}; {r.Strength}"+(r.EffectiveFrom is DateOnly from?$"; từ {from:dd/MM/yyyy} đến {r.EffectiveTo:dd/MM/yyyy}":"");
}
