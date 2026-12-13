using System.Security.Claims;
using Tkb.Data;
using Microsoft.EntityFrameworkCore;
using Tkb.Engine;
using Tkb.Security;
namespace Tkb.Web.Security;

// Server-owned, versioned files in a private directory; no client-selected file paths.
public sealed class SchoolConfigurations(IConfiguration config, TenantResources resources,IDbContextFactory<SecurityDb> factory)
{
    public async Task<SchoolConfiguration> Load(ClaimsPrincipal p, Feature feature=Feature.Search)
    {
        var g = await resources.Require(p, feature);
        var school=await Snapshot(g.TenantId);
        return await Observe(g,school);
    }
    public async Task<SchoolConfiguration> Snapshot(Guid tenant){
        var root = config["Engine:SchoolConfigRoot"];
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root)) throw new AccessDeniedException("Chưa cấu hình trường cho bộ tìm. Quản trị cần xác nhận miền giờ, luật và ngưỡng cá nhân.");
        var path = Path.Combine(root, tenant.ToString("N") + ".json");
        if (!File.Exists(path) || new FileInfo(path).Length > 256 * 1024) throw new AccessDeniedException("Thiếu cấu hình trường hợp lệ cho bộ tìm.");
        for (var d = new FileInfo(path) as FileSystemInfo; d != null; d = d is FileInfo f ? f.Directory : ((DirectoryInfo)d).Parent)
            if (d.LinkTarget != null) throw new AccessDeniedException();
        var school = DataJson.Read<SchoolConfiguration>(await File.ReadAllTextAsync(path));
        if (school.TenantId != tenant || !school.Acknowledged || school.Version < 1) throw new AccessDeniedException("Cấu hình trường chưa được xác nhận hoặc sai mã trường.");
        return school;
    }
    async Task<SchoolConfiguration> Observe(AccessGrant g,SchoolConfiguration school){
        await using var db=await factory.CreateDbContextAsync();
        var known=await db.DataVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.TenantId==g.TenantId)??throw new AccessDeniedException("Trường chưa có phiên dữ liệu để kiểm tra cấu hình.");
        if(known.PolicyHash==school.Hash&&known.PolicyVersion==school.Version)return school;
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var current=await db.DataVersions.SingleAsync(v=>v.TenantId==g.TenantId);
        if(school.Version<current.PolicyVersion||(school.Version==current.PolicyVersion&&school.Hash!=current.PolicyHash))throw new AccessDeniedException("Cấu hình không được lùi phiên bản hoặc đổi nội dung mà giữ nguyên phiên bản. Tăng version, sau đó chốt lại lệnh.");
        if(current.PolicyHash!=school.Hash){
            current.PolicyHash=school.Hash;current.PolicyVersion=school.Version;current.Revision++;
            foreach(var job in await db.SearchJobs.Where(j=>j.TenantId==g.TenantId&&(j.State=="QUEUED"||j.State=="RUNNING")).ToListAsync())job.State="STALE";
            db.AuditLogs.Add(new(){ActorId=g.UserId,TenantId=g.TenantId,Action="OBSERVE_SERVER_SCHOOL_CONFIG",Target=g.TenantId.ToString(),Before=known.PolicyHash,After=school.Hash,Reason="Server file version observed; actor is observer, not asserted as config author"});
            await db.SaveChangesAsync();
        }
        await tx.CommitAsync();return school;
    }
}
