using Microsoft.EntityFrameworkCore;
namespace Tkb.Security;

public sealed class WorkflowDraft
{
    public Guid Id {get;set;}=Guid.NewGuid(); public Guid TenantId {get;set;} public Guid OwnerId {get;set;}
    public Guid OwnerMembershipId {get;set;} public long OwnerMembershipRevision {get;set;}
    public Guid? CreateRequestId {get;set;}public string CreatePayloadHash {get;set;}="";
    public Guid? JobId {get;set;} public Guid SourceDatasetId {get;set;} public long DataRevision {get;set;}
    public Guid? BaseActiveVersionId {get;set;} public long BaseHeadRevision {get;set;}
    public string PlanHash {get;set;}=""; public string EnvelopeHash {get;set;}=""; public string EnvelopeProtected {get;set;}="";
    public string State {get;set;}="DRAFT"; public long Revision {get;set;} public int Cursor {get;set;} public int MaxCursor {get;set;}
    public Guid? ApprovalId {get;set;} public Guid? AppliedVersionId {get;set;} public string LastEventHash {get;set;}="";
    public DateTimeOffset CreatedAt {get;set;}=DateTimeOffset.UtcNow;public long CreatedUtcTicks {get;set;}=DateTimeOffset.UtcNow.UtcTicks;
}
public sealed class WorkflowEvent
{
    public Guid Id {get;set;}=Guid.NewGuid();public Guid TenantId {get;set;}public Guid DraftId {get;set;}public Guid ActorId {get;set;}
    public string ActorName {get;set;}="";public DateTimeOffset At {get;set;}=DateTimeOffset.UtcNow;public string Action {get;set;}="";public Guid? StepId {get;set;}
    public long BeforeRevision {get;set;}public long AfterRevision {get;set;}public int BeforeCursor {get;set;}public int AfterCursor {get;set;}
    public string BeforeState {get;set;}="";public string AfterState {get;set;}="";public string Reason {get;set;}="";
    public string PreviousHash {get;set;}="";public string Hash {get;set;}="";
}
public sealed class WorkflowOperation
{
    public Guid Id {get;set;}=Guid.NewGuid();public Guid TenantId {get;set;}public Guid DraftId {get;set;}public Guid RequestId {get;set;}public Guid ActorId {get;set;}
    public string PayloadHash {get;set;}="";public string ReceiptJson {get;set;}="";
}
public sealed class PlanApproval
{
    public Guid Id {get;set;}=Guid.NewGuid();public Guid TenantId {get;set;}public Guid DraftId {get;set;}public Guid ActorId {get;set;}
    public Guid MembershipId {get;set;}public long MembershipRevision {get;set;}public DateTimeOffset At {get;set;}=DateTimeOffset.UtcNow;
    public long DraftRevision {get;set;}public string Decision {get;set;}="";public string Reason {get;set;}="";
    public string PlanHash {get;set;}="";public string ReportHash {get;set;}="";public string ValidatorVersion {get;set;}="";
}
public sealed class TimetableHead
{
    public Guid TenantId {get;set;}public Guid? CurrentVersionId {get;set;}public long Revision {get;set;}
}
public sealed class TimetableVersion
{
    public Guid Id {get;set;}=Guid.NewGuid();public Guid TenantId {get;set;}public Guid DraftId {get;set;}public long Number {get;set;}
    public Guid? ParentVersionId {get;set;}public Guid? RestoredFromVersionId {get;set;}public Guid DatasetId {get;set;}
    public Guid ActorId {get;set;}public DateTimeOffset At {get;set;}=DateTimeOffset.UtcNow;public string Kind {get;set;}="APPLY";
    public string NormalizedHash {get;set;}="";public string PlanHash {get;set;}="";public string PolicyHash {get;set;}="";
    public string SchoolYearId {get;set;}="";public string EffectiveWeeksJson {get;set;}="[]";public string EffectiveDatesJson {get;set;}="[]";public string CertificateHash {get;set;}="";
}
public sealed class WorkflowExport
{
    public Guid Id {get;set;}=Guid.NewGuid();public Guid TenantId {get;set;}public Guid DraftId {get;set;}public Guid ActorId {get;set;}
    public DateTimeOffset At {get;set;}=DateTimeOffset.UtcNow;public string Kind {get;set;}="REVIEW";public long DraftRevision {get;set;}public long DataRevision {get;set;}
    public Guid? AppliedVersionId {get;set;}public string FileHash {get;set;}="";public string FileName {get;set;}="";public string ProjectionProtected {get;set;}="";
}
public sealed partial class SecurityDb
{
    public DbSet<WorkflowDraft> WorkflowDrafts=>Set<WorkflowDraft>();public DbSet<WorkflowEvent> WorkflowEvents=>Set<WorkflowEvent>();
    public DbSet<WorkflowOperation> WorkflowOperations=>Set<WorkflowOperation>();public DbSet<PlanApproval> PlanApprovals=>Set<PlanApproval>();
    public DbSet<TimetableHead> TimetableHeads=>Set<TimetableHead>();public DbSet<TimetableVersion> TimetableVersions=>Set<TimetableVersion>();public DbSet<WorkflowExport> WorkflowExports=>Set<WorkflowExport>();
    static void ConfigureWorkflow(ModelBuilder b)
    {
        b.Entity<WorkflowDraft>().HasAlternateKey(x=>new{x.Id,x.TenantId});
        b.Entity<WorkflowDraft>().HasOne<DatasetRecord>().WithMany().HasForeignKey(x=>new{x.SourceDatasetId,x.TenantId}).HasPrincipalKey(x=>new{x.Id,x.TenantId}).OnDelete(DeleteBehavior.Restrict);
        b.Entity<WorkflowDraft>().HasIndex(x=>new{x.TenantId,x.OwnerId,x.JobId,x.PlanHash}).IsUnique().HasFilter("\"JobId\" IS NOT NULL");
        b.Entity<WorkflowDraft>().HasIndex(x=>new{x.TenantId,x.OwnerId,x.CreateRequestId}).IsUnique().HasFilter("\"CreateRequestId\" IS NOT NULL");
        b.Entity<WorkflowDraft>().Property(x=>x.Revision).IsConcurrencyToken();
        b.Entity<WorkflowOperation>().HasIndex(x=>new{x.TenantId,x.DraftId,x.RequestId}).IsUnique();
        b.Entity<WorkflowEvent>().HasIndex(x=>new{x.TenantId,x.DraftId,x.AfterRevision}).IsUnique();
        b.Entity<TimetableHead>().HasKey(x=>x.TenantId);b.Entity<TimetableHead>().Property(x=>x.Revision).IsConcurrencyToken();
        b.Entity<TimetableHead>().HasOne<Tenant>().WithMany().HasForeignKey(x=>x.TenantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TimetableVersion>().HasAlternateKey(x=>new{x.Id,x.TenantId});b.Entity<TimetableVersion>().HasIndex(x=>new{x.TenantId,x.Number}).IsUnique();
        b.Entity<TimetableVersion>().HasOne<DatasetRecord>().WithMany().HasForeignKey(x=>new{x.DatasetId,x.TenantId}).HasPrincipalKey(x=>new{x.Id,x.TenantId}).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DatasetRecord>().HasOne<DatasetRecord>().WithMany().HasForeignKey(x=>new{x.OriginalDatasetId,x.TenantId}).HasPrincipalKey(x=>new{x.Id,x.TenantId}).OnDelete(DeleteBehavior.Restrict);
        foreach(var t in new[]{typeof(WorkflowEvent),typeof(WorkflowOperation),typeof(PlanApproval),typeof(WorkflowExport),typeof(TimetableVersion)})
            b.Entity(t).HasOne(typeof(WorkflowDraft)).WithMany().HasForeignKey("DraftId","TenantId").HasPrincipalKey("Id","TenantId").OnDelete(DeleteBehavior.Restrict);
    }
    void GuardWorkflow()
    {
        if(ChangeTracker.Entries().Any(e=>e.Entity is WorkflowEvent or WorkflowOperation or PlanApproval or TimetableVersion or WorkflowExport && e.State is EntityState.Modified or EntityState.Deleted))throw new InvalidOperationException("Workflow evidence is append only.");
        foreach(var draft in ChangeTracker.Entries<WorkflowDraft>().Where(e=>e.State==EntityState.Modified))
            foreach(var name in new[]{nameof(WorkflowDraft.CreateRequestId),nameof(WorkflowDraft.CreatePayloadHash),nameof(WorkflowDraft.TenantId),nameof(WorkflowDraft.OwnerId),nameof(WorkflowDraft.OwnerMembershipId),nameof(WorkflowDraft.OwnerMembershipRevision),nameof(WorkflowDraft.JobId),nameof(WorkflowDraft.SourceDatasetId),nameof(WorkflowDraft.DataRevision),nameof(WorkflowDraft.BaseActiveVersionId),nameof(WorkflowDraft.BaseHeadRevision),nameof(WorkflowDraft.PlanHash),nameof(WorkflowDraft.EnvelopeHash),nameof(WorkflowDraft.EnvelopeProtected),nameof(WorkflowDraft.CreatedUtcTicks),nameof(WorkflowDraft.CreatedAt)})
                if(draft.Property(name).IsModified)throw new InvalidOperationException("Draft source and plan are immutable.");
    }
}
