namespace Tkb.Security;
public sealed class DatasetRecord {
 public string AdapterVersion {get;set;}="tkb.row-table.v2";
 public string? ImportIdentity {get;set;}
 public Guid? OriginalDatasetId {get;set;}
 public Guid Id {get;set;}=Guid.NewGuid();public Guid TenantId {get;set;}public Guid CreatedBy {get;set;}public long Revision {get;set;}
 public string SourceHash {get;set;}="";public string NormalizedHash {get;set;}="";public string Json {get;set;}="";public string MappingJson {get;set;}="";public bool Ready {get;set;}public DateTimeOffset CreatedAt {get;set;}=DateTimeOffset.UtcNow;
}
public sealed class CommandRecord {
 public Guid Id {get;set;}=Guid.NewGuid();public Guid TenantId {get;set;}public Guid DatasetId {get;set;}public Guid UserId {get;set;}public Guid SessionId {get;set;}public long MembershipRevision {get;set;}public long DataRevision {get;set;}
 public string Json {get;set;}="";public string Hash {get;set;}="";public bool Confirmed {get;set;}public DateTimeOffset ExpiresAt {get;set;}=DateTimeOffset.UtcNow.AddMinutes(30);public long Revision {get;set;}
}
public sealed class CommandDraftRecord {
 public string PolicyHash {get;set;}="";
 public Guid Id {get;set;}=Guid.NewGuid();public Guid TenantId {get;set;}public Guid DatasetId {get;set;}public Guid UserId {get;set;}public Guid SessionId {get;set;}public long MembershipRevision {get;set;}public long DataRevision {get;set;}public string ProtectedJson {get;set;}="";public string Hash {get;set;}="";public DateTimeOffset ExpiresAt {get;set;}=DateTimeOffset.UtcNow.AddMinutes(30);
}
public sealed class ConfirmedCommandRecord {
 public string PolicyHash {get;set;}="";
 public Guid Id {get;set;}=Guid.NewGuid();public Guid DraftId {get;set;}public Guid TenantId {get;set;}public Guid DatasetId {get;set;}public Guid UserId {get;set;}public Guid SessionId {get;set;}public long MembershipRevision {get;set;}public long DataRevision {get;set;}public string ProtectedJson {get;set;}="";public string Hash {get;set;}="";public DateTimeOffset ConfirmedAt {get;set;}
}
