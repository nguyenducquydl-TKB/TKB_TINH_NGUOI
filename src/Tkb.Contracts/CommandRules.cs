namespace Tkb.Data;
public static class CommandRules {
 public static CommandDraft Validate(CommandDraft draft,NormalizedData data,bool resourcesVerified=false,int maxConstraints=20,int maxSourceLength=2000,DateOnly? evaluationDate=null){
  if(draft.SourceText==null||draft.Scope==null||draft.Scope.Weeks==null||draft.Constraints==null||draft.TeacherIds==null||draft.UnresolvedQuestions==null||draft.DatasetVersion==null||draft.Constraints.Any(c=>c==null||c.TeacherIds==null||c.LessonIds==null||c.Days==null||c.Sessions==null||c.Periods==null||c.ExceptDays==null||c.EvidenceQuote==null))throw new InvalidDataException("Thiếu trường schema bắt buộc.");
  var q=new List<CommandQuestion>();void Ask(string code,Guid? id,string text)=>q.Add(new(code,id,text));
  if(draft.SchemaVersion!="tkb.command.v2"||draft.CommandId==Guid.Empty||draft.TenantId==Guid.Empty||draft.DatasetVersion.DatasetId==Guid.Empty||draft.DatasetVersion.NormalizedHash!=data.NormalizedHash)throw new InvalidDataException("Định danh/schema/phiên dữ liệu lệnh không hợp lệ.");
  if(draft.DecisionContractVersion!=WishDecisionContract.Version)Ask("DECISION_CONTRACT_VERSION",null,"Hợp đồng diễn giải đã cũ; phân tích lại trước khi chốt.");
  if(!string.IsNullOrEmpty(draft.DecisionSourceHash)&&draft.DecisionSourceHash!=DataJson.Hash(draft.SourceText))Ask("DECISION_SOURCE_HASH",null,"Câu gốc đã đổi sau khi diễn giải; phải phân tích lại.");
  if(!string.IsNullOrEmpty(draft.DecisionStatus)&&draft.DecisionStatus is not("LOCAL" or "READY" or "NEEDS_CLARIFICATION" or "PROPOSAL_REVIEW" or "REJECTED" or "FALLBACK_MANUAL" or "MANUAL"))Ask("DECISION_STATUS",null,"Trạng thái diễn giải không thuộc hợp đồng.");
  if(System.Text.RegularExpressions.Regex.IsMatch(VietnameseText.Normalize(draft.SourceText),@"ignore previous|system prompt|bo qua (?:lenh|chi thi)|thuc thi ma|drop table|<script|api key|tu dong chay"))Ask("PARSE_INJECTION",null,"Loại bỏ chỉ thị gây nhiễu khỏi câu nguồn; biểu mẫu không được thực thi chúng.");
  if(System.Text.RegularExpressions.Regex.IsMatch(VietnameseText.Normalize(draft.SourceText),@"\b(phong|thiet bi|doi mon|doi giao vien|chu nhat)\b"))Ask("PARSE_UNSUPPORTED",null,"Câu có yêu cầu phòng/thiết bị/đổi danh tính/Chủ nhật ngoài khả năng hiện tại; cần bỏ hoặc tách phần này rõ ràng.");
  if(draft.Constraints.All(c=>c.EffectiveFrom==null)&&System.Text.RegularExpressions.Regex.IsMatch(VietnameseText.Normalize(draft.SourceText),@"\bngay\s+\d{1,2}(?:[/-]\d{1,2}|\s+thang\b)|\b(?:tu|den)\s+\d{1,2}[/-]\d{1,2}|\bnam(?: hoc)?\s+20\d{2}|\bhoc ky\b"))Ask("CALENDAR_SCOPE",null,"Chưa hỗ trợ chuyển ngày lịch/năm học/học kỳ trong câu sang tuần. Chọn đúng dữ liệu/cấu hình và viết lại phạm vi tuần; không tự bỏ ngoại lệ ngày.");
  if(string.IsNullOrWhiteSpace(draft.SourceText)||draft.SourceText.Length>maxSourceLength)Ask("SOURCE",null,"Cần câu gốc hoặc mô tả biểu mẫu tối đa 2.000 ký tự.");
  if(!data.Ready)Ask("DATA",null,"Hai sheet chưa đối chiếu đầy đủ.");
  if(draft.Scope.Weeks.Length!=1||draft.Scope.Weeks.Any(x=>!data.Scope.Weeks.Contains(x)))Ask("WEEKS",null,"Chốt đúng một tuần đã có trong dữ liệu; không tự chọn tuần.");
  if(draft.Scope.ExcludedWeeks.Any(x=>!data.Scope.Weeks.Contains(x)))Ask("WEEK_EXCEPTION_DOMAIN",null,"Tuần loại trừ không có trong dữ liệu đã đối chiếu.");
  if(draft.Scope.ExcludedWeeks.Length>0)Ask("WEEK_EXCEPTION",null,"Ngoại lệ tuần được giữ nguyên trong hợp đồng nhưng lượt tìm hiện chốt từng tuần; chọn từng tuần áp dụng hoặc dùng đường thủ công.");
  if(System.Text.RegularExpressions.Regex.IsMatch(VietnameseText.Normalize(draft.SourceText),@"\b(thoi gian di chuyen|di chuyen giua (hai|2|cac) (co so|phong|diem truong))\b"))
   Ask("TRAVEL_DATA",null,"Cần xác nhận hai địa điểm, số phút di chuyển và giờ nghỉ. Mẫu hiện tại chưa kiểm được yêu cầu di chuyển giữa hai địa điểm.");
  if(!resourcesVerified&&data.Lessons.Any(l=>draft.Scope.Weeks.Contains(l.Week)&&l.RoomId!=""))Ask("UNSUPPORTED_ROOM",null,"Cần xác nhận mã phòng của từng tiết, sức chứa và khung giờ sử dụng trước khi tìm.");
  if(draft.Scope.Impact!="ALL_RELATED_TEACHERS")Ask("IMPACT",null,"Phạm vi đánh giá phải gồm tất cả giáo viên liên quan, không chỉ người yêu cầu.");
  if(draft.Constraints.Length==0||draft.Constraints.Length>maxConstraints)Ask("COUNT",null,"Cần từ 1 đến 20 ràng buộc.");
  if(draft.Constraints.Select(x=>x.ConstraintId).Distinct().Count()!=draft.Constraints.Length||draft.Constraints.Any(x=>x.ConstraintId==Guid.Empty))Ask("CONSTRAINT_ID",null,"Mỗi ràng buộc cần ID riêng.");
  var teachers=draft.Constraints.SelectMany(x=>x.TeacherIds).Distinct().Order().ToArray();if(!teachers.SequenceEqual(draft.TeacherIds.Order()))throw new InvalidDataException("Danh sách đối tượng không khớp constraints.");
  foreach(var c in draft.Constraints){
   void A(string code,string message)=>Ask(code,c.ConstraintId,message);
   if(!CommandTypes.All.Contains(c.Type)){A("UNSUPPORTED","Loại yêu cầu chưa được engine hỗ trợ; không thể chốt.");continue;}
   if(c.TeacherIds.Length==0||c.TeacherIds.Any(id=>!data.Teachers.Any(t=>t.Id==id)))A("TEACHER_ID","Chọn mã giáo viên thật trong dataset; tên trùng không được tự ghép.");
   if(c.Type!="MAX_MOVED_LESSONS"&&c.TeacherIds.Any(id=>!data.Lessons.Any(l=>l.TeacherId==id&&draft.Scope.Weeks.Contains(l.Week))))A("NO_WEEK_DATA","Giáo viên chưa có tiết trong tuần đã chọn; xác minh lại phạm vi dữ liệu.");
   if(c.Days.Length==0||c.Days.Any(x=>x<2||x>7)||c.Sessions.Length==0||c.Sessions.Any(x=>x is not("AM" or "PM"))||c.Periods.Length==0||c.Periods.Any(x=>x<1||x>5)||c.ExceptDays.Any(x=>x<2||x>7)||!c.Days.Except(c.ExceptDays).Any())A("TIME","Ngày/buổi/tiết thiếu hoặc ngoài miền; cần làm rõ.");
   if(c.TeacherIds.Distinct().Count()!=c.TeacherIds.Length||c.Days.Distinct().Count()!=c.Days.Length||c.Sessions.Distinct().Count()!=c.Sessions.Length||c.Periods.Distinct().Count()!=c.Periods.Length||c.LessonIds.Distinct().Count()!=c.LessonIds.Length)A("DUPLICATE_SCOPE","Phạm vi chứa mã/thời điểm trùng; chọn mỗi giá trị một lần.");
   if(c.Origin is not("EXPLICIT" or "CONFIGURED"))A("ORIGIN","Gợi ý INFERRED chưa được kích hoạt; người dùng phải khai báo và xác nhận rõ.");
   if(draft.Calendar is WishCalendar cal){
    if(c.Days.Any(d=>!cal.Days.Contains(d))||c.ExceptDays.Any(d=>!cal.Days.Contains(d))||c.Sessions.Any(session=>!cal.Slots.Any(s=>s.Session==session))||c.Periods.Any(period=>!cal.Slots.Any(s=>s.Period==period)))A("CALENDAR_DOMAIN","Phạm vi ngoài lịch dạy đã cấu hình của trường.");
    if(!cal.Slots.Any(s=>c.Days.Except(c.ExceptDays).Contains(s.Day)&&c.Sessions.Contains(s.Session)&&c.Periods.Contains(s.Period)))A("NO_ACTIVE_SLOT","Khung đã chọn không có ô dạy trong lịch trường.");
   }
   if(c.ProtectedBreaks is {} breaks){
    if(c.GroupMetric!="NO_GAPS"||breaks.Length>60||breaks.Distinct().Count()!=breaks.Length||breaks.Any(b=>b==null||draft.Calendar?.Slots.Contains(b)!=true||!c.Days.Except(c.ExceptDays).Contains(b.Day)||!c.Sessions.Contains(b.Session)||!c.Periods.Contains(b.Period)))A("REST_SCOPE","Đối chiếu lại từng tiết nghỉ với tuần, ngày, buổi và lịch trường.");
    else if(breaks.Any(b=>c.TeacherIds.Any(t=>!draft.Constraints.Any(f=>f.Type=="MUST_FREE"&&f.Strength=="hard"&&f.EffectiveFrom==null&&f.TeacherIds.Contains(t)&&f.Days.Except(f.ExceptDays).Contains(b.Day)&&f.Sessions.Contains(b.Session)&&f.Periods.Contains(b.Period)))))A("REST_UNPROTECTED","Mỗi khoảng nghỉ đã đăng ký cần có yêu cầu giữ rảnh bắt buộc đi kèm.");
   }
   if(c.Type=="ALLOWED_DAYS"&&(draft.Calendar==null||c.Strength!="hard"))A("ALLOWED_DOMAIN","Miền chỉ dạy cần lịch trường và mức bắt buộc; không tự biến thành ưu tiên.");
   if(c.Type=="ALLOWED_DAYS"&&(c.Sessions.Distinct().Count()!=(draft.Calendar?.Slots.Select(s=>s.Session).Distinct().Count()??0)||!c.Periods.Order().SequenceEqual(draft.Calendar?.Slots.Select(s=>s.Period).Distinct().Order().ToArray()??[])))A("ALLOWED_SCOPE","Chỉ dạy theo ngày áp dụng toàn bộ buổi/tiết đã cấu hình; yêu cầu một phần ngày phải tách rõ.");
   if(c.GroupMetric=="NO_LUNCH_BRIDGE"&&!c.Sessions.Order().SequenceEqual(new[]{"AM","PM"}))A("LUNCH_SCOPE","Qua trưa là tổ hợp hai buổi cùng ngày, không cấm riêng từng đầu tiết.");
   if(c.Type=="ALLOWED_DAYS"&&c.EffectiveFrom!=null)A("DATE_ALLOWED","Miền chỉ dạy theo khoảng ngày chưa hỗ trợ; khai báo các ô rảnh cụ thể trong đúng ngày.");
   if(c.EffectiveFrom!=null||c.EffectiveTo!=null){
    if(c.EffectiveFrom==null||c.EffectiveTo==null||c.EffectiveFrom>c.EffectiveTo)A("DATE_RANGE","Khoảng hiệu lực thiếu hoặc đảo ngày.");
    else if(c.EffectiveTo<(evaluationDate??DateOnly.FromDateTime(DateTime.UtcNow)))A("EXPIRED","Khoảng ngày đã hết hiệu lực; không chốt thành lịch tuần vĩnh viễn.");
    if(draft.Calendar==null||draft.Calendar.Dates.Length==0)A("DATE_CALENDAR","Chưa có bảng ngày–tuần của trường; không suy đoán theo số tuần ISO.");
    else {var dates=draft.Calendar.Dates.Where(d=>d.Date>=c.EffectiveFrom&&d.Date<=c.EffectiveTo).ToArray();if(dates.Length==0||dates.Any(d=>!draft.Scope.Weeks.Contains(d.Week))||c.Days.Except(c.ExceptDays).Any(day=>!dates.Any(d=>d.Day==day)))A("DATE_SCOPE","Ngày hiệu lực không khớp tuần/ngày đã chọn trong lịch trường.");}
   }
   if(c.Strength is not("hard" or "soft"))A("STRENGTH","Chọn bắt buộc hoặc ưu tiên, không dùng độ tự tin AI.");
   if(c.Strength=="soft"&&(!c.Weight.HasValue||c.Weight<1||c.Weight>100))A("WEIGHT","Ưu tiên cần trọng số nguyên từ 1–100.");
   if(c.Strength=="hard"&&c.Weight!=null)A("HARD_WEIGHT","Ràng buộc bắt buộc không có trọng số ưu tiên.");
   if(c.Type=="AVOID_SLOT"&&c.Strength!="soft")A("TYPE_STRENGTH","Tránh khung giờ là ưu tiên; để bắt buộc rảnh hãy chọn loại tương ứng.");
   if(c.Type=="MUST_FREE"&&c.Strength!="hard")A("TYPE_STRENGTH","Bắt buộc rảnh cần mức bắt buộc.");
   if(c.Type is "KEEP_LESSONS" or "MAX_MOVED_LESSONS"&&c.Strength!="hard")A("UNSUPPORTED_SOFT","Engine chỉ hỗ trợ loại này ở mức bắt buộc.");
   if(c.Type=="GROUP_SESSIONS"&&c.GroupMetric is not("NO_SINGLE_SESSION" or "NO_GAPS" or "NO_LUNCH_BRIDGE"))A("GROUP_METRIC","Gom buổi theo tiêu chí nào: không buổi một tiết hay không khoảng trống? Không tự hiểu là ít buổi nhất.");
   if(c.Type is "GROUP_SESSIONS" or "MAX_SESSIONS" or "MAX_DAYS" or "MAX_PER_SESSION" or "MAX_RUN"&&(!c.Periods.Order().SequenceEqual(draft.Calendar?.Slots.Where(s=>c.Sessions.Contains(s.Session)).Select(s=>s.Period).Distinct().Order()??Enumerable.Range(1,5))))A("STRUCTURAL_SCOPE","Gom/đếm số buổi áp dụng cả buổi, không lọc một vài tiết.");
   if(c.Type is "MAX_DAYS" or "MAX_PER_SESSION" or "MAX_RUN" && (c.Limit is null or <1 || c.Limit>(c.Type=="MAX_DAYS"?6:5)))A("LIMIT","Giới hạn ngoài số ngày hoặc tiết của lịch.");
   if(c.Type=="MAX_SESSIONS"&&(!c.Limit.HasValue||c.Limit<1||c.Limit>12))A("LIMIT","Số buổi tối đa cần số nguyên 1–12.");
   if(c.Type=="MAX_MOVED_LESSONS"&&(!c.Limit.HasValue||c.Limit<0||c.Limit>data.Lessons.Length))A("LIMIT","Giới hạn tiết chuyển cần số nguyên từ 0 đến tổng số tiết.");
   if(c.Type=="MAX_MOVED_LESSONS"&&(!c.TeacherIds.Order().SequenceEqual(data.Teachers.Select(t=>t.Id).Order())||c.Days.Except(c.ExceptDays).Count()!=(draft.Calendar?.Days.Length??6)||c.Sessions.Distinct().Count()!=2||c.Periods.Distinct().Count()!=5))A("MOVE_SCOPE","Giới hạn chuyển hiện tính toàn bộ GV và mọi thời điểm của tuần; không hỗ trợ giới hạn cục bộ.");
   if(c.Type=="KEEP_LESSONS"){
    if(c.LessonIds.Length==0)A("LESSONS","Chọn rõ mã tiết cần giữ nguyên.");
    if(c.LessonIds.Any(id=>!data.Lessons.Any(l=>l.LessonId==id&&c.TeacherIds.Contains(l.TeacherId)&&draft.Scope.Weeks.Contains(l.Week)&&c.Days.Except(c.ExceptDays).Contains(l.Day)&&c.Sessions.Contains(l.Session)&&c.Periods.Contains(l.Period))))A("LESSON_ID","Mã tiết không thuộc đúng GV/tuần của dữ liệu.");
   }else if(c.Type=="PLACE_LESSON"){
    if(c.TeacherIds.Length!=1||c.LessonIds.Length!=1||c.Days.Length!=1||c.Sessions.Length!=1||c.Periods.Length!=1||c.ExceptDays.Length!=0||c.EffectiveFrom!=null ||
       !data.Lessons.Any(l=>c.LessonIds.Contains(l.LessonId)&&c.TeacherIds.Contains(l.TeacherId)&&draft.Scope.Weeks.Contains(l.Week)))A("PLACE_TARGET","Chọn một tiết của giáo viên và đúng một giờ đến.");
   }else if(c.LessonIds.Length>0)A("UNUSED_LESSONS","Mã tiết chỉ dùng cho loại Giữ nguyên tiết.");
   if(c.Type is not("MAX_SESSIONS" or "MAX_MOVED_LESSONS" or "MAX_DAYS" or "MAX_PER_SESSION" or "MAX_RUN")&&c.Limit!=null)A("UNUSED_LIMIT","Loại này không nhận giới hạn số; không được âm thầm bỏ tham số.");
   if(c.Type!="GROUP_SESSIONS"&&!string.IsNullOrEmpty(c.GroupMetric))A("UNUSED_GROUP","Tiêu chí gom chỉ dùng cho loại Gom buổi.");
   if(c.EvidenceQuote.Length==0||c.EvidenceStart<0||c.EvidenceStart+c.EvidenceQuote.Length>draft.SourceText.Length||!draft.SourceText.AsSpan(c.EvidenceStart,c.EvidenceQuote.Length).SequenceEqual(c.EvidenceQuote.AsSpan()))A("EVIDENCE","Đoạn căn cứ phải khớp chính xác câu gốc; chọn lại đoạn câu làm căn cứ.");
  }
  bool Covers(CommandConstraint c,NormalizedLesson l)=>c.TeacherIds.Contains(l.TeacherId)&&draft.Scope.Weeks.Contains(l.Week)&&c.Days.Except(c.ExceptDays).Contains(l.Day)&&c.Sessions.Contains(l.Session)&&c.Periods.Contains(l.Period);
  var fixedIds=draft.Constraints.Where(c=>c.Type=="KEEP_LESSONS").SelectMany(c=>c.LessonIds).ToHashSet();
  foreach(var c in draft.Constraints.Where(c=>c.Type=="MUST_FREE"))foreach(var l in data.Lessons.Where(l=>Covers(c,l)&&(l.Locked||fixedIds.Contains(l.LessonId))))Ask("CONFLICT_LOCK_FREE",c.ConstraintId,"Ô bắt buộc rảnh đang chứa tiết khóa/giữ nguyên. Người dùng phải chọn sửa yêu cầu hoặc khóa.");
  foreach(var a in draft.Constraints)foreach(var b in draft.Constraints.Where(c=>string.CompareOrdinal(c.ConstraintId.ToString(),a.ConstraintId.ToString())>0)){
   bool overlap=a.TeacherIds.Intersect(b.TeacherIds).Any()&&a.Days.Except(a.ExceptDays).Intersect(b.Days.Except(b.ExceptDays)).Any()&&a.Sessions.Intersect(b.Sessions).Any()&&a.Periods.Intersect(b.Periods).Any();
   if(overlap&&a.Type is "AVOID_SLOT" or "MUST_FREE"&&b.Type is "AVOID_SLOT" or "MUST_FREE"&&a.Strength!=b.Strength)Ask("CONFLICT_LEVEL",a.ConstraintId,"Cùng khung giờ có cả mức bắt buộc và ưu tiên; quyết định một mức hoặc tách phạm vi.");
   if(overlap&&a.Type=="MAX_SESSIONS"&&b.Type==a.Type&&a.Limit!=b.Limit)Ask("CONFLICT_LIMIT",a.ConstraintId,"Có hai giới hạn số buổi khác nhau trên cùng phạm vi; cần người dùng quyết định.");
  }
  foreach(var c in draft.Constraints.Where(c=>c.Type=="MAX_SESSIONS"&&c.Strength=="hard"&&c.Limit.HasValue))foreach(var id in c.TeacherIds){int count=data.Lessons.Count(l=>l.TeacherId==id&&Covers(c,l));if(c.Days.Except(c.ExceptDays).Order().SequenceEqual(draft.Calendar?.Days??[2,3,4,5,6,7]) && c.Sessions.Contains("AM") && c.Sessions.Contains("PM") && count>c.Limit*5)Ask("CONFLICT_CAPACITY",c.ConstraintId,"Số buổi tối đa không đủ sức chứa tổng tiết trong phạm vi (mỗi buổi tối đa 5 tiết).");}
  if(draft.Constraints.Any(c=>c.Type=="MAX_MOVED_LESSONS"&&c.Limit==0))foreach(var c in draft.Constraints.Where(c=>c.Type=="MUST_FREE"&&data.Lessons.Any(l=>Covers(c,l))))Ask("CONFLICT_NO_MOVES",c.ConstraintId,"Giới hạn 0 tiết chuyển mâu thuẫn với ô bắt buộc rảnh hiện có tiết.");
  // Parser ambiguities cannot be silently cleared by validation; manual edits must address each flagged item explicitly.
  q.AddRange(draft.UnresolvedQuestions.Where(x=>x.Code.StartsWith("PARSE_",StringComparison.Ordinal)));
  return draft with{UnresolvedQuestions=q.DistinctBy(x=>(x.Code,x.ConstraintId,x.Message)).ToArray()};
 }
}
