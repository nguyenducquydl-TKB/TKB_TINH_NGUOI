using Tkb.Data;
namespace Tkb.Engine;
public sealed record ConstraintProvenance(string Id,string Kind,string Statement,string[] LessonIds,string[] SourceCells,string SourceHash,long RuleVersion,long CalendarVersion);
public sealed record SearchDiagnostic(string Status,string Message,string ProofKind,bool MinimalConflictProven,SearchScope? Scope,double Seconds,ConstraintProvenance[] Constraints,string[] NextSteps){ public string[] RequestFacts {get;init;}=[]; }
public static class SearchDiagnostics {
 public static string Status(string termination,bool valid,bool proof=false)=>termination switch {
  "STALE"=>"STALE_BASELINE","INPUT_BLOCKED"=>"DATA_INCOMPLETE","UNCONFIRMED"=>"INTENT_UNRESOLVED","MODEL_INVALID" or "ERROR"=>"MODEL_INVALID",
  _ when valid=>"VALID_SOLUTION","TIMEOUT"=>"TIME_BUDGET_EXHAUSTED",_ when proof=>"INFEASIBLE_IN_SCOPE",
  "STOPPED"=>"CANCELLED","NODE_LIMIT" or "MEMORY_LIMIT"=>"RESOURCE_BUDGET_EXHAUSTED",_=>"SEARCH_INCOMPLETE"};
 public static SearchDiagnostic Build(EngineInput input,EngineResult result){
  var data=input.Snapshot;var school=input.School;var draft=input.Command.Draft;
  var rules=input.Command.Compiled?.Rules??WishCompiler.Compile(draft).Rules;
  var provenance=new List<ConstraintProvenance>();
  void Add(string id,string kind,string statement,IEnumerable<NormalizedLesson> lessons){var ls=lessons.ToArray();provenance.Add(new(id,kind,statement,ls.Select(l=>l.LessonId).Order().ToArray(),ls.SelectMany(l=>new[]{l.TeacherCell,l.ClassCell}).Distinct().Order().ToArray(),data.SourceHash,school.Version,school.WishCalendar.Version));}
  foreach(var r in rules)Add(r.RuleId.ToString(),"CONFIRMED_"+r.Strength,WishCompiler.Describe(r),data.Lessons.Where(l=>r.Predicate.Weeks.Contains(l.Week)&&(r.TeacherId=="ALL"||r.TeacherId==l.TeacherId)));
  foreach(var r in school.StandingWishes)Add(r.Id.ToString(),"STANDING_"+r.Strength,$"{r.TeacherId}: {r.Type}; tuần {r.Week}; {r.Strength}",data.Lessons.Where(l=>l.Week==r.Week&&l.TeacherId==r.TeacherId));
  Add("SCHOOL:"+school.Hash,"IMMUTABLE_RULESET","Miền học, tài nguyên, khối, phân bố môn và bảo vệ đồng nghiệp theo cấu hình đã chốt.",data.Lessons.Where(l=>draft.Scope.Weeks.Contains(l.Week)));
  Add("LOCKED","FIXED_LOCKS","Tiết khóa giữ nguyên.",data.Lessons.Where(l=>draft.Scope.Weeks.Contains(l.Week)&&SchoolVerifier.Locked(l,school)));
  var scope=result.Evidence?.Scope;
  if(scope!=null){Add("BOUNDARY","FIXED_OCCUPANCY","Phần ngoài vùng tìm vẫn chiếm dụng tài nguyên.",data.Lessons.Where(l=>draft.Scope.Weeks.Contains(l.Week)&&!scope.VariableLessonIds.Contains(l.LessonId)));Add("K","SCOPE_LIMIT","Số LessonId đổi vị trí cuối ≤ "+scope.K,[]);}
  bool proof=result.InfeasibilityProven&&result.Evidence!.Proofs.Last().FeasibleWithinScope==false;
  var status=Status(result.Termination,result.Alternatives.Any(a=>a.Validation?.Valid==true)||result.BaselineFeasible,proof);
  var message=status switch{"VALID_SOLUTION"=>"Có lịch đạt các điều kiện cứng đã kiểm định; xem riêng mục tiêu mềm còn lại.","INFEASIBLE_IN_SCOPE"=>"Đã vét hết mô hình trong vùng và K ghi dưới đây. Toàn bộ ràng buộc liệt kê là tập đủ gây vô nghiệm trong phạm vi này; chưa thu gọn tập xung đột.","TIME_BUDGET_EXHAUSTED"=>"Hết thời gian, chưa tìm thấy phương án hợp lệ. Chưa có chứng minh vô nghiệm.",_=>"Lượt tìm chưa xác nhận được phương án; không kết luận toàn trường vô nghiệm."};
  var facts=new List<string>();
  if(result.Alternatives.Length==0 && result.Outcome!="NO_CHANGE_NEEDED"){
   var original=SchoolVerifier.Original(data,draft.Scope.Weeks.Single());
   foreach(var c in draft.Constraints.Where(c=>c.Type=="PLACE_LESSON" && c.LessonIds.Length==1)){
    var lesson=original.Single(l=>l.LessonId==c.LessonIds[0]);
    if(!school.AllowCrossSession && !c.Sessions.Contains(lesson.Session))facts.Add("Giờ đến thuộc buổi khác. Quy tắc của trường đang giữ tiết trong cùng buổi sáng hoặc chiều.");
    var at=original.Where(l=>l.ClassId==lesson.ClassId && c.Days.Contains(l.Day) && c.Sessions.Contains(l.Session) && c.Periods.Contains(l.Period)).ToArray();
    if(at.Length==0 && school.PreserveEveryBlank)facts.Add("Giờ đến là ô trống của lớp. Quy tắc của trường đang giữ nguyên các ô trống.");
   }
   int blocked=SchoolVerifier.Requirements(draft,original,original).Where(c=>c.Type is "MUST_FREE" or "AVOID_SLOT").Sum(c=>c.After);
   if(blocked>0)facts.Add($"Tổng số lượt tiết đang vướng các yêu cầu rảnh hoặc tránh giờ là {blocked}.");
   if(school.ProtectAdjacentPairs)facts.Add("Các tiết liền nhau cùng môn của một lớp được di chuyển cùng nhau.");
   if(scope!=null)facts.Add($"Lần xét cuối cho phép đổi tối đa {scope.K} tiết trong vùng gồm {scope.VariableLessons} tiết.");
  }
  return new(status,message,proof?"EXHAUSTIVE_FULL_MODEL":"NO_CONFLICT_PROOF",false,scope,result.ElapsedSeconds,provenance.ToArray(),status=="VALID_SOLUTION"?[]:["Xem giới hạn K, vùng biến và các tiết cố định.","Tăng ngân sách hoặc mở vùng trong giới hạn được cấp trước khi xem xét thay yêu cầu.","Nếu thay HARD: người có quyền phải tạo revision mới, chốt lại và kiểm định lại."]){RequestFacts=facts.Distinct().ToArray()};
 }
}
// These are proposals only: they cannot be passed as a confirmed command or applied.
public sealed record ContractDelta(Guid RuleId,string TeacherId,string Metric,int BeforeTarget,int ProposedTarget,string Strength);
public sealed record AlternativeContract(string Status,string OriginalHash,ContractDelta[] Changes,string[] RequiredConfirmations,string[] UnfulfilledGoals) {
 public static AlternativeContract Propose(ConfirmedCommand original,ContractDelta[] changes,string[] authorities,string[] remaining){
  if(changes.Length==0||authorities.Length==0)throw new ArgumentException("Cần delta và người có thẩm quyền xác nhận.");
  foreach(var c in changes){var rule=original.Compiled?.Rules.SingleOrDefault(r=>r.RuleId==c.RuleId)??throw new InvalidDataException("Rule không thuộc hợp đồng.");if(rule.TeacherId!=c.TeacherId||rule.Predicate.Target!=c.BeforeTarget||rule.Strength!=c.Strength||rule.Predicate.Name!=c.Metric)throw new InvalidDataException("Delta không khớp bản chốt.");}
  return new("PROPOSED_NOT_ACCEPTED",original.ContentHash,changes,authorities,remaining);
 }
}
