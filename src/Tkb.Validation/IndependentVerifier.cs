using Tkb.Data;
namespace Tkb.Engine;
public sealed record VerificationCoverage(string Dimension,string Status,string Detail);
public sealed record VerifiedMetric(string TeacherId,string Name,int Before,int After,bool Protected);
public sealed record PredicateCheck(Guid RuleId,string TeacherId,string Strength,string Predicate,int Actual,int Target,bool Met);
public sealed record IndependentReport(string VerifierVersion,string StructuralValidity,string RequestSatisfaction,string ColleagueProtection,VerificationCoverage[] Coverage,EngineIssue[] Findings,VerifiedMetric[] Metrics,PredicateCheck[] Predicates,string CandidateHash){
 public bool Acceptable=>StructuralValidity=="PASS"&&(RequestSatisfaction is "PASS" or "SOFT_REMAINING")&&ColleagueProtection=="PASS";
}
// Independent implementation. Never calls SchoolVerifier, Core, solver or cached evaluator.
public static partial class IndependentVerifier {
 public const string Version="tkb.independent.v1.2";
 public static string CandidateHash(IEnumerable<LessonPlacement> rows)=>DataJson.Hash(DataJson.Write(rows.OrderBy(l=>l.LessonId,StringComparer.Ordinal).ToArray()));
 static Slot Time(LessonPlacement l)=>new(l.Day,l.Session,l.Period);
 static bool Moved(LessonPlacement a,LessonPlacement b)=>a.Week!=b.Week||Time(a)!=Time(b);
 static (string,int,int,string,int) Cell(LessonPlacement l)=>(l.ClassId,l.Week,l.Day,l.Session,l.Period);
 public static IndependentReport Check(ValidationContext source,LessonPlacement[] candidate){
  var c=DataJson.Read<ValidationContext>(DataJson.Write(source));var after=DataJson.Read<LessonPlacement[]>(DataJson.Write(candidate));
  var findings=new List<EngineIssue>();var coverage=new List<VerificationCoverage>();var metrics=new List<VerifiedMetric>();var predicates=new List<PredicateCheck>();bool structure=true,hard=true,harm=true;
  void Fail(string code,string id,string message){structure=false;findings.Add(new("IV_"+code,id,"Kiểm định độc lập",message));}
  void Cover(string name,bool checkedValue,bool notRequired=false)=>coverage.Add(new(name,notRequired?"NOT_REQUIRED":checkedValue?"CHECKED":"NOT_CHECKED",notRequired?"Trường xác nhận không áp dụng.":checkedValue?"Tự kiểm từ toàn bộ snapshot trong tuần.":"Thiếu dữ liệu; không chứng nhận chiều này."));
  IndependentReport Result()=>new(Version,structure?"PASS":"FAIL",hard?(predicates.Any(p=>p.Strength=="SOFT"&&!p.Met)?"SOFT_REMAINING":"PASS"):"FAIL",harm?"PASS":"FAIL",coverage.ToArray(),findings.ToArray(),metrics.ToArray(),predicates.ToArray(),CandidateHash(after));
  try{
   var data=c.Snapshot;var s=c.School;int week=c.Command.Draft.Scope.Weeks.Single();
   var before=data.Lessons.Where(l=>l.Week==week).Select(l=>new LessonPlacement(l.LessonId,l.TeacherId,l.ClassId,l.SubjectId,l.Week,l.Day,l.Session,l.Period)).ToArray();
   Cover("Teacher",data.Lessons.All(l=>!string.IsNullOrWhiteSpace(l.TeacherCell)));Cover("Class",data.Lessons.All(l=>!string.IsNullOrWhiteSpace(l.ClassCell)));
   Cover("Room",s.RoomMappingComplete&&data.Lessons.All(l=>s.Rooms.Any(r=>r.ResourceId==l.RoomId)),s.RoomsNotRequired);
   Cover("Equipment",s.ResourceMappingComplete&&data.Lessons.All(l=>s.LessonResources.Any(r=>r.LessonId==l.LessonId)),s.ResourcesNotRequired);Cover("Travel",false,s.TravelNotRequired);
   bool eventsChecked=data.Activities.Length>0&&data.Activities.All(a=>a.SourceCells.Length==a.ClassIds.Length&&s.ActivityParticipants.Count(p=>p.ActivityId==a.ActivityId&&p.Confirmed)==1);
   Cover("SharedEvent",eventsChecked,data.Activities.Length==0&&s.SharedEventsNotRequired);
   if(data.Activities.Length>0&&!eventsChecked)Fail("ACTIVITY_COVERAGE","","Hoạt động nguồn chưa có danh sách tham gia đã xác nhận.");
   if(coverage.Take(2).Any(x=>x.Status=="NOT_CHECKED"))Fail("SOURCE_COVERAGE","","Thiếu dấu vết đối chiếu GV/HS.");
   if(!data.Ready)Fail("SOURCE","","Nguồn chưa đối chiếu đầy đủ.");
   if(data.Lessons.Any(l=>l.RoomId!="")&&(!s.RoomMappingComplete||s.RoomsNotRequired||data.Lessons.Any(l=>l.RoomId==""||!s.Rooms.Any(r=>r.ResourceId==l.RoomId))))Fail("ROOM_DATA","","Thiếu dữ liệu phòng bắt buộc.");
   if((s.Resources.Length>0||s.LessonResources.Length>0)&&(!s.ResourceMappingComplete||s.ResourcesNotRequired||s.LessonResources.Any(l=>!data.Lessons.Any(a=>a.LessonId==l.LessonId)||l.ResourceIds.Any(id=>!s.Resources.Any(r=>r.ResourceId==id)))))Fail("RESOURCE_DATA","","Thiếu dữ liệu tài nguyên bắt buộc.");
   if(before.Length!=after.Length||before.Select(l=>l.LessonId).Distinct().Count()!=before.Length||after.Select(l=>l.LessonId).Distinct().Count()!=after.Length||!before.Select(l=>l.LessonId).ToHashSet().SetEquals(after.Select(l=>l.LessonId))){Fail("INVENTORY","","Sai tập hoặc bội số LessonId.");return Result();}
   var old=before.ToDictionary(l=>l.LessonId);var next=after.ToDictionary(l=>l.LessonId);var sources=data.Lessons.ToDictionary(l=>l.LessonId);
   foreach(var l in after){var a=old[l.LessonId];var src=sources[l.LessonId];if(l with{Day=a.Day,Session=a.Session,Period=a.Period}!=a)Fail("ALLOCATION",l.LessonId,"Đổi phân công hoặc tuần.");
    if((src.Locked||s.LockedLessonIds.Contains(l.LessonId)||s.LockedSubjectIds.Contains(l.SubjectId))&&Moved(a,l))Fail("LOCK",l.LessonId,"Tiết khóa đổi vị trí.");if(!s.AllowCrossSession&&l.Session!=a.Session)Fail("SESSION",l.LessonId,"Chưa cho chuyển buổi.");}
   var groupsBefore=before.GroupBy(l=>(l.Week,l.TeacherId,l.ClassId,l.SubjectId)).ToDictionary(g=>g.Key,g=>g.Count());
   if(after.GroupBy(l=>(l.Week,l.TeacherId,l.ClassId,l.SubjectId)).Any(g=>groupsBefore.GetValueOrDefault(g.Key)!=g.Count()))Fail("TOTALS","","Sai số tiết theo tuần, giáo viên, lớp và môn.");
   var travel=TravelDependencies(c,before,after);
   if(travel.Length>0){structure=false;findings.AddRange(travel);}
   Occupancy(before,"BASELINE");Occupancy(after,"FINAL");
   if(s.PreserveEveryBlank&&!before.Select(Cell).ToHashSet().SetEquals(after.Select(Cell)))Fail("BLANK","","Thay đổi miền ô trống.");
   foreach(var block in s.LessonBlocks){var ls=block.LessonIds.Where(next.ContainsKey).Select(id=>next[id]).ToArray();if(ls.Length==0)continue;if(ls.Length!=block.Length||ls.Where((l,i)=>l.Week!=ls[0].Week||l.Day!=ls[0].Day||l.Session!=ls[0].Session||l.Period!=ls[0].Period+i).Any())Fail("BLOCK",block.BlockId,"Khối thiếu, tách hoặc đảo.");}
   if(s.ProtectAdjacentPairs)foreach(var a in before)foreach(var b in before.Where(b=>b.ClassId==a.ClassId&&b.SubjectId==a.SubjectId&&b.Day==a.Day&&b.Session==a.Session&&b.Period==a.Period+1)){var x=next[a.LessonId];var y=next[b.LessonId];if(x.Day!=y.Day||x.Session!=y.Session||y.Period!=x.Period+1)Fail("PAIR",a.LessonId,"Tách cặp liền kề.");}
   var compiled=c.Command.Compiled??WishCompiler.Compile(c.Command.Draft with{Calendar=c.School.WishCalendar});
   if(compiled.Rules.Any(r=>c.Command.Draft.Constraints.Any(x=>x.ConstraintId==r.SourceConstraintId&&x.ExceptDays.Intersect(r.Predicate.Days).Any())))Fail("EXCEPTION","","Điều kiện tìm còn chứa ngày đã được chốt là ngoại lệ.");
   foreach(var rule in compiled.Rules){var p=rule.Predicate;int actual=Evaluate(p,before,after);bool met=p.Operator switch{"="=>actual==p.Target,"<="=>actual<=p.Target,_=>throw new InvalidDataException()};predicates.Add(new(rule.RuleId,rule.TeacherId,rule.Strength,p.Name,actual,p.Target,met));if(rule.Strength=="HARD"&&!met){hard=false;findings.Add(new("IV_HARD",rule.TeacherId,rule.RuleId.ToString(),"Predicate chưa đạt: "+actual));}}
   foreach(var r in s.StandingWishes.Where(r=>r.Week==week&&r.Strength=="hard"))if(Standing(r,after,s)>0){hard=false;findings.Add(new("IV_STANDING",r.TeacherId,r.Id.ToString(),"HARD của GV liên quan chưa đạt."));}
   // Reconstruct occupied cells independently for every teacher-session.
   var priorSessions = before.ToLookup(l => (l.TeacherId, l.Week, l.Day, l.Session));
   foreach (var group in after.GroupBy(l => (l.TeacherId, l.Week, l.Day, l.Session)))
   {
    var oldSession = Profile(priorSessions[group.Key]);
    var nextSession = Profile(group);
    if (nextSession.Single && !oldSession.Single || nextSession.Gaps > oldSession.Gaps || nextSession.Longest > oldSession.Longest)
     Harm(group.Key.TeacherId, $"Buổi {group.Key.Week}/{group.Key.Day}/{group.Key.Session}");
   }
   var requested=compiled.Rules.Where(r=>r.RuleType is not("KEEP_LESSONS" or "MAX_MOVED_LESSONS")).Select(r=>r.TeacherId).ToHashSet();
   foreach(string t in before.Select(l=>l.TeacherId).Distinct()){
    var a=Measure(before,t,s);var b=Measure(after,t,s);bool colleague=!requested.Contains(t);var limit=s.TeacherLimits.SingleOrDefault(l=>l.TeacherId==t);var soft=s.StandingWishes.Where(r=>r.Week==week&&r.TeacherId==t&&r.Strength=="soft").ToArray();
    a["SoftUnmet"]=soft.Sum(r=>Standing(r,before,s)*(r.Weight??0));b["SoftUnmet"]=soft.Sum(r=>Standing(r,after,s)*(r.Weight??0));a["SoftAvoidViolations"]=soft.Where(r=>r.Type=="AVOID_SLOT").Sum(r=>Standing(r,before,s));b["SoftAvoidViolations"]=soft.Where(r=>r.Type=="AVOID_SLOT").Sum(r=>Standing(r,after,s));
    foreach(var name in a.Keys){bool protect=colleague&&s.HarmMode=="STRICT_NO_HARM"&&new[]{"Gaps","TeachingSessions","SinglePeriodSessions","NoonBridges","SoftUnmet","SoftAvoidViolations","ConsecutiveOverload"}.Contains(name);metrics.Add(new(t,name,a[name],b[name],protect));if(protect&&b[name]>a[name])Harm(t,name);}
    if(b["TeachingSessions"]>a["TeachingSessions"]||b["TeachingDays"]>a["TeachingDays"]||b["SinglePeriodSessions"]>a["SinglePeriodSessions"]||b["Gaps"]-a["Gaps"]>=2||b["LongGapRuns"]>a["LongGapRuns"]||b["NoonBridges"]>a["NoonBridges"]||b["MaxRun"]>=5&&b["MaxRun"]>a["MaxRun"])Harm(t,"Severe");
    foreach(string name in new[]{"Gaps","TeachingSessions","TeachingDays","MaxGapRun","SplitDays","MaxRun","SaturdayLessons","SoftUnmet"}){int? cap=limit?.MetricIncreases?.TryGetValue(name,out int v)==true?v:colleague?s.NonTargetMetricIncreases.GetValueOrDefault(name):null;if(cap.HasValue&&b[name]-a[name]>cap)Harm(t,name);}
    foreach(var (name,cap) in new (string,int?)[]{("Score",limit?.MaxScoreIncrease??(colleague?s.NonTargetMaxScoreIncrease:null)),("NoonBridges",limit?.MaxLunchIncrease??(colleague?s.NonTargetMaxLunchIncrease:null)),("SinglePeriodSessions",limit?.MaxSingleIncrease??(colleague?s.NonTargetMaxSingleIncrease:null)),("LongGapRuns",limit?.MaxLongGapIncrease??(colleague?s.NonTargetMaxLongGapIncrease:null))})if(cap.HasValue&&b[name]-a[name]>cap)Harm(t,name);
   }
   void Harm(string t,string metric){harm=false;findings.Add(new("IV_NO_HARM",t,metric,"Chỉ số tăng vượt hợp đồng."));}
   void Occupancy(LessonPlacement[] rows,string phase){
    foreach(var activity in data.Activities){
     var participants=s.ActivityParticipants.FirstOrDefault(p=>p.ActivityId==activity.ActivityId);
     if(rows.Any(l=>l.Week==activity.Week&&l.Day==activity.Day&&l.Session==activity.Session&&l.Period==activity.Period&&(activity.ClassIds.Contains(l.ClassId)||(participants?.TeacherIds.Contains(l.TeacherId)??false))))Fail("ACTIVITY_COLLISION",activity.ActivityId,phase);
    }
    foreach(var l in rows)if(data.SourceBlocks(l.ClassId,l.Week,l.Day,l.Session,l.Period)||!s.AllowedSlots.Contains(Time(l))||(s.ClassDomains.SingleOrDefault(d=>d.ClassId==l.ClassId) is {} domain&&!domain.Allowed.Contains(Time(l)))||s.Bans.Any(b=>b.Slot==Time(l)&&(b.EntityType=="SCHOOL"||b.EntityType=="CLASS"&&b.EntityId==l.ClassId||b.EntityType=="TEACHER"&&b.EntityId==l.TeacherId)))Fail("DOMAIN",l.LessonId,phase);
    foreach(var group in rows.GroupBy(l=>(l.Week,l.Day,l.Session,l.Period))){var arr=group.ToArray();if(arr.GroupBy(l=>l.TeacherId).Any(g=>g.Count()>1))Fail("TEACHER_COLLISION","",phase);if(arr.GroupBy(l=>l.ClassId).Any(g=>g.Count()>1))Fail("CLASS_COLLISION","",phase);
     foreach(var r in s.Rooms){var ls=arr.Where(l=>sources[l.LessonId].RoomId==r.ResourceId).ToArray();if(ls.Length>r.Capacity||ls.Any(l=>!r.Allowed.Contains(Time(l))))Fail("ROOM","",phase);}
     foreach(var r in s.Resources){var ls=arr.Where(l=>s.LessonResources.Any(m=>m.LessonId==l.LessonId&&m.ResourceIds.Contains(r.ResourceId))).ToArray();if(ls.Length>r.Capacity||ls.Any(l=>!r.Allowed.Contains(Time(l))))Fail("RESOURCE","",phase);}}
    if(s.MaxSubjectPerClassSession is int cap&&rows.GroupBy(l=>(l.Week,l.ClassId,l.SubjectId,l.Day,l.Session)).Any(g=>g.Count()>cap))Fail("SUBJECT_LIMIT","",phase);
    foreach(var t in s.TeacherLimits){var ls=rows.Where(l=>l.TeacherId==t.TeacherId).ToArray();if(t.MaxLessonsPerDay is int max&&ls.GroupBy(l=>(l.Week,l.Day)).Any(g=>g.Count()>max)||t.MaxConsecutive is int run&&Measure(ls,t.TeacherId,s)["MaxRun"]>run)Fail("TEACHER_LIMIT",t.TeacherId,phase);}
   }
  }catch(Exception ex)when(ex is InvalidOperationException or ArgumentException or InvalidDataException or KeyNotFoundException or NullReferenceException or OverflowException){Fail("MALFORMED","","Cấu trúc/ngữ nghĩa chưa hỗ trợ.");hard=false;harm=false;}
  return Result();
 }
 static (bool Single, int Gaps, int Longest) Profile(IEnumerable<LessonPlacement> lessons)
 {
  var occupied = lessons.Select(l => l.Period).ToHashSet();
  if (occupied.Count < 2) return (occupied.Count == 1, 0, 0);
  int missing = 0, run = 0, longest = 0;
  int last = occupied.Max();
  for (int period = occupied.Min(); period < last; period++)
  {
   if (occupied.Contains(period)) run = 0;
   else { missing++; longest = Math.Max(longest, ++run); }
  }
  return (false, missing, longest);
 }
 public static int Evaluate(MeasurablePredicate p,LessonPlacement[] before,LessonPlacement[] after){
  var teacher=after.Where(l=>p.Weeks.Contains(l.Week)&&(p.TeacherId=="ALL"||l.TeacherId==p.TeacherId)).ToArray();var rows=teacher.Where(l=>p.Days.Contains(l.Day)&&p.Sessions.Contains(l.Session)&&p.Periods.Contains(l.Period)).ToArray();
  return p.Name switch{
   "CountMisplacedSelectedLessons"=>p.LessonIds.Count(id=>!before.Any(b=>b.LessonId==id && rows.Any(l=>l.LessonId==id && l.ClassId==b.ClassId && l.SubjectId==b.SubjectId && l.TeacherId==b.TeacherId))),
   "CountTeachingDays"=>rows.Select(l=>(l.Week,l.Day)).Distinct().Count(),
   "MaxLessonsInSession"=>rows.GroupBy(l=>(l.Week,l.Day,l.Session)).Select(g=>g.Count()).DefaultIfEmpty().Max(),
   "MaxConsecutiveLessons"=>rows.GroupBy(l=>(l.Week,l.Day,l.Session)).SelectMany(g=>g.Select(l=>Enumerable.Range(l.Period,6-l.Period).TakeWhile(p=>g.Any(x=>x.Period==p)).Count())).DefaultIfEmpty().Max(),
   "CountLessons"=>rows.Length,"CountLessonsOutsideAllowedDays"=>teacher.Count(l=>!p.Days.Contains(l.Day)),"CountTeachingSessions"=>rows.Select(l=>(l.Week,l.Day,l.Session)).Distinct().Count(),
   "CountMovedLessonsAllTeachers"=>after.Count(l=>before.Any(a=>a.LessonId==l.LessonId&&Moved(a,l))),"CountMovedSelectedLessons"=>before.Count(a=>a.TeacherId==p.TeacherId&&p.LessonIds.Contains(a.LessonId)&&!after.Any(l=>a.LessonId==l.LessonId&&!Moved(a,l))),
   "CountInternalGaps"=>rows.GroupBy(l=>(l.Week,l.Day,l.Session)).Sum(g=>Enumerable.Range(g.Min(l=>l.Period),g.Max(l=>l.Period)-g.Min(l=>l.Period)+1).Count(i=>!g.Any(l=>l.Period==i) && (p.ActiveSlots.Length==0||p.ActiveSlots.Contains(new(g.Key.Day,g.Key.Session,i))) && p.ProtectedBreaks?.Contains(new(g.Key.Day,g.Key.Session,i))!=true)),"CountSingleLessonSessions"=>rows.GroupBy(l=>(l.Week,l.Day,l.Session)).Count(g=>g.Count()==1),"CountLunchConjunctions"=>rows.GroupBy(l=>(l.Week,l.Day)).Count(g=>p.Conjunction.Length==2&&p.Conjunction.All(slot=>g.Any(l=>l.Session==slot.Session&&l.Period==slot.Period))),_=>throw new InvalidDataException("Predicate chưa hỗ trợ.")};
 }
 static int Standing(SchoolWish r,LessonPlacement[] rows,SchoolConfiguration s){var a=rows.Where(l=>l.Week==r.Week&&l.TeacherId==r.TeacherId&&r.Days.Contains(l.Day)&&!r.ExceptDays.Contains(l.Day)&&r.Sessions.Contains(l.Session)&&r.Periods.Contains(l.Period)).ToArray();
  if(r.Type is "MUST_FREE" or "AVOID_SLOT")return a.Length;if(r.Type=="MAX_SESSIONS")return Math.Max(0,a.Select(l=>(l.Day,l.Session)).Distinct().Count()-r.Limit!.Value);
  if(r.Type=="GROUP_SESSIONS")return r.GroupMetric switch{"NO_SINGLE_SESSION"=>a.GroupBy(l=>(l.Day,l.Session)).Count(g=>g.Count()==1),"NO_GAPS"=>a.GroupBy(l=>(l.Day,l.Session)).Sum(g=>g.Max(l=>l.Period)-g.Min(l=>l.Period)+1-g.Count()),"NO_LUNCH_BRIDGE"=>a.GroupBy(l=>l.Day).Count(g=>g.Any(l=>l.Session=="AM"&&l.Period==s.MorningLastPeriod)&&g.Any(l=>l.Session=="PM"&&l.Period==s.AfternoonFirstPeriod)),_=>throw new InvalidDataException()};throw new InvalidDataException();
 }
 public static Dictionary<string,int> Measure(LessonPlacement[] rows,string teacher,SchoolConfiguration s){var a=rows.Where(l=>l.TeacherId==teacher).ToArray();int gaps=0,single=0,maxRun=0,maxGap=0,longGaps=0;
  foreach(var group in a.GroupBy(l=>(l.Week,l.Day,l.Session))){var occupied=group.Select(l=>l.Period).ToHashSet();int run=0,gapRun=0;if(occupied.Count==1)single++;for(int p=occupied.Min();p<=occupied.Max();p++){if(occupied.Contains(p)){run++;maxRun=Math.Max(run,maxRun);if(gapRun>=2)longGaps++;maxGap=Math.Max(maxGap,gapRun);gapRun=0;}else{gaps++;gapRun++;run=0;}}}
  var days=a.GroupBy(l=>(l.Week,l.Day)).ToArray();int noon=days.Count(g=>g.Any(l=>l.Session=="AM"&&l.Period==s.MorningLastPeriod)&&g.Any(l=>l.Session=="PM"&&l.Period==s.AfternoonFirstPeriod));int split=days.Count(g=>g.Select(l=>l.Session).Distinct().Count()>1),sat=a.Count(l=>l.Day==7);
  return new(){{"Gaps",gaps},{"TeachingSessions",a.Select(l=>(l.Week,l.Day,l.Session)).Distinct().Count()},{"TeachingDays",days.Length},{"SinglePeriodSessions",single},{"NoonBridges",noon},{"LongGapRuns",longGaps},{"MaxGapRun",maxGap},{"MaxRun",maxRun},{"ConsecutiveOverload",Math.Max(0,maxRun-4)},{"SplitDays",split},{"SaturdayLessons",sat},{"Score",checked(gaps*s.WeightGap+single*s.WeightSingle+noon*s.WeightLunch+split*s.WeightSplit+sat*s.WeightSaturday+Math.Max(0,maxRun-4)*s.WeightLongRun)}};
 }
 public static bool MatchesEvaluation(IndependentReport independent,TeacherImpact[] claimed){
  foreach(var p in claimed){int Value(PersonMetrics x,string n)=>n switch{"Gaps"=>x.Gaps,"TeachingSessions"=>x.TeachingSessions,"TeachingDays"=>x.TeachingDays,"SinglePeriodSessions"=>x.SingleSessions,"NoonBridges"=>x.LunchBridges,"LongGapRuns"=>x.LongGapRuns,"MaxGapRun"=>x.MaxGapRun,"MaxRun"=>x.MaxRun,"ConsecutiveOverload"=>Math.Max(0,x.MaxRun-4),"SplitDays"=>x.SplitDays,"SaturdayLessons"=>x.SaturdayLessons,"Score"=>x.Score,_=>throw new InvalidDataException()};
   var rows=independent.Metrics.Where(m=>m.TeacherId==p.TeacherId).ToArray();if(rows.Length==0)return false;foreach(var m in rows){int b=m.Name=="SoftUnmet"?p.SoftBefore:m.Name=="SoftAvoidViolations"?p.SoftAvoidBefore:Value(p.Before,m.Name),a=m.Name=="SoftUnmet"?p.SoftAfter:m.Name=="SoftAvoidViolations"?p.SoftAvoidAfter:Value(p.After,m.Name);if(b!=m.Before||a!=m.After)return false;}}
  return independent.Metrics.Select(m=>m.TeacherId).Distinct().ToHashSet().SetEquals(claimed.Select(p=>p.TeacherId));
 }
}
