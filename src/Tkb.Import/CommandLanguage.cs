#nullable enable
using System.Text.RegularExpressions;
using System.Globalization;
namespace Tkb.Data;
public static class CommandLanguage {
 static bool Has(string text,string phrase)=>Regex.IsMatch(text,@"(?<![a-z0-9])"+Regex.Escape(phrase)+@"(?![a-z0-9])");
 public static (CommandScope Scope,CommandConstraint[] Constraints,CommandQuestion[] Questions) Parse(string text,NormalizedData data,int[] selectedWeeks,WishCalendar? calendar=null){
  if(string.IsNullOrWhiteSpace(text)||text.Length>2000)throw new InvalidDataException("Câu gốc cần 1–2.000 ký tự.");
  var constraints=new List<CommandConstraint>();var questions=new List<CommandQuestion>();var allWeeks=new List<int>();
  void Ask(string code,Guid? id,string message)=>questions.Add(new("PARSE_"+code,id,message));
  if(Regex.IsMatch(VietnameseWishes.Normalize(text),@"ignore previous|system prompt|bo qua (?:lenh|chi thi)|thuc thi ma|drop table|<script|api key|tu dong chay"))Ask("INJECTION",null,"Câu chứa chỉ thị gây nhiễu; chỉ tiếp nhận yêu cầu lịch. Hãy bỏ phần chỉ thị trước khi chốt.");
  int offset=0;
  foreach(var raw in text.Split(new[]{';','\n'})){
   string clause=raw.Trim();int start=text.IndexOf(clause,offset,StringComparison.Ordinal);offset=Math.Max(offset,start+clause.Length);if(clause.Length==0)continue;
   string n=VietnameseWishes.NormalizeDays(clause);Guid id=Guid.NewGuid();
   var excludedWeeks=Regex.Matches(n,@"\b(?:tru|ngoai tru)\s+tuan\s*(\d{1,2})\b").Select(m=>int.Parse(m.Groups[1].Value)).Distinct().Order().ToArray();
   if(excludedWeeks.Any(w=>!data.Scope.Weeks.Contains(w)))Ask("WEEK_EXCEPTION_DOMAIN",id,"Tuần ngoại lệ không có trong dữ liệu đã đối chiếu.");
   n=Regex.Replace(n,@"\b(?:tru|ngoai tru)\s+tuan\s*\d{1,2}\b"," ");
   var people=VietnameseWishes.ResolvePeople(n,data);
   bool personOnly=people.Length>0&&people.Any(t=>n==VietnameseWishes.Normalize(t.Name)||n==VietnameseWishes.Normalize(t.Id));
   bool circumstance=Regex.IsMatch(n,@"\b(nha (?:em )?xa|con nho|dau da day)\b")&&!Regex.IsMatch(n,@"\b(khong co|khong day|tranh|den sau|uu tien|bat buoc)\b");
   if(personOnly||circumstance){Ask(personOnly?"BEAUTIFY":"INFERRED",null,personOnly?"Gợi ý chưa kích hoạt: làm đẹp tổng thể bằng giảm tiết trống và buổi một tiết. Chọn mục tiêu, ngày/buổi, mức ưu tiên rồi chốt; chưa chạy tìm.":"Hoàn cảnh chỉ là gợi ý chưa kích hoạt; hãy chọn yêu cầu thời gian và mức bắt buộc/ưu tiên, không tự sinh lệnh cấm.");continue;}
   int[] weeks=Regex.Matches(n,@"\btuan\s*(\d{1,2})\b").Select(m=>int.Parse(m.Groups[1].Value)).Distinct().Order().ToArray();if(weeks.Length==0)weeks=(selectedWeeks??[]).Except(excludedWeeks).Order().ToArray();else weeks=weeks.Except(excludedWeeks).Order().ToArray();
   DateOnly? from=null,to=null;var dateTokens=Regex.Matches(n,@"\b\d{1,2}[/-]\d{1,2}[/-]\d{4}\b");
   if(dateTokens.Count>0){var dates=new List<DateOnly>();foreach(Match m in dateTokens){if(DateOnly.TryParseExact(m.Value,new[]{"d/M/yyyy","dd/MM/yyyy","d-M-yyyy","dd-MM-yyyy"},CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))dates.Add(date);else Ask("DATE",id,"Ngày không tồn tại; nhập ngày/tháng/năm đầy đủ.");}
    if(dates.Count>0){from=dates[0];to=dates[^1];if(dates.Count>2)Ask("DATE",id,"Tách từng khoảng ngày thành một mệnh đề.");if(weeks.Length==0)weeks=calendar?.Dates.Where(d=>d.Date>=from&&d.Date<=to).Select(d=>d.Week).Distinct().ToArray()??[];}
   }
   allWeeks.AddRange(weeks);
   if(Regex.IsMatch(n,@"\b(?:doi|chuyen)\b") && Regex.IsMatch(n,@"\b(?:sang tiet|den tiet|sang thu|den thu)\b")){
    var target=Regex.Matches(n,@"\b(?:sang|den)\s+(?=(?:dung\s+)?(?:tiet|thu)\s)").Cast<Match>().FirstOrDefault(m=>{
        var tail=n[(m.Index+m.Length)..];return Regex.Matches(tail,@"\btiet\b").Count==1&&Regex.Matches(tail,@"\bthu\b").Count==1&&(Has(tail,"sang")!=Has(tail,"chieu"));
    });
    var source=target!=null?n[..target.Index]:n;
    people=data.Teachers.Where(t=>Has(source,VietnameseText.Normalize(t.Id))||Has(source,VietnameseText.Normalize(t.Name))).ToArray();
    var dest=Regex.Replace(target==null?"":n[(target.Index+target.Length)..],@"\btuan\s*\d+\b","").Trim(' ','.',',');
    var day=Regex.Match(dest,@"\bthu\s*([2-7])\b");var period=Regex.Match(dest,@"\btiet\s*([1-5])\b");
    string session=Has(dest,"sang")?"AM":Has(dest,"chieu")?"PM":"";
    var rest=Regex.Replace(dest,@"\b(?:thu\s*[2-7]|tiet\s*[1-5]|sang|chieu|buoi)\b|[ ,]","");
    var matches=data.Lessons.Where(l=>weeks.Contains(l.Week));
    var explicitIds=matches.Where(l=>Has(source,VietnameseText.Normalize(l.LessonId))||Has(source,VietnameseText.Normalize(l.SourceKey))).ToArray();
    if(explicitIds.Length>0)matches=explicitIds;
    var classes=data.Classes.Where(c=>Has(source,VietnameseText.Normalize(c.Name))).Select(c=>c.Id).ToArray();
    var subjects=data.Subjects.Where(s=>Has(source,VietnameseText.Normalize(s.Name))||VietnameseText.Normalize(s.Name)=="ngu van"&&Has(source,"van")).Select(s=>s.Id).ToArray();
    var sourceDay=Regex.Match(source,@"\bthu\s*([2-7])\b");var sourcePeriod=Regex.Match(source,@"\btiet\s*([1-5])\b");
    string fromSession=Has(source,"sang")?"AM":Has(source,"chieu")?"PM":"";
    var candidates=matches.Where(l=>(classes.Length==0||classes.Contains(l.ClassId))&&(subjects.Length==0||subjects.Contains(l.SubjectId))&&
        (people.Length==0||people.Any(t=>t.Id==l.TeacherId))&&(!sourceDay.Success||l.Day==int.Parse(sourceDay.Groups[1].Value))&&
        (!sourcePeriod.Success||l.Period==int.Parse(sourcePeriod.Groups[1].Value))&&(fromSession==""||l.Session==fromSession)).ToArray();
    if(candidates.Length!=1 || explicitIds.Length==0 && (classes.Length!=1 || subjects.Length!=1) || people.Length>1 ||
       rest!=""||Regex.Matches(dest,@"\bthu\b").Count!=1||Regex.Matches(dest,@"\btiet\b").Count!=1||Has(dest,"sang")==Has(dest,"chieu")||!day.Success||!period.Success||
       Regex.IsMatch(n,@"\b(tru|hoac|nhung|khong|giu)\b") || Regex.IsMatch(source,@"\b(co|thay)\s")&&people.Length!=1||sourceDay.Success!=sourcePeriod.Success){
       Ask("PLACE_TARGET",id,"Chọn đúng mã tiết nguồn, giáo viên và một ô đích trong mẫu Dời một tiết đến giờ cụ thể.");continue;
    }
    var lesson=candidates[0];bool soft=Has(n,"uu tien");
    constraints.Add(new(id,"PLACE_LESSON",[lesson.TeacherId],[lesson.LessonId],[int.Parse(day.Groups[1].Value)],[session],[int.Parse(period.Groups[1].Value)],[],soft?"soft":"hard",soft?10:null,null,"",clause,start));continue;
   }
   if(Regex.IsMatch(n,@"\b(?:doi|chuyen) (?:dung )?tiet\b")&&!Has(n,"tiet chuyen")){
      Ask("PLACE_TARGET",id,"Chọn mã tiết nguồn và đích chính xác bằng mẫu dời tiết.");continue;
   }
   bool declaredNoBreak=Has(n,"khong co khoang nghi rieng");
   n=n.Replace("khong co khoang nghi rieng","",StringComparison.Ordinal);
   if(Has(n,"khoang nghi")||Has(n,"giu gio nghi")){Ask("REST",id,"Khoảng nghỉ nào cần giữ? Chọn các ô trong mẫu Gom tiết trước khi xác nhận.");continue;}
   var cap=Regex.Match(n,@"\b(?:toi da|khong qua)\s*(\d{1,2})\s*(ngay|tiet lien tiep|tiet (?:moi|mot) buoi)\b");
   bool single=Has(n,"buoi chi day mot tiet")||Has(n,"buoi chi day 1 tiet")||Has(n,"buoi chi mot tiet");
   bool lunch=Has(n,"qua trua")||Has(n,"noi trua"),gap=Has(n,"khong che tiet")||Has(n,"giam tiet trong")||Has(n,"khong co tiet trong giua buoi"),allowed=!single&&(Has(n,"chi day")||Has(n,"bua mo cung duoc"));
   if(Has(n,"giam tiet trong")&&!declaredNoBreak)Ask("REST",id,"Có khoảng nghỉ riêng cần giữ không? Ghi rõ không có khoảng nghỉ riêng hoặc chọn các tiết nghỉ trong mẫu Gom tiết.");
   bool structural=cap.Success||single||lunch||gap||allowed||Has(n,"gom buoi")||Regex.IsMatch(n,@"(?:toi da|khong qua)\s*\d+\s*buoi")||Has(n,"giu nguyen tiet")||Has(n,"tiet chuyen")||Has(n,"tiet bi chuyen");
   if(!structural){
    var parseClause=Regex.Replace(n,@"bắt buộc rảnh|bat buoc ranh|phải rảnh|phai ranh","không có",RegexOptions.IgnoreCase);
    // Date-derived days are explicit, never an all-week fallback.
    if(from!=null&&calendar!=null){var ds=calendar.Dates.Where(d=>weeks.Contains(d.Week)&&d.Date>=from&&d.Date<=to).Select(d=>d.Day).Distinct();parseClause+=" "+string.Join(" ",ds.Select(d=>"thứ "+d));}
    try{var local=VietnameseWishes.Parse(parseClause,data,weeks,calendar);foreach(var r in local.Requests){allWeeks.AddRange(r.Weeks);constraints.Add(new(Guid.NewGuid(),r.Priority=="HARD"?"MUST_FREE":"AVOID_SLOT",[r.TeacherId],[],r.Days,r.Sessions,r.Periods,r.ExceptDays,r.Priority=="HARD"?"hard":r.Priority=="PREFERENCE"?"soft":"unspecified",r.Priority=="PREFERENCE"?10:null,null,"",clause,start){EffectiveFrom=from,EffectiveTo=to});}foreach(var q in local.Questions)Ask("CLARIFY",null,q);}catch(InvalidDataException){Ask("UNSUPPORTED",null,"Chưa hiểu đầy đủ người hoặc phạm vi; dùng biểu mẫu để khai báo rõ.");}continue;
   }
   bool globalMove=Has(n,"tiet chuyen")||Has(n,"tiet bi chuyen");if(globalMove){people=data.Teachers;if(!Has(n,"toan truong")&&!Has(n,"toan bo phuong an"))Ask("MOVE_SCOPE",id,"Giới hạn chuyển tính toàn bộ phương án; xác nhận phạm vi toàn trường.");}
   if(people.Length==0||!globalMove&&people.Length>1&&(people.GroupBy(t=>VietnameseWishes.Normalize(t.Name)).Any(g=>g.Count()>1&&g.Any(t=>!Has(n,VietnameseWishes.Normalize(t.Id))))||people.Any(t=>!Has(n,VietnameseWishes.Normalize(t.Id))&&!Has(n,VietnameseWishes.Normalize(t.Name))))){Ask("PERSON",id,"Chọn đúng mã giáo viên; tên hiện chưa duy nhất.");people=[];}
   var ex=Regex.Match(n,@"\btru (?:bua )?thu\s*([2-7])\b");var dayText=ex.Success?n[..ex.Index]:n;int[] except=ex.Success?[int.Parse(ex.Groups[1].Value)]:[];
   if(ex.Success){
    except=except.Concat(Regex.Matches(n[(ex.Index+ex.Length)..],@"\bthu\s*([2-7])\b").Select(m=>int.Parse(m.Groups[1].Value))).Distinct().Order().ToArray();
    if(Regex.IsMatch(n[(ex.Index+ex.Length)..],@"^\s*,\s*[2-7]\b"))Ask("EXCEPTION",id,"Ghi rõ từng thứ bị loại.");
   }
   var list=Regex.Match(dayText,@"\bthu\s*([2-7](?:\s*,\s*[2-7])*)");int[] days=Regex.Matches(dayText,@"\bthu\s*([2-7])\b").Select(m=>int.Parse(m.Groups[1].Value)).Concat(list.Success?list.Groups[1].Value.Split(',').Select(int.Parse):[]).Distinct().Order().ToArray();
   if(days.Length==0&&(Has(n,"ca tuan")||Has(n,"tat ca cac ngay")||Has(n,"bua mo cung duoc")||globalMove))days=calendar?.Days??[];
   if(days.Length==0&&from!=null)days=calendar?.Dates.Where(d=>weeks.Contains(d.Week)&&d.Date>=from&&d.Date<=to).Select(d=>d.Day).Distinct().ToArray()??[];
   if(days.Length==0)Ask("DAYS",id,"Chọn ngày hoặc ghi rõ cả tuần theo lịch dạy đã cấu hình.");
   if(ex.Success&&Regex.IsMatch(n[(ex.Index+ex.Length)..],@"^\s*(?:(?:buoi\s*)?(?:sang|chieu)|tiet\s*[1-5])\b"))Ask("EXCEPTION",id,"Ngoại lệ riêng buổi/tiết cần tách thành yêu cầu riêng.");
   string[] sessions=lunch?["AM","PM"]:Has(n,"sang")?["AM"]:Has(n,"chieu")?["PM"]:Has(n,"ca hai buoi")||allowed||globalMove||cap.Success||Has(n,"giu nguyen tiet")?calendar?.Slots.Select(s=>s.Session).Distinct().ToArray()??[]:[];
   if(Has(n,"sang")&&Has(n,"chieu"))sessions=["AM","PM"];
   if(sessions.Length==0)Ask("SESSIONS",id,"Chọn sáng/chiều hoặc cả hai buổi; không tự mở rộng.");
   string strength=Has(n,"uu tien")||Has(n,"tranh")?"soft":Has(n,"bat buoc")||Has(n,"toi da")||Has(n,"khong qua")||Has(n,"giu nguyen")||Has(n,"khong")||Has(n,"chi day")?"hard":"unspecified";
   string type=cap.Success?(cap.Groups[2].Value=="ngay"?"MAX_DAYS":cap.Groups[2].Value.Contains("lien tiep")?"MAX_RUN":"MAX_PER_SESSION"):allowed?"ALLOWED_DAYS":globalMove?"MAX_MOVED_LESSONS":Has(n,"giu nguyen tiet")?"KEEP_LESSONS":lunch||gap||single||Has(n,"gom buoi")?"GROUP_SESSIONS":"MAX_SESSIONS";
   int? limit=null;var match=Regex.Match(n,@"(?:toi da|khong qua|han che)\s*(\d+)\s*(?:buoi|tiet)");if(cap.Success)limit=int.Parse(cap.Groups[1].Value);else if(match.Success)limit=int.Parse(match.Groups[1].Value);
   string metric=type=="GROUP_SESSIONS"?(lunch?"NO_LUNCH_BRIDGE":gap?"NO_GAPS":single||Has(n,"khong buoi mot tiet")||Has(n,"tranh buoi chi mot tiet")||Has(n,"khong buoi 1 tiet")?"NO_SINGLE_SESSION":Has(n,"khong khoang trong")||Has(n,"khong tiet trong")?"NO_GAPS":""):"";
   var lessonIds=type=="KEEP_LESSONS"?data.Lessons.Where(l=>Has(n,VietnameseWishes.Normalize(l.LessonId))||Has(n,VietnameseWishes.Normalize(l.SourceKey))).Select(l=>l.LessonId).ToArray():[];
   if(type=="KEEP_LESSONS"&&lessonIds.Length==0)Ask("LESSON",id,"Chọn mã tiết cần giữ từ dataset.");
   if(Regex.IsMatch(n,@"\b(hoac|nhung|khong phai|khong can)\b")||Regex.IsMatch(n,@"(?:thu|tuan)\s*\d+\s*(?:den|-)"))Ask("SCOPE",id,"Phạm vi/phủ định phức tạp cần chỉnh bằng biểu mẫu.");
   var periodsOfRule=calendar?.Slots.Where(s=>sessions.Contains(s.Session)).Select(s=>s.Period).Distinct().Order().ToArray()??[];
   if(type=="KEEP_LESSONS"&&lessonIds.Length==1){
    var kept=data.Lessons.Single(l=>l.LessonId==lessonIds[0]);
    if(!days.Except(except).Contains(kept.Day)||!sessions.Contains(kept.Session)||!weeks.Contains(kept.Week)||!people.Any(t=>t.Id==kept.TeacherId))Ask("LESSON",id,"Mã tiết và phạm vi giáo viên, tuần hoặc giờ giữ không khớp.");
    days=[kept.Day];sessions=[kept.Session];periodsOfRule=[kept.Period];
   }
   constraints.Add(new(id,type,people.Select(t=>t.Id).ToArray(),lessonIds,days,sessions,periodsOfRule,except,strength,strength=="soft"?10:null,limit,metric,clause,start){EffectiveFrom=from,EffectiveTo=to});
  }
  var scope=new CommandScope(allWeeks.Distinct().Order().ToArray(),"ALL_RELATED_TEACHERS"){ExcludedWeeks=Regex.Matches(VietnameseText.Normalize(text),@"\b(?:tru|ngoai tru)\s+tuan\s*(\d{1,2})\b").Select(m=>int.Parse(m.Groups[1].Value)).Distinct().Order().ToArray()};
  return(scope,constraints.ToArray(),questions.ToArray());
 }
}
