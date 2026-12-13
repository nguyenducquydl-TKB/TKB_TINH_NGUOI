using TKBTinhNguoi;
namespace Tkb.Data;
public static class CommandEngine {
 public static (ParsedWorkbook Workbook,AppSettings Settings) Build(NormalizedData data,CommandDraft command,bool resourcesVerified=false){
  command=CommandRules.Validate(command,data,resourcesVerified,resourcesVerified?520:20,resourcesVerified?4096:2000);if(!command.CanConfirm)throw new InvalidDataException("Lệnh chưa đủ điều kiện chạy.");
  // Reuse the verified ID/slot adapter to construct a private baseline, then add typed engine rules.
  var seed=new WishDraft("tkb.wish.v1",data.NormalizedHash,new[]{new WishRequest(data.Lessons.First(l=>command.Scope.Weeks.Contains(l.Week)).TeacherId,"UNAVAILABLE",command.Scope.Weeks,new[]{2},new[]{"AM"},new[]{1},"PREFERENCE",[])},[],"ADAPTER_ONLY");
  var built=NormalizedCoreAdapter.Build(data,seed,resourcesVerified);built.Settings.Constraints.Clear();built.Settings.TargetTeachers.Clear();
  foreach(var originalConstraint in command.Constraints){
   var c=Effective(originalConstraint,command);
   if(c.Type=="MAX_MOVED_LESSONS"){built.Settings.MaxMovedLessons=built.Settings.MaxMovedLessons.HasValue?Math.Min(built.Settings.MaxMovedLessons.Value,c.Limit!.Value):c.Limit;continue;}
   if(c.Type=="KEEP_LESSONS"){foreach(var cell in built.Workbook.State.Classes.Values.SelectMany(cl=>cl.Slots.Values).Where(x=>x!=null&&c.LessonIds.Contains(x.LessonId)))cell.Hard=true;continue;}
   foreach(var teacher in c.TeacherIds){built.Settings.TargetTeachers.Add(teacher);var rule=built.Settings.Constraints.SingleOrDefault(x=>x.Teacher==teacher);if(rule==null){rule=new(){Teacher=teacher,OriginalText="Confirmed structured command v2"};built.Settings.Constraints.Add(rule);}
    if(c.Type is "AVOID_SLOT" or "MUST_FREE" or "ALLOWED_DAYS")foreach(int day in c.Type=="ALLOWED_DAYS"?(command.Calendar?.Days??[]).Except(c.Days.Except(c.ExceptDays)):c.Days.Except(c.ExceptDays))foreach(var session in c.Sessions)foreach(int period in c.Periods){var slot=TkbConst.Slot(session=="AM"?"Sáng":"Chiều","Thứ "+day,period);if(c.Type is "MUST_FREE" or "ALLOWED_DAYS")rule.HardUnavailable.Add(slot);else{rule.SoftAvoid.Add(slot);rule.SoftWeights[slot]=rule.SoftWeights.GetValueOrDefault(slot)+c.Weight!.Value;}}
    if(c.Type is "GROUP_SESSIONS" or "MAX_SESSIONS" or "MAX_DAYS" or "MAX_PER_SESSION" or "MAX_RUN"){var pattern=new PatternRule{MorningBoundary=command.Calendar?.MorningLastPeriod??5,AfternoonBoundary=command.Calendar?.AfternoonFirstPeriod??1,Kind=c.Type=="MAX_DAYS"?"Days":c.Type=="MAX_PER_SESSION"?"PerSession":c.Type=="MAX_RUN"?"Run":c.Type=="MAX_SESSIONS"?"Sessions":c.GroupMetric=="NO_SINGLE_SESSION"?"Single":c.GroupMetric=="NO_LUNCH_BRIDGE"?"Lunch":"GapTotal",Limit=c.Limit??0,Hard=c.Strength=="hard",Weight=c.Weight??10,Text=CommandTypes.Label(c.Type)};pattern.ExemptGapSlots.UnionWith((c.ProtectedBreaks??[]).Select(b=>TkbConst.Slot(b.Session=="AM"?"Sáng":"Chiều","Thứ "+b.Day,b.Period)));pattern.Days.UnionWith(c.Days.Except(c.ExceptDays).Select(x=>"Thứ "+x));pattern.Sessions.UnionWith(c.Sessions.Select(x=>x=="AM"?"Sáng":"Chiều"));rule.Patterns.Add(pattern);}
   }
  }return built;
 }
 public static CommandConstraint Effective(CommandConstraint c,CommandDraft draft)=>c.EffectiveFrom==null?c:c with{Days=c.Days.Where(day=>draft.Calendar!.Dates.Any(d=>draft.Scope.Weeks.Contains(d.Week)&&d.Day==day&&d.Date>=c.EffectiveFrom&&d.Date<=c.EffectiveTo)).ToArray()};
 // Independent wish checks, deliberately not using PatternEvaluator or optimizer validation.
 public static string[] Verify(NormalizedData data,CommandDraft command,SchoolState before,OptimizationResult result){
  var errors=new List<string>(IndependentVerifier.Check(before,result));
  var next=result.FinalState.Classes.Values.SelectMany(c=>c.Slots.Where(x=>x.Value!=null).Select(x=>(Key:x.Key,Cell:x.Value))).ToArray();var original=before.Classes.Values.SelectMany(c=>c.Slots.Where(x=>x.Value!=null).Select(x=>(Key:x.Key,Cell:x.Value))).ToDictionary(x=>x.Cell.LessonId);
  foreach(var originalConstraint in command.Constraints.Where(x=>x.Strength=="hard")){
   var c=Effective(originalConstraint,command);
   var selected=next.Where(x=>c.TeacherIds.Contains(x.Cell.Teacher)).Where(x=>{TkbConst.DecodeSlot(x.Key,out var s,out var d,out var p);return c.Days.Except(c.ExceptDays).Any(n=>d=="Thứ "+n)&&c.Sessions.Contains(s=="Sáng"?"AM":"PM")&&c.Periods.Contains(p);}).ToArray();
   if(c.Type=="ALLOWED_DAYS"&&next.Any(x=>{TkbConst.DecodeSlot(x.Key,out var session,out var day,out var period);return c.TeacherIds.Contains(x.Cell.Teacher)&&!(c.Days.Except(c.ExceptDays).Any(d=>day=="Thứ "+d));}))errors.Add("Có tiết ngoài miền chỉ dạy.");
   if(c.GroupMetric=="NO_LUNCH_BRIDGE")foreach(var teacher in c.TeacherIds)foreach(var day in c.Days.Except(c.ExceptDays))if(next.Any(x=>x.Cell.Teacher==teacher&&x.Key==TkbConst.Slot("Sáng","Thứ "+day,command.Calendar?.MorningLastPeriod??5))&&next.Any(x=>x.Cell.Teacher==teacher&&x.Key==TkbConst.Slot("Chiều","Thứ "+day,command.Calendar?.AfternoonFirstPeriod??1)))errors.Add("Còn tổ hợp nối trưa của "+teacher);
   if(c.Type=="PLACE_LESSON"&&!selected.Any(x=>c.LessonIds.Contains(x.Cell.LessonId)))errors.Add("Tiết chưa đến đúng vị trí đã chốt.");
   if(c.Type=="MUST_FREE"&&selected.Length>0)errors.Add("Còn tiết trong ô bắt buộc rảnh: "+c.ConstraintId);
   if(c.Type=="KEEP_LESSONS"&&c.LessonIds.Any(id=>!next.Any(x=>x.Cell.LessonId==id&&original.TryGetValue(id,out var old)&&old.Key==x.Key)))errors.Add("Tiết giữ nguyên đã bị chuyển.");
   if(c.Type=="MAX_MOVED_LESSONS"&&next.Count(x=>original.TryGetValue(x.Cell.LessonId,out var old)&&old.Key!=x.Key)>c.Limit)errors.Add("Vượt giới hạn mã tiết chuyển.");
   foreach(var teacher in c.TeacherIds){var sessions=selected.Where(x=>x.Cell.Teacher==teacher).GroupBy(x=>string.Join('|',x.Key.Split('|').Take(2))).ToArray();if(c.Type=="MAX_DAYS"&&sessions.Select(g=>g.Key.Split('|')[1]).Distinct().Count()>c.Limit)errors.Add("Vượt số ngày dạy của "+teacher);
    if(c.Type=="MAX_PER_SESSION"&&sessions.Any(g=>g.Count()>c.Limit))errors.Add("Vượt số tiết trong buổi của "+teacher);
    if(c.Type=="MAX_RUN"&&sessions.Any(g=>g.Select(x=>int.Parse(x.Key.Split('|')[2])).Order().Select((p,i)=>p-i).GroupBy(x=>x).Any(run=>run.Count()>c.Limit)))errors.Add("Vượt số tiết liên tiếp của "+teacher);
    if(c.Type=="MAX_SESSIONS"&&sessions.Length>c.Limit)errors.Add("Vượt số buổi đã chốt của "+teacher);if(c.Type=="GROUP_SESSIONS")foreach(var g in sessions){var periods=g.Select(x=>int.Parse(x.Key.Split('|')[2])).Order().ToArray();if((c.GroupMetric=="NO_SINGLE_SESSION"&&periods.Length==1)||(c.GroupMetric=="NO_GAPS"&&Enumerable.Range(periods[0],periods[^1]-periods[0]+1).Any(i=>!periods.Contains(i) && c.ProtectedBreaks?.Contains(new(int.Parse(g.Key.Split('|')[1].Split(' ')[1]),g.Key.StartsWith("Sáng")?"AM":"PM",i))!=true && (command.Calendar==null || command.Calendar.Slots.Contains(new(int.Parse(g.Key.Split('|')[1].Split(' ')[1]),g.Key.StartsWith("Sáng")?"AM":"PM",i))))))errors.Add("Chưa đạt tiêu chí gom buổi của "+teacher);}}
  }return errors.ToArray();
 }
}
