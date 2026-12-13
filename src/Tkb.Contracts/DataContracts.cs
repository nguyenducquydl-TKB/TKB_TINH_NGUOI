using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Tkb.Data;
public static class WorkbookTextLimits
{
    public static int ForSheet(string name) => name is "TONG_QUAN" or "LENH_DA_CHOT" or "KIEM_DINH" or "CONG_THUC" ? 32767 : 256;
}
public static class DataJson {
 public static JsonSerializerOptions Options {get;}=CreateOptions();
 static JsonSerializerOptions CreateOptions(){var o=new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,PropertyNameCaseInsensitive=false,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow};o.MakeReadOnly(populateMissingResolver:true);return o;}
 public static string Write<T>(T value)=>JsonSerializer.Serialize(value,Options);
 public static T Read<T>(string value)=>JsonSerializer.Deserialize<T>(value,Options)??throw new InvalidDataException("JSON rỗng.");
 public static string Hash(string value)=>Hash(Encoding.UTF8.GetBytes(value));
 public static string Hash(byte[] value)=>Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();
}
public sealed record DataIssue(string Code,string Sheet,string Cell,string Cause,string Fix){public string Value {get;init;}="";}
public sealed record SheetInfo(string Name,string[] Headers);
public sealed record SheetMapping(string Sheet,Dictionary<string,string> Columns);
public sealed record ImportScope(string[] TeacherIds,string[] ClassIds,int[] Weeks,bool CompleteAcknowledged);
public sealed record IdentityDecision(string Sheet,string Cell,string SourceValue,string TargetId,bool Confirmed);
public sealed record ImportMapping(SheetMapping Teachers,SheetMapping Classes,ImportScope Scope,bool Confirmed){
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public Dictionary<string,string>? DayDecisions {get;init;}
 public IdentityDecision[] IdentityDecisions {get;init;}=[];
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public string? Layout {get;init;}
}
public sealed record DataEntity(string Id,string Name);
public sealed record NormalizedLesson(string LessonId,string SourceKey,string TeacherId,string ClassId,string SubjectId,int Week,int Day,string Session,int Period,string RoomId,bool Locked,string TeacherCell,string ClassCell);
public sealed record SourceActivity(string ActivityId,string Label,int Week,int Day,string Session,int Period,string[] ClassIds,string[] SourceCells);
public sealed record SourceRestrictedCell(string ClassId,int Week,int Day,string Session,int Period,string State,string SourceCell)
{
 public const string Sheet="MIEN_O_LOP";
 public static string[] Columns=>["ClassId","Tuần","Thứ","Buổi","Tiết","Trạng thái","Ô nguồn"];
 public string[] Values()=>[ClassId,Week.ToString(System.Globalization.CultureInfo.InvariantCulture),Day.ToString(System.Globalization.CultureInfo.InvariantCulture),Session,Period.ToString(System.Globalization.CultureInfo.InvariantCulture),State,SourceCell];
}
public sealed record NormalizedData(string Schema,string SourceHash,string MappingHash,string NormalizedHash,DataEntity[] Teachers,DataEntity[] Classes,DataEntity[] Subjects,NormalizedLesson[] Lessons,DataIssue[] Issues,ImportScope Scope) {
 public string AcademicYear {get;init;}="";
 public string Semester {get;init;}="";
 public string[] ImportNotes {get;init;}=[];
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public SourceRestrictedCell[]? RestrictedCells {get;init;}
 public bool SourceBlocks(string cl,int week,int day,string session,int period)=>RestrictedCells?.Any(c=>c.ClassId==cl&&c.Week==week&&c.Day==day&&c.Session==session&&c.Period==period)==true;
 public string BindSourceCells(string hash)=>RestrictedCells is {Length:>0}?DataJson.Hash(hash+"|source-cells.v1|"+DataJson.Write(RestrictedCells.OrderBy(c=>c.ClassId,StringComparer.Ordinal).ThenBy(c=>c.Week).ThenBy(c=>c.Day).ThenBy(c=>c.Session,StringComparer.Ordinal).ThenBy(c=>c.Period).ToArray())):hash;
 public SourceActivity[] Activities {get;init;}=[];
 public bool Ready=>Issues.Length==0&&Lessons.Length>0&&Scope.CompleteAcknowledged;
}
public sealed record WishRequest(string TeacherId,string Kind,int[] Weeks,int[] Days,string[] Sessions,int[] Periods,string Priority,int[] ExceptDays);
public sealed record WishDraft(string Schema,string DatasetHash,WishRequest[] Requests,string[] Questions,string Engine) {public bool CanConfirm=>Requests.Length>0&&Questions.Length==0;}
