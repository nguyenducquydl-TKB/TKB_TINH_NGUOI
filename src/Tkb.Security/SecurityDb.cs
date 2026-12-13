using Microsoft.EntityFrameworkCore;
namespace Tkb.Security;
public enum MembershipState { PENDING_APPROVAL, ACTIVE, REJECTED, LOCKED }
public enum SchoolRole { BGH_MANAGER, TKB_SCHEDULER, TEACHER, FULL_OPERATOR, INVITED_TEACHER }
public enum Permission { ManageMembers, Import, Search, SubmitPlan, DecidePlan, SendWish, ReadOwnTimetable, ReadPlans, ApplyPlan }
public sealed class AppUser {
 public Guid Id {get;set;}=Guid.NewGuid(); public string Issuer {get;set;}=""; public string Subject {get;set;}="";
 public string Name {get;set;}=""; public string Email {get;set;}=""; public bool EmailVerified {get;set;}
 public bool IsSuperAdmin {get;set;} public bool Locked {get;set;}
}
public sealed class Tenant { public Guid Id {get;set;}=Guid.NewGuid(); public string Code {get;set;}=""; public string Name {get;set;}=""; public bool Enabled {get;set;}=true; }
public sealed class Membership {
 public Guid Id {get;set;}=Guid.NewGuid(); public Guid UserId {get;set;} public Guid TenantId {get;set;}
 public MembershipState State {get;set;}=MembershipState.PENDING_APPROVAL; public SchoolRole Role {get;set;}=SchoolRole.TEACHER;
 public string Reason {get;set;}=""; public long Revision {get;set;}
}
public sealed class TeacherLink { public Guid Id {get;set;}=Guid.NewGuid(); public Guid MembershipId {get;set;} public Guid TenantId {get;set;} public string TeacherCode {get;set;}=""; public Guid VerifiedBy {get;set;} public DateTimeOffset VerifiedAt {get;set;} public string Evidence {get;set;}=""; }
public sealed class LoginSession { public Guid Id {get;set;}=Guid.NewGuid(); public Guid UserId {get;set;} public Guid? TenantId {get;set;} public DateTimeOffset ExpiresAt {get;set;} public bool Revoked {get;set;} }
public sealed class AuditLog { public Guid Id {get;set;}=Guid.NewGuid(); public Guid ActorId {get;set;} public Guid? TenantId {get;set;} public string Action {get;set;}=""; public string Target {get;set;}=""; public string Before {get;set;}=""; public string After {get;set;}=""; public string Reason {get;set;}=""; public DateTimeOffset At {get;set;}=DateTimeOffset.UtcNow; }
public sealed class ApprovalHistory { public Guid Id {get;set;}=Guid.NewGuid(); public Guid MembershipId {get;set;} public Guid ActorId {get;set;} public string Before {get;set;}=""; public string After {get;set;}=""; public string Reason {get;set;}=""; public DateTimeOffset At {get;set;}=DateTimeOffset.UtcNow; }
public sealed partial class SecurityDb(DbContextOptions<SecurityDb> options):DbContext(options) {
 public DbSet<AppUser> Users=>Set<AppUser>(); public DbSet<Tenant> Tenants=>Set<Tenant>(); public DbSet<Membership> Memberships=>Set<Membership>(); public DbSet<TeacherLink> TeacherLinks=>Set<TeacherLink>(); public DbSet<LoginSession> Sessions=>Set<LoginSession>(); public DbSet<AuditLog> AuditLogs=>Set<AuditLog>(); public DbSet<ApprovalHistory> ApprovalHistory=>Set<ApprovalHistory>();
 public DbSet<TenantResource> Resources=>Set<TenantResource>(); public DbSet<PrivateWishReason> PrivateReasons=>Set<PrivateWishReason>(); public DbSet<SearchJob> SearchJobs=>Set<SearchJob>(); public DbSet<SearchWorkerLease> WorkerLeases=>Set<SearchWorkerLease>(); public DbSet<TenantDataVersion> DataVersions=>Set<TenantDataVersion>();
 public DbSet<DatasetRecord> Datasets=>Set<DatasetRecord>();public DbSet<CommandRecord> Commands=>Set<CommandRecord>();
 public DbSet<CommandDraftRecord> CommandDrafts=>Set<CommandDraftRecord>();public DbSet<ConfirmedCommandRecord> ConfirmedCommands=>Set<ConfirmedCommandRecord>();
 public DbSet<EmailAccess> EmailAccesses=>Set<EmailAccess>();
 protected override void OnModelCreating(ModelBuilder b){
  b.Entity<EmailAccess>().HasKey(x=>new{x.Email,x.TenantId});
  b.Entity<EmailAccess>().Property(x=>x.Revision).IsConcurrencyToken();
  b.Entity<EmailAccess>().HasOne<Tenant>().WithMany().HasForeignKey(x=>x.TenantId).OnDelete(DeleteBehavior.Restrict);
  ConfigureWorkflow(b);
  b.Entity<CommandDraftRecord>().HasAlternateKey(x=>new{x.Id,x.TenantId});
  b.Entity<CommandDraftRecord>().HasOne<DatasetRecord>().WithMany().HasForeignKey(x=>new{x.DatasetId,x.TenantId}).HasPrincipalKey(x=>new{x.Id,x.TenantId}).OnDelete(DeleteBehavior.Restrict);
  b.Entity<ConfirmedCommandRecord>().HasOne<CommandDraftRecord>().WithMany().HasForeignKey(x=>new{x.DraftId,x.TenantId}).HasPrincipalKey(x=>new{x.Id,x.TenantId}).OnDelete(DeleteBehavior.Restrict);
  b.Entity<ConfirmedCommandRecord>().HasIndex(x=>x.DraftId).IsUnique();
  b.Entity<DatasetRecord>().Property(x=>x.ImportIdentity).HasMaxLength(64);
  b.Entity<DatasetRecord>().HasIndex(x=>new{x.TenantId,x.ImportIdentity}).IsUnique();
  b.Entity<DatasetRecord>().HasAlternateKey(x=>new{x.Id,x.TenantId});
  b.Entity<DatasetRecord>().HasOne<Tenant>().WithMany().HasForeignKey(x=>x.TenantId).OnDelete(DeleteBehavior.Restrict);
  b.Entity<CommandRecord>().HasOne<DatasetRecord>().WithMany().HasForeignKey(x=>new{x.DatasetId,x.TenantId}).HasPrincipalKey(x=>new{x.Id,x.TenantId}).OnDelete(DeleteBehavior.Restrict);
  b.Entity<CommandRecord>().Property(x=>x.Revision).IsConcurrencyToken();
  b.Entity<TenantDataVersion>().HasKey(x=>x.TenantId);
  b.Entity<TenantDataVersion>().Property(x=>x.Revision).IsConcurrencyToken();
  b.Entity<TenantDataVersion>().HasOne<Tenant>().WithMany().HasForeignKey(x=>x.TenantId).OnDelete(DeleteBehavior.Restrict);
  b.Entity<TenantResource>().HasAlternateKey(x=>new{x.Id,x.TenantId});
  b.Entity<TenantResource>().HasOne<Tenant>().WithMany().HasForeignKey(x=>x.TenantId).OnDelete(DeleteBehavior.Restrict);
  b.Entity<TenantResource>().HasOne<TenantResource>().WithMany().HasForeignKey(x=>new{x.ParentId,x.TenantId}).HasPrincipalKey(x=>new{x.Id,x.TenantId}).OnDelete(DeleteBehavior.Restrict);
  b.Entity<PrivateWishReason>().HasKey(x=>x.ResourceId);
  b.Entity<PrivateWishReason>().HasOne<TenantResource>().WithMany().HasForeignKey(x=>new{x.ResourceId,x.TenantId}).HasPrincipalKey(x=>new{x.Id,x.TenantId}).OnDelete(DeleteBehavior.Restrict);
  b.Entity<SearchJob>().HasIndex(x=>new{x.TenantId,x.UserId,x.RequestId}).IsUnique();
  b.Entity<SearchJob>().HasIndex(x=>x.TenantId).IsUnique().HasFilter("\"State\" IN ('RUNNING', 'QUEUED')");
  b.Entity<SearchJob>().Property(x=>x.State).IsConcurrencyToken();
  b.Entity<SearchJob>().Property(x=>x.StopRequested).IsConcurrencyToken();
  b.Entity<SearchJob>().Property(x=>x.WorkerToken).IsConcurrencyToken();
  b.Entity<SearchWorkerLease>().Property(x=>x.Token).IsConcurrencyToken();
  b.Entity<SearchJob>().HasOne<Tenant>().WithMany().HasForeignKey(x=>x.TenantId).OnDelete(DeleteBehavior.Restrict);
  b.Entity<AppUser>().HasIndex(x=>new{x.Issuer,x.Subject}).IsUnique();
  b.Entity<Tenant>().HasIndex(x=>x.Code).IsUnique();
  b.Entity<Membership>().HasIndex(x=>new{x.UserId,x.TenantId}).IsUnique();
  b.Entity<Membership>().Property(x=>x.Revision).IsConcurrencyToken();
  b.Entity<Membership>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.UserId).OnDelete(DeleteBehavior.Restrict);
  b.Entity<Membership>().HasOne<Tenant>().WithMany().HasForeignKey(x=>x.TenantId).OnDelete(DeleteBehavior.Restrict);
  b.Entity<TeacherLink>().HasIndex(x=>x.MembershipId).IsUnique();b.Entity<TeacherLink>().HasIndex(x=>new{x.TenantId,x.TeacherCode}).IsUnique();
  b.Entity<TeacherLink>().HasOne<Membership>().WithMany().HasForeignKey(x=>x.MembershipId).OnDelete(DeleteBehavior.Restrict);
  b.Entity<LoginSession>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.UserId).OnDelete(DeleteBehavior.Restrict);
  foreach(var type in b.Model.GetEntityTypes())foreach(var p in type.GetProperties())if(p.ClrType==typeof(string))p.SetMaxLength(p.Name is "Before" or "After"?4000:1000);
  b.Entity<WorkflowDraft>().Property(x=>x.EnvelopeProtected).HasMaxLength(64*1024*1024).HasColumnType("text");b.Entity<WorkflowOperation>().Property(x=>x.ReceiptJson).HasColumnType("text");b.Entity<WorkflowExport>().Property(x=>x.ProjectionProtected).HasMaxLength(64*1024*1024).HasColumnType("text");
  b.Entity<SearchJob>().Property(x=>x.InputProtected).HasMaxLength(48*1024*1024).HasColumnType("text");b.Entity<SearchJob>().Property(x=>x.ResultProtected).HasMaxLength(32*1024*1024).HasColumnType("text");
  b.Entity<DatasetRecord>().Property(x=>x.Json).HasMaxLength(32*1024*1024).HasColumnType("text");b.Entity<DatasetRecord>().Property(x=>x.MappingJson).HasMaxLength(128*1024).HasColumnType("text");b.Entity<CommandRecord>().Property(x=>x.Json).HasMaxLength(128*1024).HasColumnType("text");
  b.Entity<CommandDraftRecord>().Property(x=>x.ProtectedJson).HasMaxLength(256*1024).HasColumnType("text");b.Entity<ConfirmedCommandRecord>().Property(x=>x.ProtectedJson).HasMaxLength(256*1024).HasColumnType("text");
 }
 public override Task<int> SaveChangesAsync(CancellationToken ct=default){
  GuardWorkflow();
  if(ChangeTracker.Entries().Any(e=>(e.Entity is AuditLog or Tkb.Security.ApprovalHistory)&& e.State is EntityState.Modified or EntityState.Deleted))throw new InvalidOperationException("History is append only.");
  if(ChangeTracker.Entries<DatasetRecord>().Any(e=>e.State is EntityState.Modified or EntityState.Deleted))throw new InvalidOperationException("Dataset versions are immutable.");
  if(ChangeTracker.Entries().Any(e=>(e.Entity is CommandDraftRecord or ConfirmedCommandRecord)&&e.State is EntityState.Modified or EntityState.Deleted))throw new InvalidOperationException("Draft and confirmed command snapshots are immutable.");
  foreach(var job in ChangeTracker.Entries<SearchJob>().Where(e=>e.State==EntityState.Modified&&e.OriginalValues.GetValue<string>(nameof(SearchJob.InputProtected))!=""))
   foreach(var property in new[]{nameof(SearchJob.TenantId),nameof(SearchJob.UserId),nameof(SearchJob.SessionId),nameof(SearchJob.RequestId),nameof(SearchJob.MembershipId),nameof(SearchJob.MembershipRevision),nameof(SearchJob.DataRevision),nameof(SearchJob.InputHash),nameof(SearchJob.InputProtected),nameof(SearchJob.PolicyHash)})
    if(job.Property(property).IsModified)throw new InvalidOperationException("Job input context is immutable.");
  return base.SaveChangesAsync(ct);
 }
}
