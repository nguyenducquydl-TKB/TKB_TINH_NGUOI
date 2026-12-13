using System.Reflection;
using System.Text.Json;
namespace Tkb.Design.Components;
// Single source of truth: embedded wwwroot/brand/brand-assets.json; no business/session state.
public static class BrandAssets
{
 public static string Json {get;}=Read();
 private static readonly JsonDocument Manifest=JsonDocument.Parse(Json);
 public static string Default=>Manifest.RootElement.GetProperty("approved").GetString() ?? Manifest.RootElement.GetProperty("previewDefault").GetString()!;
 public static string Name=>Manifest.RootElement.GetProperty("name").GetString()!;
 public static string Asset(string variant,string theme,string kind="mark")=>"_content/Tkb.Design/"+Manifest.RootElement.GetProperty("variants").GetProperty(variant).GetProperty(theme).GetProperty(kind).GetString();
 private static string Read(){using var stream=typeof(BrandAssets).Assembly.GetManifestResourceStream("Tkb.BrandAssets")!;using var reader=new StreamReader(stream);return reader.ReadToEnd();}
}
