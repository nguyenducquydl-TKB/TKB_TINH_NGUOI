using System.Security.Claims;
using Tkb.Data;
using Tkb.Engine;
using Tkb.Security;

namespace Tkb.Web.Security;

public sealed class SchoolPolicySetupService(SimpleAccessService owner, DataPipeline pipeline,
    IConfiguration configuration, SchoolConfigurations schools)
{
    string FileFor(Guid tenant)
    {
        var root = configuration["Engine:SchoolConfigRoot"];
        if (root is null || !Path.IsPathFullyQualified(root)) throw new InvalidDataException("Chưa thiết lập thư mục cấu hình trường.");
        var directory = Directory.CreateDirectory(root);
        for (var parent = directory; parent != null; parent = parent.Parent)
            if (parent.LinkTarget != null) throw new AccessDeniedException();
        return Path.Combine(root, tenant.ToString("N") + ".json");
    }

    static string Signature(SchoolConfiguration policy) =>
        DataJson.Hash(DataJson.Write(policy with { SetupSignature = null }));

    static bool CanRefresh(SchoolConfiguration school, NormalizedData data) =>
        school.SetupSignature != null && school.SetupSignature == Signature(school) &&
        (school.SetupDatasetHash != data.NormalizedHash || data.Activities.Length>0 && school.ActivityRosterReviewed!=true);

    public async Task<bool> NeedsSetup(ClaimsPrincipal user)
    {
        var tenant = await owner.OwnerTenant(user);
        var path = FileFor(tenant);
        if (!File.Exists(path)) return true;
        var current = await pipeline.Current(user);
        if (current == null) return false;
        var previous = await schools.Snapshot(tenant);
        return CanRefresh(previous, current.Data);
    }
    public static SchoolConfiguration Build(Guid tenant, NormalizedData data, string year, string term, IReadOnlyDictionary<string,string[]>? participants=null, int morningEnd=5, int afternoonStart=1)
    {
        if (!data.Ready || data.Lessons.Length == 0) throw new InvalidDataException("Cần lịch đã nhập và đối chiếu đủ hai nguồn.");
        if (data.Lessons.Any(l => !string.IsNullOrEmpty(l.RoomId)))
            throw new InvalidDataException("Lịch có khai báo phòng. Cần cấu hình phòng của trường trước khi tìm.");
        var protectedTeachers=participants??new Dictionary<string,string[]>();
        if(!data.Activities.Select(a=>a.ActivityId).ToHashSet().SetEquals(protectedTeachers.Keys))
            throw new InvalidDataException("Xác nhận danh sách tham gia của từng hoạt động.");
        foreach(var a in data.Activities){
            var ids=protectedTeachers[a.ActivityId];
            if(ids==null || ids.Distinct().Count()!=ids.Length || ids.Any(id=>!data.Teachers.Any(t=>t.Id==id) || data.Lessons.Any(l=>l.TeacherId==id&&l.Week==a.Week&&l.Day==a.Day&&l.Session==a.Session&&l.Period==a.Period)))
                throw new InvalidDataException("Danh sách tham gia có mã lạ, trùng hoặc giáo viên đang dạy cùng giờ.");
        }
        var policy = new SchoolConfiguration {
            TenantId = tenant, Acknowledged = true, ActivityRosterReviewed=true, MorningLastPeriod=morningEnd, AfternoonFirstPeriod=afternoonStart, AcademicYear = year, Term = term,
            PreserveEveryBlank = true, ProtectAdjacentPairs = true, MaxSubjectPerClassSession = null,
            RoomsNotRequired = true, ResourcesNotRequired = true, TravelNotRequired = true,
            SharedEventsNotRequired = data.Activities.Length == 0,
            ActivityParticipants = data.Activities.Select(a => new ActivityParticipation(a.ActivityId, protectedTeachers[a.ActivityId], true)).ToArray(),
            Bans = data.Activities.SelectMany(a => a.ClassIds.Select(id => new SlotBan("CLASS", id, new(a.Day,a.Session,a.Period)))
                .Concat(protectedTeachers[a.ActivityId].Select(id => new SlotBan("TEACHER", id, new(a.Day,a.Session,a.Period))))).Distinct().ToArray(),
            ReviewedSourceHash = data.SourceHash, ReviewedScope = data.Scope
        };
        var issues = SchoolVerifier.Configuration(data, policy, tenant);
        if (issues.Length > 0) throw new InvalidDataException(issues[0].Message);
        return policy;
    }

    public async Task Initialize(ClaimsPrincipal user, Guid datasetId, string year, string term, IReadOnlyDictionary<string,string[]>? participants=null, int morningEnd=5, int afternoonStart=1)
    {
        var tenant = await owner.OwnerTenant(user);
        var path = FileFor(tenant);
        var imported = await pipeline.Load(user, datasetId);
        using var writeLock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var previous = File.Exists(path) ? await schools.Snapshot(tenant) : null;
        if (previous != null && !CanRefresh(previous, imported.Data))
            throw new InvalidDataException("Trường đã có cấu hình cho lịch hiện hành hoặc có quy tắc riêng. Tải lại trang.");
        var policy = Build(tenant, imported.Data, year, term, participants,morningEnd,afternoonStart) with {
            Version = checked((previous?.Version ?? 0) + 1), SetupDatasetHash = imported.Data.NormalizedHash
        };
        policy = policy with { SetupSignature = Signature(policy) };
        var json = DataJson.Write(policy);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > 256 * 1024)
            throw new InvalidDataException("Cấu hình vượt giới hạn dung lượng của trường.");
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, Guid.NewGuid().ToString("N") + ".tmp");
        try {
            await File.WriteAllTextAsync(temporary, json);
            await owner.OwnerTenant(user);
            await pipeline.Load(user, datasetId);
            try { File.Move(temporary, path, overwrite: previous != null); }
            catch (IOException) when (File.Exists(path)) { throw new InvalidDataException("Trường đã có cấu hình. Tải lại trang để dùng phiên hiện hành."); }
            await schools.Load(user, Feature.Import);
        }
        finally { File.Delete(temporary); }
    }
}
