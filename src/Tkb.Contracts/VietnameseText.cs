using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
namespace Tkb.Data;
public static class VietnameseText
{
    public static string Normalize(string? text)
    {
        var chars=(text??"").Normalize(NormalizationForm.FormD).Where(c=>CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark).ToArray();
        return Regex.Replace(new string(chars).Normalize(NormalizationForm.FormC).Replace('đ','d').Replace('Đ','D').ToLowerInvariant(),@"\s+"," ").Trim();
    }
}
