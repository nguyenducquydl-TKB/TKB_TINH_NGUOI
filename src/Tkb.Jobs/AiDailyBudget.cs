using System.Globalization;
using System.Text.Json;
namespace Tkb.Web.Security;

// Single-host CONTEST_FREE quota, shared across processes through an exclusive file lock.
// Reserve before HTTP; failed requests consume quota. Corrupt/locked storage fails closed.
public static class AiDailyBudget
{
    public sealed record Counter(string Day,int Used);
    public static void Reserve(IConfiguration config)
    {
        int limit=config.GetValue<int>("Ai:MaxCallsPerDay");
        if(limit is <1 or >1000)throw new InvalidDataException("AI đang tắt hạn mức hoặc đã hết hạn mức. Hãy dùng biểu mẫu thủ công.");
        string root=config["Storage:PrivateRoot"]??"";
        if(!Path.IsPathFullyQualified(root))throw new InvalidDataException("Chưa cấu hình kho hạn mức AI. Hãy dùng biểu mẫu thủ công.");
        try{
            Directory.CreateDirectory(root);
            for(var d=new DirectoryInfo(root);d!=null;d=d.Parent)if(d.LinkTarget!=null)throw new IOException();
            var path=Path.Combine(root,"ai-daily-budget.json");
            if(File.Exists(path)&&new FileInfo(path).LinkTarget!=null)throw new IOException();
            using var file=new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            if(file.Length>1024)throw new IOException();
            string today=DateTime.UtcNow.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);int used=0;
            if(file.Length>0){
                var old=JsonSerializer.Deserialize<Counter>(file)??throw new IOException();
                if(!DateTime.TryParseExact(old.Day,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _)||string.CompareOrdinal(old.Day,today)>0||old.Used<0)throw new IOException();
                if(old.Day==today)used=old.Used;
            }
            if(used>=limit)throw new InvalidDataException("Đã hết hạn mức AI trong ngày UTC. Hãy dùng biểu mẫu thủ công.");
            file.Position=0;JsonSerializer.Serialize(file,new Counter(today,used+1));file.SetLength(file.Position);file.Flush(true);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){throw new InvalidDataException("Kho hạn mức AI đang bận hoặc chưa hợp lệ. Hãy dùng biểu mẫu thủ công.");}
    }
}
