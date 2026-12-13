using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Tkb.Data;
using Tkb.Security;
namespace Tkb.Web.Security;
public sealed record ImportedVersion(Guid Id,long Revision,NormalizedData Data);
public sealed record CommandVersion(Guid Id,long Revision,string Hash,bool Confirmed,WishDraft Draft);
public sealed class DataPipeline(IDbContextFactory<SecurityDb> factory,TenantResources resources,IConfiguration config,WishAi ai){
 string DirectoryFor(Guid tenant,Guid id){var root=config["Storage:PrivateRoot"]??throw new AccessDeniedException("Kho tệp riêng chưa cấu hình.");if(!Path.IsPathFullyQualified(root))throw new AccessDeniedException();var path=Path.Combine(root,tenant.ToString("N"),"datasets",id.ToString("N"));Directory.CreateDirectory(path);for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)if(d.LinkTarget!=null)throw new AccessDeniedException();return path;}
 static async Task WriteNew(string path,byte[] bytes){await using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);await stream.WriteAsync(bytes);await stream.FlushAsync();}
 public async Task<ImportedVersion> Import(ClaimsPrincipal p,byte[] original,string filename,ImportMapping map){
  var g=await resources.Require(p,Feature.Import);if(!filename.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase)||original.Length>ContestOptions.MaxUploadBytes)throw new InvalidDataException("Chỉ hỗ trợ .xlsx tối đa 8 MiB; không chạy macro.");
  // Parse into staging before changing the active baseline or cancelling a confirmed job.
  map=map with{Teachers=map.Teachers with{Columns=map.Teachers.Columns.OrderBy(p=>p.Key,StringComparer.Ordinal).ToDictionary(p=>p.Key,p=>p.Value)},Classes=map.Classes with{Columns=map.Classes.Columns.OrderBy(p=>p.Key,StringComparer.Ordinal).ToDictionary(p=>p.Key,p=>p.Value)},Scope=map.Scope with{TeacherIds=map.Scope.TeacherIds.Distinct().Order().ToArray(),ClassIds=map.Scope.ClassIds.Distinct().Order().ToArray(),Weeks=map.Scope.Weeks.Distinct().Order().ToArray()},IdentityDecisions=map.IdentityDecisions.OrderBy(d=>d.Sheet).ThenBy(d=>d.Cell).ToArray()};
  string mappingJson=DataJson.Write(map),sourceHash=DataJson.Hash(original);
  string adapterVersion=MatrixTimetableImport.Selected(map)?MatrixTimetableImport.Version:NormalizedAdapter.Version;
  string importIdentity=DataJson.Hash(sourceHash+"|"+adapterVersion+"|"+mappingJson);long expectedRevision;
  await using(var lookup=await factory.CreateDbContextAsync()){
   expectedRevision=(await lookup.DataVersions.AsNoTracking().SingleOrDefaultAsync(x=>x.TenantId==g.TenantId))?.Revision??0;
   var same=await lookup.Datasets.AsNoTracking().Where(x=>x.TenantId==g.TenantId&&x.ImportIdentity==importIdentity&&x.Ready).FirstOrDefaultAsync();
   if(same!=null){var active=await lookup.DataVersions.SingleAsync(x=>x.TenantId==g.TenantId);if(active.ActiveDatasetId==same.Id)return new(same.Id,active.Revision,DataJson.Read<NormalizedData>(same.Json));throw new AccessDeniedException("Tệp/mẫu/phạm vi đã commit ở phiên cũ. Không nhập trùng hoặc tự quay lui lịch; dùng quy trình phiên bản.");}
  }
  NormalizedData data;try{data=NormalizedExcel.Read(original,map);}catch(Exception e)when(e is InvalidDataException or System.Xml.XmlException or ArgumentException or KeyNotFoundException){var where=System.Text.RegularExpressions.Regex.Match(e.Message,@"^(.+)!([A-Z]+[0-9]+):");data=new("tkb.normalized.v1",sourceHash,DataJson.Hash(mappingJson),"",[],[],[],[],[new("FORMAT",where.Success?where.Groups[1].Value:"Workbook",where.Success?where.Groups[2].Value:"A1",where.Success?e.Message[where.Length..].Trim():"Workbook không đọc được hoặc định dạng chưa hỗ trợ.","Dùng .xlsx dạng mỗi dòng một tiết; xem đặc tả nhập. Không tự đoán ô.")],map.Scope);}
  long revision=0;
  var record=new DatasetRecord{TenantId=g.TenantId,CreatedBy=g.UserId,Revision=revision,Json=DataJson.Write(data),MappingJson=mappingJson,SourceHash=data.SourceHash,NormalizedHash=data.NormalizedHash,Ready=data.Ready,AdapterVersion=adapterVersion,ImportIdentity=data.Ready?importIdentity:null};var dir=DirectoryFor(g.TenantId,record.Id);
  await WriteNew(Path.Combine(dir,"original.xlsx"),original);await WriteNew(Path.Combine(dir,"normalized.json"),System.Text.Encoding.UTF8.GetBytes(record.Json));
  var fresh=await resources.Require(p,Feature.Import);if(fresh.TenantId!=g.TenantId||fresh.Revision!=g.Revision)throw new AccessDeniedException();
  await using var db=await factory.CreateDbContextAsync();await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
  var version=await db.DataVersions.SingleOrDefaultAsync(x=>x.TenantId==g.TenantId);
  if(version==null){version=new(){TenantId=g.TenantId};db.DataVersions.Add(version);}
  if(data.Ready){if(version.Revision!=expectedRevision)throw new AccessDeniedException("Dữ liệu đã đổi trong lúc nhập; nhập lại.");
   if(await db.Datasets.AnyAsync(x=>x.TenantId==g.TenantId&&x.ImportIdentity==importIdentity&&x.Ready))throw new AccessDeniedException("Một yêu cầu khác đã nhập tệp này; tải lại phiên hiện hành.");
   version.ActiveDatasetId=record.Id;version.Revision++;revision=version.Revision;record.Revision=revision;
   foreach(var job in await db.SearchJobs.Where(j=>j.TenantId==g.TenantId&&(j.State=="RUNNING"||j.State=="QUEUED")).ToListAsync())job.State="STALE";
  }
  db.Datasets.Add(record);db.AuditLogs.Add(new(){ActorId=g.UserId,TenantId=g.TenantId,Action=data.Ready?"IMPORT_VERSION":"IMPORT_STAGING_BLOCKED",Target=record.Id.ToString(),After=record.NormalizedHash,Reason=data.Ready?"TWO_SOURCES_RECONCILED":"BLOCKED_IMPORT_KEEP_ACTIVE_BASELINE"});await db.SaveChangesAsync();await tx.CommitAsync();return new(record.Id,revision,data);
 }
 public async Task<byte[]> Package(ClaimsPrincipal p,Guid id){var data=await Load(p,id);var g=await resources.Require(p,Feature.Import);return CanonicalPackage.Write(g.TenantId,id,data.Data);}
 public async Task<Tkb.Data.CanonicalTimetable> Canonical(ClaimsPrincipal p,Guid id){var loaded=await Load(p,id);var g=await resources.Require(p,Feature.Import);var school=await new SchoolConfigurations(config,resources,factory).Load(p,Feature.Import);await using var db=await factory.CreateDbContextAsync();var record=await db.Datasets.SingleAsync(x=>x.Id==id&&x.TenantId==g.TenantId);return Tkb.Engine.CanonicalProjection.Build(g.TenantId,id,record.OriginalDatasetId??id,loaded.Data,school,record.AdapterVersion);}

 public async Task<ImportedVersion?> Current(ClaimsPrincipal p){
  var g=await resources.Require(p,Feature.Search);
  await using var db=await factory.CreateDbContextAsync();
  var id=await db.DataVersions.Where(v=>v.TenantId==g.TenantId).Select(v=>v.ActiveDatasetId).SingleOrDefaultAsync();
  return id.HasValue?await Load(p,id.Value):null;
 }
 public async Task<ImportedVersion> Load(ClaimsPrincipal p,Guid id){var g=await resources.Require(p,Feature.Search);await using var db=await factory.CreateDbContextAsync();var record=await db.Datasets.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id&&x.TenantId==g.TenantId)??throw new AccessDeniedException();var active=await db.DataVersions.AsNoTracking().SingleAsync(x=>x.TenantId==g.TenantId);if(active.ActiveDatasetId!=id)throw new AccessDeniedException("Bản nhập không còn là dữ liệu hiện hành.");var data=DataJson.Read<NormalizedData>(record.Json);if(data.SourceHash!=record.SourceHash||data.NormalizedHash!=record.NormalizedHash)throw new InvalidDataException("Hash metadata không khớp.");return new(record.Id,active.Revision,data);}
 public async Task<byte[]> Original(ClaimsPrincipal p,Guid id){var g=await resources.Require(p,Feature.Import);await using var db=await factory.CreateDbContextAsync();var record=await db.Datasets.SingleOrDefaultAsync(d=>d.Id==id&&d.TenantId==g.TenantId)??throw new AccessDeniedException();var rootId=record.OriginalDatasetId??id;var root=await db.Datasets.SingleAsync(d=>d.Id==rootId&&d.TenantId==g.TenantId);if(root.SourceHash!=record.SourceHash)throw new InvalidDataException("Hash nguồn gốc không khớp.");var path=Path.Combine(DirectoryFor(g.TenantId,rootId),"original.xlsx");if(new FileInfo(path).LinkTarget!=null)throw new AccessDeniedException();var bytes=await File.ReadAllBytesAsync(path);if(DataJson.Hash(bytes)!=record.SourceHash)throw new InvalidDataException("Tệp gốc không còn khớp hash.");if(record.Ready)await Load(p,id);return bytes;}
 public async Task<CommandVersion> Analyze(ClaimsPrincipal p,Guid datasetId,string text,int[] weeks,bool useAi,CancellationToken ct=default){
  var imported=await Load(p,datasetId);if(!imported.Data.Ready)throw new AccessDeniedException("Lỗi dữ liệu trọng yếu chưa được xử lý.");
  var g=await resources.Require(p,Feature.Search);
  var calendar=(await new SchoolConfigurations(config,resources,factory).Load(p)).WishCalendar;long revision=g.Role==SchoolRole.INVITED_TEACHER?await resources.CurrentRevision(p):await resources.Invalidate(p);var draft=VietnameseWishes.Parse(text,imported.Data,weeks,calendar);if(useAi)draft=await ai.Assist(draft,imported.Data,ct);
  await Load(p,datasetId);await resources.ValidateInput(p,revision);var record=new CommandRecord{TenantId=g.TenantId,DatasetId=datasetId,UserId=g.UserId,SessionId=g.SessionId,MembershipRevision=g.Revision,DataRevision=revision,Json=DataJson.Write(draft)};record.Hash=DataJson.Hash(record.Json);
  await using var db=await factory.CreateDbContextAsync();db.Commands.Add(record);await db.SaveChangesAsync();return new(record.Id,record.Revision,record.Hash,false,draft);
 }
 async Task<CommandRecord> GetCommand(ClaimsPrincipal p,Guid id){var g=await resources.Require(p,Feature.Search);await using var db=await factory.CreateDbContextAsync();var c=await db.Commands.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id&&x.TenantId==g.TenantId&&x.UserId==g.UserId&&x.SessionId==g.SessionId)??throw new AccessDeniedException();if(c.ExpiresAt<=DateTimeOffset.UtcNow||c.MembershipRevision!=g.Revision||DataJson.Hash(c.Json)!=c.Hash)throw new AccessDeniedException("Bản chốt hết hạn, đổi quyền hoặc không khớp hash.");await resources.ValidateInput(p,c.DataRevision);var data=await Load(p,c.DatasetId);VietnameseWishes.Validate(DataJson.Read<WishDraft>(c.Json),data.Data);return c;}
 public async Task<CommandVersion> Confirm(ClaimsPrincipal p,Guid id,long expectedRevision,string expectedHash){var c=await GetCommand(p,id);var draft=DataJson.Read<WishDraft>(c.Json);if(!draft.CanConfirm||c.Revision!=expectedRevision||c.Hash!=expectedHash)throw new AccessDeniedException("Lệnh còn câu hỏi hoặc đã thay đổi; xem và xác nhận lại.");if(!c.Confirmed){await using var db=await factory.CreateDbContextAsync();var row=await db.Commands.SingleAsync(x=>x.Id==c.Id&&x.TenantId==c.TenantId);if(row.Revision!=expectedRevision)throw new AccessDeniedException();row.Confirmed=true;row.Revision++;db.AuditLogs.Add(new(){ActorId=c.UserId,TenantId=c.TenantId,Action="CONFIRM_COMMAND",Target=c.Id.ToString(),After=c.Hash,Reason="Explicit user confirmation; no search executed"});await db.SaveChangesAsync();c=row;}return new(c.Id,c.Revision,c.Hash,c.Confirmed,draft);}
 public async Task<(ImportedVersion Data,WishDraft Draft,SearchJob Job)> StartConfirmed(ClaimsPrincipal p,Guid id){var c=await GetCommand(p,id);if(!c.Confirmed)throw new AccessDeniedException("Chưa xác nhận bản chốt lệnh; không được chạy tìm.");var data=await Load(p,c.DatasetId);var draft=DataJson.Read<WishDraft>(c.Json);if(!draft.CanConfirm)throw new AccessDeniedException();NormalizedCoreAdapter.Build(data.Data,draft);var job=await resources.Start(p,c.Id,c.DataRevision);if(job.State!="RUNNING")throw new AccessDeniedException("Lượt tìm của bản chốt này đã kết thúc. Phân tích lại để tạo lượt mới.");return(data,draft,job);}
}
