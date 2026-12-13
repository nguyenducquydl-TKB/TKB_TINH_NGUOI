using System.Text.Json;
using System.Globalization;
namespace Tkb.Data;
// Validator for the explicitly supported keywords of the bundled, closed schema only.
// No remote schema resolution or user-supplied schema execution.
public static class CommandSchema {
 public static void ValidateSubmission(string json){
  using var input=JsonDocument.Parse(json);using var stream=typeof(CommandSchema).Assembly.GetManifestResourceStream("Tkb.Contracts.CommandSubmission.schema.json")??throw new InvalidOperationException("Missing command schema.");using var schema=JsonDocument.Parse(stream);Check(input.RootElement,schema.RootElement,"$");
 }
 static void Check(JsonElement v,JsonElement s,string path){
  void Fail()=>throw new InvalidDataException("JSON không khớp schema tại "+path+"; kiểm tra trường và kiểu dữ liệu.");
  bool Type(string? t)=>t switch{"object"=>v.ValueKind==JsonValueKind.Object,"array"=>v.ValueKind==JsonValueKind.Array,"string"=>v.ValueKind==JsonValueKind.String,"integer"=>v.ValueKind==JsonValueKind.Number&&v.TryGetInt64(out _),"boolean"=>v.ValueKind is JsonValueKind.True or JsonValueKind.False,"null"=>v.ValueKind==JsonValueKind.Null,_=>false};
  if(s.TryGetProperty("type",out var type)&&!(type.ValueKind==JsonValueKind.Array?type.EnumerateArray().Any(t=>Type(t.GetString())):Type(type.GetString())))Fail();
  if(s.TryGetProperty("const",out var constant)&&!JsonElement.DeepEquals(constant,v))Fail();
  if(v.ValueKind==JsonValueKind.Null)return;
  if(s.TryGetProperty("enum",out var options)&&!options.EnumerateArray().Any(o=>JsonElement.DeepEquals(o,v)))Fail();
  if(v.ValueKind==JsonValueKind.Object){var props=s.GetProperty("properties");var names=v.EnumerateObject().Select(p=>p.Name).ToArray();if(names.Distinct().Count()!=names.Length)Fail();if(s.TryGetProperty("required",out var required)&&required.EnumerateArray().Any(r=>!v.TryGetProperty(r.GetString()!,out _)))Fail();foreach(var p in v.EnumerateObject()){if(props.TryGetProperty(p.Name,out var child))Check(p.Value,child,path+"."+p.Name);else if(s.TryGetProperty("additionalProperties",out var extra)&&extra.ValueKind==JsonValueKind.False)Fail();}}
  if(v.ValueKind==JsonValueKind.Array){if(s.TryGetProperty("maxItems",out var max)&&v.GetArrayLength()>max.GetInt32())Fail();int i=0;foreach(var a in v.EnumerateArray())Check(a,s.GetProperty("items"),path+"["+i+++"]");}
  if(v.ValueKind==JsonValueKind.String){var text=v.GetString()!;if(s.TryGetProperty("minLength",out var min)&&text.Length<min.GetInt32()||s.TryGetProperty("maxLength",out var max)&&text.Length>max.GetInt32())Fail();if(s.TryGetProperty("format",out var format)){if(format.GetString()=="uuid"&&!Guid.TryParseExact(text,"D",out _))Fail();if(format.GetString()=="date"&&!DateOnly.TryParseExact(text,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _))Fail();}}
  if(v.ValueKind==JsonValueKind.Number&&(s.TryGetProperty("minimum",out var minimum)&&v.GetDouble()<minimum.GetDouble()||s.TryGetProperty("maximum",out var maximum)&&v.GetDouble()>maximum.GetDouble()))Fail();
 }
}
