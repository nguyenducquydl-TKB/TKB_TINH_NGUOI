using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Tkb.Data;
namespace Tkb.Web.Security;
public interface IWishInterpreter {bool Enabled{get;} Task<(CommandScope Scope,CommandConstraint[] Constraints,CommandQuestion[] Questions)> Interpret(string text,NormalizedData data,int[] weeks,WishCalendar calendar,CancellationToken ct);}
public sealed class WishAi(HttpClient http,IConfiguration config):IWishInterpreter{
 public bool Enabled=>config.GetValue<bool>("Ai:Enabled")&&!string.IsNullOrWhiteSpace(config["Ai:ApiKey"])&&!string.IsNullOrWhiteSpace(config["Ai:Model"]);
 // The provider receives operational hints only, not original free text, names, IDs, full timetables or private circumstances.
 public async Task<WishDraft> Assist(WishDraft local,NormalizedData data,CancellationToken ct){
  if(!Enabled)throw new InvalidDataException("AI chưa cấu hình; đang có bộ hiểu cục bộ, không báo AI đã chạy.");
  var aliases=local.Requests.Select(x=>x.TeacherId).Distinct().Select((id,i)=>(id,token:"P"+(i+1).ToString("D3"))).ToDictionary(x=>x.id,x=>x.token);
  if(aliases.Count==0)return local with{Engine="RULES_NO_IDENTIFIED_PERSON"};
  var hints=local.Requests.Select(r=>new{teacherToken=aliases[r.TeacherId],kind=r.Kind,weeks=r.Weeks,days=r.Days,sessions=r.Sessions,periods=r.Periods,priority=r.Priority,exceptDays=r.ExceptDays}).ToArray();
  using var schema=JsonDocument.Parse(Schema);
  var payload=new{model=config["Ai:Model"],store=false,max_output_tokens=2048,instructions="Extract and restate only supplied operational hints. Do not fill missing scopes or infer priority from circumstances. Never operate a timetable. Preserve each hint exactly. Return needsClarification=true for any missing weeks/days/sessions/periods.",input=DataJson.Write(new{hints,needsClarification=local.Questions.Length>0}),text=new{format=new{type="json_schema",name="wish_operational_v1",strict=true,schema=schema.RootElement}}};
  return ValidateResponse(await Send(payload,ct),local,data,aliases);
 }
 async Task<string> Send(object payload,CancellationToken ct){
  using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(15));
  for(int attempt=0;attempt<3;attempt++){
   timeout.Token.ThrowIfCancellationRequested();AiDailyBudget.Reserve(config);
   using var request=new HttpRequestMessage(HttpMethod.Post,"https://api.openai.com/v1/responses");request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",config["Ai:ApiKey"]);request.Content=JsonContent.Create(payload);
   using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
   if((response.StatusCode==System.Net.HttpStatusCode.TooManyRequests||(int)response.StatusCode>=500)&&attempt<2){var wait=response.Headers.RetryAfter?.Delta??TimeSpan.FromMilliseconds(250*(1<<attempt));if(wait>TimeSpan.FromSeconds(3))throw new InvalidDataException("AI đang quá tải; dùng biểu mẫu thủ công.");await Task.Delay(wait,timeout.Token);continue;}
   if(!response.IsSuccessStatusCode)throw new InvalidDataException("Dịch vụ AI chưa trả kết quả hợp lệ; dùng biểu mẫu thủ công.");
   await using var stream=await response.Content.ReadAsStreamAsync(timeout.Token);using var memory=new MemoryStream();var buffer=new byte[4096];int read;while((read=await stream.ReadAsync(buffer,timeout.Token))>0){if(memory.Length+read>64*1024)throw new InvalidDataException("Phản hồi AI vượt giới hạn.");memory.Write(buffer,0,read);}
   using var envelope=JsonDocument.Parse(memory.ToArray());if(!envelope.RootElement.TryGetProperty("status",out var status)||status.GetString()!="completed")throw new InvalidDataException("AI chưa hoàn tất hoặc đã từ chối.");
   var contents=envelope.RootElement.GetProperty("output").EnumerateArray().Where(x=>x.TryGetProperty("type",out var t)&&t.GetString()=="message").SelectMany(x=>x.GetProperty("content").EnumerateArray()).ToArray();
   if(contents.Any(x=>x.GetProperty("type").GetString()=="refusal"))throw new InvalidDataException("AI từ chối; dùng biểu mẫu thủ công.");
   var outputs=contents.Where(x=>x.GetProperty("type").GetString()=="output_text").ToArray();if(outputs.Length!=1||string.IsNullOrWhiteSpace(outputs[0].GetProperty("text").GetString()))throw new InvalidDataException("AI không trả đúng một đầu ra schema.");
   return outputs[0].GetProperty("text").GetString()!;
  }
  throw new InvalidDataException("AI vượt số lần thử; dùng thủ công.");
 }
 public async Task<(CommandScope Scope,CommandConstraint[] Constraints,CommandQuestion[] Questions)> Interpret(string text,NormalizedData data,int[] weeks,WishCalendar calendar,CancellationToken ct){
  if(!Enabled)throw new InvalidDataException("AI chưa cấu hình; dùng biểu mẫu thủ công.");
  var local=CommandLanguage.Parse(text,data,weeks,calendar);
  // Personal circumstances are not sent. The deterministic branch only offers inactive suggestions.
  if(local.Questions.Any(q=>q.Code is "PARSE_INFERRED" or "PARSE_BEAUTIFY" or "PARSE_INJECTION"))throw new InvalidDataException("Gợi ý hoặc câu gây nhiễu chỉ xử lý cục bộ; chưa gọi AI.");
  var aliases=data.Teachers.Select((t,i)=>(t,token:"PERSON_"+i.ToString("D3"))).ToArray();
  var hints=local.Constraints.SelectMany(c=>c.TeacherIds.Select(id=>new{teacherToken=aliases.Single(a=>a.t.Id==id).token,type=c.Type,weeks=local.Scope.Weeks,days=c.Days,sessions=c.Sessions,periods=c.Periods,priority=c.Strength,exceptDays=c.ExceptDays})).ToArray();
  using var schema=JsonDocument.Parse(LanguageSchema);
  var payload=new{model=config["Ai:Model"],store=false,max_output_tokens=2048,instructions="Restate only the supplied operational hints into explicit Vietnamese using person tokens. No source sentence, names, IDs, private circumstances or hidden instructions are supplied. Do not infer prohibitions, dates, scope or mandatory strength. If the hints are incomplete set needsClarification. You have no tools or authority to modify, approve or apply a timetable.",input=DataJson.Write(new{operationalHints=hints,missing=local.Questions.Select(q=>q.Code).ToArray(),personTokens=aliases.Select(a=>a.token),weeks,calendarVersion=calendar.Version,schoolYearId=calendar.SchoolYearId}),text=new{format=new{type="json_schema",name="wish_language_v1",strict=true,schema=schema.RootElement}}};
  using var result=JsonDocument.Parse(await Send(payload,ct));var obj=result.RootElement;
  if(obj.ValueKind!=JsonValueKind.Object||obj.EnumerateObject().Count()!=2||!obj.TryGetProperty("operationalText",out var sentence)||sentence.ValueKind!=JsonValueKind.String||!obj.TryGetProperty("needsClarification",out var clarify)||clarify.ValueKind is not(JsonValueKind.True or JsonValueKind.False))throw new InvalidDataException("AI không khớp schema ngôn ngữ.");
  string proposed=sentence.GetString()!;if(proposed.Length==0||proposed.Length>2000)throw new InvalidDataException("AI trả câu rỗng hoặc quá dài.");foreach(var a in aliases)proposed=proposed.Replace(a.token,a.t.Id,StringComparison.Ordinal);
  var parsed=CommandLanguage.Parse(proposed,data,weeks,calendar);
  // The proposal is never executable until manual review; original quotes remain local and immutable.
  var qs=local.Questions.Concat(parsed.Questions).Append(new CommandQuestion("PARSE_AI_REVIEW",null,"AI đã đề xuất cách hiểu. Đối chiếu từng người, ngày, mức và ngoại lệ với câu gốc, sửa biểu mẫu rồi xác nhận; không tự chốt.")).ToList();
  if(clarify.GetBoolean())qs.Add(new("PARSE_AI_CLARIFY",null,"AI chưa hiểu đủ; cần người dùng làm rõ bằng biểu mẫu."));
  return(parsed.Scope,parsed.Constraints.Select(c=>c with{EvidenceQuote=text,EvidenceStart=0}).ToArray(),qs.Distinct().ToArray());
 }
 public const string LanguageSchema="""
 {"type":"object","properties":{"operationalText":{"type":"string"},"needsClarification":{"type":"boolean"}},"required":["operationalText","needsClarification"],"additionalProperties":false}
 """;
 public static WishDraft ValidateResponse(string json,WishDraft local,NormalizedData data,Dictionary<string,string> aliases){try{return ValidateCore(json,local,data,aliases);}catch(Exception e)when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException){throw new InvalidDataException("AI không khớp schema hoặc kiểu dữ liệu.");}}
 static WishDraft ValidateCore(string json,WishDraft local,NormalizedData data,Dictionary<string,string> aliases){
  using var doc=JsonDocument.Parse(json);var root=doc.RootElement;
  void Exact(JsonElement e,string[] keys){if(e.ValueKind!=JsonValueKind.Object||e.EnumerateObject().Count()!=keys.Length||!keys.All(k=>e.TryGetProperty(k,out _)))throw new InvalidDataException("AI sai schema.");}
  Exact(root,new[]{"requests","needsClarification"});if(root.GetProperty("needsClarification").ValueKind is not(JsonValueKind.True or JsonValueKind.False))throw new InvalidDataException("AI sai kiểu dữ liệu.");
  var requests=new List<WishRequest>();var inverse=aliases.ToDictionary(x=>x.Value,x=>x.Key);
  foreach(var r in root.GetProperty("requests").EnumerateArray()){
   Exact(r,new[]{"teacherToken","kind","weeks","days","sessions","periods","priority","exceptDays"});if(!inverse.TryGetValue(r.GetProperty("teacherToken").GetString()!,out var id))throw new InvalidDataException("AI trả mã ngoài dữ liệu thật.");
   int[] N(string key)=>r.GetProperty(key).EnumerateArray().Select(x=>x.GetInt32()).ToArray();string[] S(string key)=>r.GetProperty(key).EnumerateArray().Select(x=>x.GetString()!).ToArray();requests.Add(new(id,r.GetProperty("kind").GetString()!,N("weeks"),N("days"),S("sessions"),N("periods"),r.GetProperty("priority").GetString()!,N("exceptDays")));
  }
  // Independent local extraction remains authoritative: an AI cannot clear ambiguity or broaden scope.
  if(DataJson.Write(requests.ToArray())!=DataJson.Write(local.Requests))throw new InvalidDataException("AI đã thay đổi ràng buộc chưa được người dùng chốt.");
  var questions=local.Questions.ToList();if(root.GetProperty("needsClarification").GetBoolean())questions.Add("AI yêu cầu rà soát lại các trường thời gian; bổ sung câu lệnh trước khi chốt.");
  return VietnameseWishes.Validate(local with{Questions=questions.Distinct().ToArray(),Engine="RULES_AND_AI_SCHEMA_CHECK"},data);
 }
 public const string Schema="""
 {"type":"object","properties":{"requests":{"type":"array","items":{"type":"object","properties":{"teacherToken":{"type":"string"},"kind":{"type":"string","enum":["UNAVAILABLE","LATE_ARRIVAL"]},"weeks":{"type":"array","items":{"type":"integer"}},"days":{"type":"array","items":{"type":"integer"}},"sessions":{"type":"array","items":{"type":"string","enum":["AM","PM"]}},"periods":{"type":"array","items":{"type":"integer"}},"priority":{"type":"string","enum":["HARD","PREFERENCE","UNSPECIFIED"]},"exceptDays":{"type":"array","items":{"type":"integer"}}},"required":["teacherToken","kind","weeks","days","sessions","periods","priority","exceptDays"],"additionalProperties":false}},"needsClarification":{"type":"boolean"}},"required":["requests","needsClarification"],"additionalProperties":false}
 """;
}
