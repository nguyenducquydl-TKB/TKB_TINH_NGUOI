using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
namespace Tkb.Security;

public enum Feature { Import, Search, Wishes, ReadSchedule, DownloadReview, ReadPlans, EditPlans, ReviewPlans, ApplyPlans, ExportPlans }
public sealed class ContestOptions {
 public string Plan {get;set;}="CONTEST_FREE";
 public bool DataIntegrationReviewed {get;set;}=false;
 public bool SuggestionsOnly {get;set;}
 public bool OfficialWorkflowReviewed {get;set;}=false;
 public DateTimeOffset? ExpiresAt {get;set;}
 public string[] Features {get;set;}=Enum.GetNames<Feature>();
 public const int MaxUploadBytes=8*1024*1024, MaxSearchSeconds=600, MaxSearchNodes=1000000, MaxJobsPerDay=30;
 public void Require(Feature feature){if(Plan!="CONTEST_FREE"||!DataIntegrationReviewed||ExpiresAt<=DateTimeOffset.UtcNow||!Features.Contains(feature.ToString(),StringComparer.Ordinal))throw new AccessDeniedException("Tính năng chưa được mở hoặc gói dự thi đã hết hạn. Liên hệ quản trị.");}
}
public sealed class TenantDataVersion { public Guid TenantId {get;set;} public long Revision {get;set;} public Guid? ActiveDatasetId {get;set;} public string PolicyHash {get;set;}="";public long PolicyVersion {get;set;} }
public enum ResourceKind { Schedule, Wish, ReviewExcel }
public sealed class TenantResource {
 public Guid Id {get;set;}=Guid.NewGuid(); public Guid TenantId {get;set;} public Guid? ParentId {get;set;}
 public long DataRevision {get;set;} public ResourceKind Kind {get;set;} public string TeacherCode {get;set;}="";
 // Operational constraints only. Never put personal circumstances here.
 public string OperationalData {get;set;}="";
}
public sealed class PrivateWishReason {public Guid ResourceId {get;set;} public Guid TenantId {get;set;} public Guid OwnerUserId {get;set;} public string Reason {get;set;}="";}
public sealed class SearchJob {
 public Guid Id {get;set;}=Guid.NewGuid();public Guid TenantId {get;set;}public Guid UserId {get;set;}public Guid SessionId {get;set;}
 public Guid MembershipId {get;set;}public long MembershipRevision {get;set;}public long DataRevision {get;set;}
 public Guid RequestId {get;set;}public DateTimeOffset CreatedAt {get;set;}=DateTimeOffset.UtcNow;public string Day {get;set;}="";
 public string Phase {get;set;}="QUEUED";
 public string State {get;set;}="RUNNING";public int Nodes {get;set;}
 public long CreatedUtcTicks {get;set;}=DateTimeOffset.UtcNow.UtcTicks;public long StartedUtcTicks {get;set;}public long FinishedUtcTicks {get;set;}public long HeartbeatUtcTicks {get;set;}
 public long DeadlineUtcTicks {get;set;}
 public long EffectiveDeadline()=>DeadlineUtcTicks>0?DeadlineUtcTicks:CreatedUtcTicks+TimeSpan.FromSeconds(30).Ticks;
 public Guid WorkerToken {get;set;}public bool StopRequested {get;set;}public double ElapsedSeconds {get;set;}public int FeasibleCount {get;set;}public int Depth {get;set;}
 public string PolicyHash {get;set;}="";public string InputHash {get;set;}="";public string InputProtected {get;set;}="";public string ResultProtected {get;set;}="";

}
public sealed record ResourceView(Guid Id,ResourceKind Kind,string OperationalData);
public sealed class SearchWorkerLease { public int Id {get;set;}=1;public Guid Token {get;set;}public Guid? JobId {get;set;}public long ExpiresUtcTicks {get;set;} }
public sealed record JobView(Guid Id,string State,int Nodes,double ElapsedSeconds=0,double QueuedSeconds=0,int FeasibleCount=0,int Depth=0,bool StopRequested=false,bool WorkerConnected=true,string Phase="QUEUED");
public sealed class TenantResources(IDbContextFactory<SecurityDb> factory,AccessService access,ContestOptions plan) {
 static ClaimsPrincipal Principal(SearchJob j)=>new(new ClaimsIdentity(new[]{new Claim("uid",j.UserId.ToString()),new Claim("sid",j.SessionId.ToString())},"worker"));
 public async Task<AccessGrant> Require(ClaimsPrincipal p,Feature f){plan.Require(f);return await access.Require(p,f switch{Feature.ReadPlans or Feature.ExportPlans=>Permission.ReadPlans,Feature.EditPlans=>Permission.SubmitPlan,Feature.ReviewPlans=>Permission.DecidePlan,Feature.ApplyPlans=>Permission.ApplyPlan,Feature.Import=>Permission.Import,Feature.Search or Feature.DownloadReview=>Permission.Search,Feature.Wishes=>Permission.SendWish,_=>Permission.ReadOwnTimetable});}
 public async Task<long> CurrentRevision(ClaimsPrincipal p){var g=await Require(p,Feature.Search);await using var db=await factory.CreateDbContextAsync();return await db.DataVersions.Where(v=>v.TenantId==g.TenantId).Select(v=>v.Revision).SingleAsync();}
 public async Task ValidateInput(ClaimsPrincipal p,long expectedVersion,Guid? expectedDatasetId=null){var g=await Require(p,Feature.Search);await using var db=await factory.CreateDbContextAsync();if(!await db.DataVersions.AnyAsync(x=>x.TenantId==g.TenantId&&x.Revision==expectedVersion&&(!expectedDatasetId.HasValue||x.ActiveDatasetId==expectedDatasetId)))throw new AccessDeniedException("Dữ liệu đã thay đổi. Nhập và kiểm tra lại.");}
 public async Task<ResourceView> Read(ClaimsPrincipal p,Guid id,ResourceKind kind){
  var g=await Require(p,kind switch{ResourceKind.Wish=>Feature.Wishes,ResourceKind.Schedule=>Feature.ReadSchedule,_=>Feature.DownloadReview});
  await using var db=await factory.CreateDbContextAsync();
  var r=await db.Resources.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id&&x.TenantId==g.TenantId&&x.Kind==kind)??throw new AccessDeniedException();
  if(kind!=ResourceKind.ReviewExcel&&r.TeacherCode!=g.TeacherCode)throw new AccessDeniedException();
  var version=await db.DataVersions.SingleOrDefaultAsync(x=>x.TenantId==g.TenantId);
  if(version==null||r.DataRevision!=version.Revision)throw new AccessDeniedException("Dữ liệu đã thay đổi; kết quả cũ không còn hiệu lực.");
  if(r.ParentId is Guid parent&&!await db.Resources.AnyAsync(x=>x.Id==parent&&x.TenantId==g.TenantId&&x.DataRevision==version.Revision))throw new AccessDeniedException();
  return new(r.Id,r.Kind,r.OperationalData);
 }
 public async Task<string> PrivateReason(ClaimsPrincipal p,Guid id){
  await Read(p,id,ResourceKind.Wish);var g=await Require(p,Feature.Wishes);await using var db=await factory.CreateDbContextAsync();
  return await db.PrivateReasons.Where(x=>x.ResourceId==id&&x.TenantId==g.TenantId&&x.OwnerUserId==g.UserId).Select(x=>x.Reason).SingleOrDefaultAsync()??throw new AccessDeniedException();
 }
 // Imported files and changed operational inputs must call this before publishing any replacement data.
 public async Task<long> Invalidate(ClaimsPrincipal p){
  var g=await Require(p,Feature.Import);await using var db=await factory.CreateDbContextAsync();await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
  var v=await db.DataVersions.SingleOrDefaultAsync(x=>x.TenantId==g.TenantId);if(v==null){v=new(){TenantId=g.TenantId};db.DataVersions.Add(v);}v.Revision++;
  foreach(var j in await db.SearchJobs.Where(x=>x.TenantId==g.TenantId&&(x.State=="RUNNING"||x.State=="QUEUED")).ToListAsync())j.State="STALE";
  await db.SaveChangesAsync();await tx.CommitAsync();return v.Revision;
 }
 public async Task<SearchJob> Start(ClaimsPrincipal p,Guid requestId,long expectedVersion,bool queued=false,long? deadlineUtcTicks=null){
  if(requestId==Guid.Empty)throw new AccessDeniedException();var g=await Require(p,Feature.Search);
  await using var db=await factory.CreateDbContextAsync();await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
  var version=await db.DataVersions.SingleOrDefaultAsync(x=>x.TenantId==g.TenantId)??throw new AccessDeniedException("Chưa có dữ liệu đã kiểm tra.");
  if(version.Revision!=expectedVersion)throw new AccessDeniedException("Dữ liệu đầu vào đã cũ. Nhập và kiểm tra lại.");
  var repeated=await db.SearchJobs.SingleOrDefaultAsync(x=>x.TenantId==g.TenantId&&x.UserId==g.UserId&&x.RequestId==requestId);
  if(repeated!=null){if(repeated.SessionId!=g.SessionId||repeated.MembershipRevision!=g.Revision||repeated.DataRevision!=version.Revision)throw new AccessDeniedException();return repeated;}
  var now=DateTimeOffset.UtcNow;var day=now.UtcDateTime.ToString("yyyy-MM-dd");
  var running=await db.SearchJobs.Where(x=>x.TenantId==g.TenantId&&(x.State=="RUNNING"||x.State=="QUEUED")).ToListAsync();
  foreach(var old in running){if(now.UtcTicks>=old.EffectiveDeadline()){old.State=old.StopRequested?"STOPPED":"TIMEOUT";old.FinishedUtcTicks=now.UtcTicks;}else throw new AccessDeniedException("Mỗi trường chỉ chạy một lượt cùng lúc.");}
  if(await db.SearchJobs.CountAsync(x=>x.TenantId==g.TenantId&&x.Day==day)>=ContestOptions.MaxJobsPerDay)throw new AccessDeniedException("Đã dùng hết 30 lượt tìm trong ngày UTC.");
  await db.SaveChangesAsync(); // Release expired active slot before inserting under the same transaction.
  var job=new SearchJob{DeadlineUtcTicks=Math.Min(deadlineUtcTicks??now.AddSeconds(30).UtcTicks,now.AddSeconds(ContestOptions.MaxSearchSeconds).UtcTicks),TenantId=g.TenantId,UserId=g.UserId,SessionId=g.SessionId,MembershipId=g.MembershipId,MembershipRevision=g.Revision,DataRevision=version.Revision,RequestId=requestId,Day=day,State=queued?"QUEUED":"RUNNING"};db.SearchJobs.Add(job);await db.SaveChangesAsync();await tx.CommitAsync();return job;
 }
 async Task ValidateJob(SearchJob j){var g=await Require(Principal(j),Feature.Search);await using var db=await factory.CreateDbContextAsync();if(g.TenantId!=j.TenantId||g.MembershipId!=j.MembershipId||g.Revision!=j.MembershipRevision||!await db.DataVersions.AnyAsync(x=>x.TenantId==j.TenantId&&x.Revision==j.DataRevision))throw new AccessDeniedException("Job đã mất quyền hoặc dữ liệu đã thay đổi.");}
 public async Task<JobView> Progress(ClaimsPrincipal p,Guid id){var g=await Require(p,Feature.Search);await using var db=await factory.CreateDbContextAsync();var j=await db.SearchJobs.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id&&x.TenantId==g.TenantId&&x.UserId==g.UserId&&x.SessionId==g.SessionId)??throw new AccessDeniedException();await ValidateJob(j);return new(j.Id,j.InputProtected==""&&j.State=="RUNNING"&&DateTimeOffset.UtcNow.UtcTicks>=j.EffectiveDeadline()?"TIMEOUT":j.StopRequested&&j.State=="RUNNING"?"STOPPING":j.State,j.Nodes,j.ElapsedSeconds,Math.Max(0,TimeSpan.FromTicks((j.StartedUtcTicks==0?DateTimeOffset.UtcNow.UtcTicks:j.StartedUtcTicks)-j.CreatedUtcTicks).TotalSeconds),j.FeasibleCount,j.Depth,j.StopRequested,j.State!="RUNNING"||DateTimeOffset.UtcNow.UtcTicks-j.HeartbeatUtcTicks<TimeSpan.FromSeconds(45).Ticks,j.Phase);}
 public async Task WorkerCheck(Guid id){await using var db=await factory.CreateDbContextAsync();var j=await db.SearchJobs.AsNoTracking().SingleAsync(x=>x.Id==id);await ValidateJob(j);if(j.State!="RUNNING"||j.StopRequested||DateTimeOffset.UtcNow.UtcTicks>=j.EffectiveDeadline())throw new AccessDeniedException("Job đã dừng hoặc hết ngân sách.");}
 public async Task Finish(ClaimsPrincipal p,Guid id,string state,int nodes){if(state is not("CANDIDATE" or "STOPPED" or "TIMEOUT" or "NO_RESULT" or "ERROR"))throw new ArgumentException();await Progress(p,id);await using var db=await factory.CreateDbContextAsync();var j=await db.SearchJobs.SingleAsync(x=>x.Id==id);if(j.State!="RUNNING")return;j.State=DateTimeOffset.UtcNow.UtcTicks>=j.EffectiveDeadline()?"TIMEOUT":state;j.Nodes=Math.Clamp(nodes,0,ContestOptions.MaxSearchNodes);await db.SaveChangesAsync();}
}
