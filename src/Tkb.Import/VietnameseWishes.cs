#nullable enable
using System.Text.RegularExpressions;
namespace Tkb.Data;
public static class VietnameseWishes {
 public static string Normalize(string value)=>VietnameseText.Normalize(value);
 static bool Has(string text,string token)=>Regex.IsMatch(text,@"(?<![a-z0-9])"+Regex.Escape(token)+@"(?![a-z0-9])");
 public static string NormalizeDays(string value){
  var n=Normalize(value);
  var names=new Dictionary<string,string>(StringComparer.Ordinal){{"hai","2"},{"ba","3"},{"tu","4"},{"nam","5"},{"sau","6"},{"bay","7"}};
  n=Regex.Replace(n,@"\bthu\s+(hai|ba|tu|nam|sau|bay)(?:\s*,\s*(hai|ba|tu|nam|sau|bay))*\b",m=>string.Join(", ",Regex.Matches(m.Value,@"\b(hai|ba|tu|nam|sau|bay)\b").Select(x=>"thu "+names[x.Groups[1].Value])));
  foreach(var pair in names)n=Regex.Replace(n,@"\bthu\s+"+pair.Key+@"\b","thu "+pair.Value);
  return n;
 }
 static int[] CalendarPeriods(WishCalendar? calendar,string[] sessions)=>calendar?.Slots.Where(s=>sessions.Contains(s.Session,StringComparer.Ordinal)).Select(s=>s.Period).Distinct().Order().ToArray()??Array.Empty<int>();
 public static DataEntity[] ResolvePeople(string normalized,NormalizedData data){var ids=data.Teachers.Where(t=>Has(normalized,Normalize(t.Id))).ToArray();var full=data.Teachers.Where(t=>Has(normalized,Normalize(t.Name))).ToArray();if(ids.Length>0)return ids.Concat(full.Where(t=>!ids.Any(m=>Normalize(m.Name)==Normalize(t.Name)))).DistinctBy(t=>t.Id).ToArray();return full.Length>0?full:data.Teachers.Where(t=>Has(normalized,Normalize(t.Name).Split(' ').Last())).ToArray();}
 public static WishDraft Parse(string input,NormalizedData data,int[] confirmedWeeks,WishCalendar? calendar=null){
  if(string.IsNullOrWhiteSpace(input)||input.Length>2000)throw new InvalidDataException("Nhập câu nguyện vọng tối đa 2.000 ký tự.");
  var requests=new List<WishRequest>();var questions=new List<string>();
  foreach(var clause in input.Split(new[]{';','\n'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
   string text=NormalizeDays(clause);var people=ResolvePeople(text,data);

   if(people.Length==0){questions.Add("Chọn mã giáo viên từ danh sách đã nhập; không tìm thấy người được nêu.");continue;}
   if(people.Length>1&&(people.GroupBy(t=>Normalize(t.Name)).Any(g=>g.Count()>1&&g.Any(t=>!Has(text,Normalize(t.Id))))||!text.Contains(" va ")&&!text.Contains(","))){questions.Add("Tên giáo viên chưa duy nhất. Chọn đúng mã giáo viên, không ghép theo tên.");continue;}
   // Distinct full names may share a short name. An explicit conjunction cannot disambiguate those aliases.
   if(people.GroupBy(t=>Normalize(t.Name).Split(' ').Last()).Any(g=>g.Count()>1)&&people.Any(t=>!Has(text,Normalize(t.Name))&&!Has(text,Normalize(t.Id)))){questions.Add("Có nhiều giáo viên trùng tên ngắn. Hãy ghi mã từng người.");continue;}
   var weeks=new List<int>();foreach(Match m in Regex.Matches(text,@"\btuan\s*(\d{1,2})(?:\s*(?:-|den)\s*(?:tuan\s*)?(\d{1,2}))?")){int a=int.Parse(m.Groups[1].Value),b=m.Groups[2].Success?int.Parse(m.Groups[2].Value):a;if(b<a||b-a>10){questions.Add("Phạm vi tuần không hợp lệ.");continue;}weeks.AddRange(Enumerable.Range(a,b-a+1));}
   if(Regex.IsMatch(text,@"\bt\s*[2-5]\b"))questions.Add("Viết tắt T2–T5 có thể là thứ hoặc tiết; ghi rõ thứ và tiết.");
   if(weeks.Count==0)weeks.AddRange(confirmedWeeks??Array.Empty<int>());if(weeks.Count==0)questions.Add("Áp dụng tuần nào? Chọn và xác nhận phạm vi tuần trước khi chốt.");
   if(weeks.Any(w=>!data.Scope.Weeks.Contains(w)))questions.Add("Tuần yêu cầu chưa có trong dữ liệu đã đối chiếu.");
   var exception=Regex.Match(text,@"\b(?:tru|ngoai tru)\s+(?:thu|t)\s*([2-7])\b");int[] except=exception.Success?new[]{int.Parse(exception.Groups[1].Value)}:Array.Empty<int>();
   if(exception.Success){
      var more=Regex.Matches(text[(exception.Index+exception.Length)..],@"\bthu\s*([2-7])\b").Select(m=>int.Parse(m.Groups[1].Value)).ToArray();
      except=except.Concat(more).Distinct().Order().ToArray();
      if(Regex.IsMatch(text[(exception.Index+exception.Length)..],@"^\s*,\s*[2-7]\b"))questions.Add("Ghi rõ từng ngày ngoại lệ, ví dụ trừ thứ Ba và thứ Tư.");
   }
   string main=exception.Success?text[..exception.Index]:text;
   var days=Regex.Matches(main,@"\b(?:thu|t)\s*([2-7])\b").Select(m=>int.Parse(m.Groups[1].Value)).Distinct().ToArray();
   var dayRange=Regex.Match(main,@"(?:tu )?thu\s*([2-7])\s*(?:den|-)\s*(?:thu\s*)?([2-7])");
   if(dayRange.Success){int first=int.Parse(dayRange.Groups[1].Value),last=int.Parse(dayRange.Groups[2].Value);if(first>last)questions.Add("Phạm vi ngày bị đảo; hãy làm rõ.");else days=Enumerable.Range(first,last-first+1).ToArray();}
   if(exception.Success&&Regex.IsMatch(text[(exception.Index+exception.Length)..],@"\b(sang|chieu|tiet|tru)\b"))questions.Add("Ngoại lệ theo buổi/tiết chưa được hỗ trợ; tách yêu cầu để chốt chính xác.");
   if(Regex.Matches(main,@"\b(khong co|khong day|ko co|k co|tranh|den muon|den sau)\b").Count>1)questions.Add("Có nhiều yêu cầu trong cùng một câu. Tách bằng dấu chấm phẩy để không ghép nhầm phạm vi.");
   string[] sessions=Has(main,"sang")||Has(main,"am")?new[]{"AM"}:Has(main,"chieu")||Has(main,"pm")?new[]{"PM"}:Array.Empty<string>();
   if((Has(main,"sang")&&Has(main,"chieu"))||Has(main,"ca hai buoi"))sessions=new[]{"AM","PM"};
   var periodMatches=Regex.Matches(main,@"\b(?:tiet|t)\s*([1-5])\b");int[] periods=periodMatches.Select(m=>int.Parse(m.Groups[1].Value)).Distinct().ToArray();
   var range=Regex.Match(main,@"\btiet\s*([1-5])\s*(?:-|den)\s*(?:tiet\s*)?([1-5])\b");
   if(range.Success){
     int first=int.Parse(range.Groups[1].Value),last=int.Parse(range.Groups[2].Value);
     if(first>last || Regex.Matches(main,@"\btiet\s*\d+").Count>Regex.Matches(range.Value,@"\btiet\s*\d+").Count)questions.Add("Khoảng tiết đảo hoặc có thêm tiết ngoài khoảng. Hãy tách từng yêu cầu.");
     else periods=Enumerable.Range(first,last-first+1).ToArray();
   }
   bool explicitWholeDay=Has(main,"ranh")||Has(main,"khong day")||Has(main,"khong co")||Has(main,"khong tiet")||Has(main,"ko co")||Has(main,"k co")||Has(main,"nghi");
   bool preferenceScope=Has(main,"uu tien")||Has(main,"tranh");
   if(periods.Length==0&&(explicitWholeDay||preferenceScope)&&days.Length>0){
    if(sessions.Length==0)sessions=calendar?.Slots.Select(s=>s.Session).Distinct().Order().ToArray()??Array.Empty<string>();
    periods=CalendarPeriods(calendar,sessions);
   }
   bool late=Has(main,"den muon")||Has(main,"di muon")||Has(main,"den sau");
   string kind="UNAVAILABLE";string priority=Has(main,"uu tien")||Has(main,"tranh")?"PREFERENCE":"HARD";
   if(late){kind="LATE_ARRIVAL";var boundary=Regex.Match(main,@"den sau tiet\s*([1-5])\b");periods=boundary.Success?Enumerable.Range(1,int.Parse(boundary.Groups[1].Value)).ToArray():Array.Empty<int>();if(!boundary.Success)questions.Add("Đến sau tiết nào? Ghi rõ ranh giới, ví dụ đến sau tiết 1.");if(days.Length==0)questions.Add("Đến muộn vào ngày nào? Ghi từng thứ hoặc tất cả các ngày.");if(!Has(main,"uu tien")&&!Has(main,"bat buoc")){priority="UNSPECIFIED";questions.Add("Đến muộn là bắt buộc hay ưu tiên? Không tự cộng điểm từ hoàn cảnh.");}}
   else if(!(Has(main,"ranh")||Has(main,"khong co")||Has(main,"khong tiet")||Has(main,"khong day")||Has(main,"ko co")||Has(main,"k co")||Has(main,"tranh")||Has(main,"uu tien")||Has(main,"nghi")||Regex.IsMatch(main,@"\bban\s+(?:tiet|buoi)\b"))){questions.Add("Chưa xác định thao tác mong muốn. Bản này hiểu tránh/không dạy tiết và đến sau tiết; hãy làm rõ yêu cầu khác.");}
   if(Has(main,"tat ca cac ngay")||Has(main,"moi ngay")||Has(main,"ca tuan")){days=calendar?.Days??[];if(days.Length==0)questions.Add("Cả tuần cần lịch dạy đã cấu hình của trường.");}
   if(days.Length==0)questions.Add("Chưa rõ ngày áp dụng; chọn ngày hoặc ghi rõ cả tuần theo lịch trường.");
   if(periods.Length==0)questions.Add("Áp dụng tiết nào? Không tự đoán tiết từ hoàn cảnh.");
   if(sessions.Length==0)questions.Add("Buổi sáng hay chiều? Tiết 1 sáng khác tiết 1 chiều.");
   if(Has(main,"uu tien")&&Has(main,"bat buoc"))questions.Add("Cùng yêu cầu có cả bắt buộc và ưu tiên; hãy chọn một mức.");
   if(Regex.IsMatch(main,@"\b(khong phai|khong can|dung|khong muon tranh|chi|hoac|nhung|tuy nhien|con neu)\b")||!range.Success&&Regex.IsMatch(main,@"\btiet\s*[0-9]+\s*(?:-|den)"))questions.Add("Câu có phạm vi hoặc phủ định chưa hỗ trợ chắc chắn; viết lại từng yêu cầu riêng để xác nhận.");
   if(Has(text,"tru")&&!exception.Success)questions.Add("Ngoại lệ chưa rõ. Hiện hỗ trợ ngoại lệ cả ngày dạng trừ thứ 2–7; ngoại lệ khác cần làm rõ.");
   foreach(var person in people)requests.Add(new(person.Id,kind,weeks.Distinct().Order().ToArray(),days.Order().ToArray(),sessions,periods.Order().ToArray(),priority,except));
  }
  var draft=new WishDraft("tkb.wish.v1",data.NormalizedHash,requests.ToArray(),questions.Distinct().ToArray(),"RULES");return Validate(draft,data);
 }
 public static WishDraft Validate(WishDraft d,NormalizedData data){
  var q=new List<string>(d.Questions??Array.Empty<string>());
  if(d.Schema!="tkb.wish.v1"||d.DatasetHash!=data.NormalizedHash)throw new InvalidDataException("Schema hoặc phiên dữ liệu lệnh không khớp.");
  if(d.Requests==null||d.Requests.Length>20||(d.Requests.Length==0&&q.Count==0))throw new InvalidDataException("Lệnh cần 1–20 nguyện vọng.");
  foreach(var r in d.Requests){if(!data.Teachers.Any(t=>t.Id==r.TeacherId)||r.Kind is not("UNAVAILABLE" or "LATE_ARRIVAL")||r.Priority is not("HARD" or "PREFERENCE" or "UNSPECIFIED")||r.Weeks==null||r.Days==null||r.Sessions==null||r.Periods==null||r.ExceptDays==null)throw new InvalidDataException("Lệnh có mã giáo viên hoặc kiểu dữ liệu không hợp lệ.");
   if(r.Weeks.Any(x=>!data.Scope.Weeks.Contains(x))||r.Days.Any(x=>x<2||x>7)||r.Periods.Any(x=>x<1||x>5)||r.Sessions.Any(x=>x is not("AM" or "PM"))||r.ExceptDays.Any(x=>x<2||x>7))throw new InvalidDataException("Lệnh có thời gian ngoài miền.");
   if(r.Priority=="UNSPECIFIED")q.Add("Chưa xác định bắt buộc hay ưu tiên.");
   if(r.Weeks.Length==0||r.Days.Length==0||r.Sessions.Length==0||r.Periods.Length==0)q.Add("Còn thiếu tuần/ngày/buổi/tiết; chưa được chốt.");
   if(r.Days.Except(r.ExceptDays).Count()==0)q.Add("Ngoại lệ đã loại toàn bộ ngày. Hãy kiểm tra lại.");
  }
  foreach(var g in d.Requests.GroupBy(r=>r.TeacherId))foreach(var a in g)foreach(var b in g)if(!ReferenceEquals(a,b)&&a.Priority!=b.Priority&&a.Weeks.Intersect(b.Weeks).Any()&&a.Days.Intersect(b.Days).Any()&&a.Sessions.Intersect(b.Sessions).Any()&&a.Periods.Intersect(b.Periods).Any())q.Add("Cùng phạm vi đang có cả bắt buộc và ưu tiên; hãy chốt mức duy nhất.");
  return d with{Questions=q.Distinct().ToArray()};
 }
}
