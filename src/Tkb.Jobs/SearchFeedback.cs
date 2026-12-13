using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection;
using Tkb.Data;
using Tkb.Engine;
using Tkb.Security;
namespace Tkb.Web.Security;
public sealed record QualityFeedback(Guid JobId,string Category,string Decision,string ReasonCode,string Note);
public sealed partial class CommandSearch {
 public async Task<SupportHistorySnapshot> SupportHistory(ClaimsPrincipal p,string year,string[] currentTeacherIds){
  var g=await resources.Require(p,Feature.Search);await using var db=await factory.CreateDbContextAsync();
  var query=db.AuditLogs.AsNoTracking().Where(x=>x.TenantId==g.TenantId&&x.Action=="SUPPORT_LEDGER_V1");
  var rows=db.Database.ProviderName=="Microsoft.EntityFrameworkCore.Sqlite"?(await query.ToArrayAsync()).OrderBy(x=>x.At).ThenBy(x=>x.Id).ToArray():await query.OrderBy(x=>x.At).ThenBy(x=>x.Id).ToArrayAsync();
  var protector=protection.CreateProtector("TKB.Support.v1",g.TenantId.ToString());var entries=new List<SupportLedgerEntry>();
  foreach(var row in rows){var entry=DataJson.Read<SupportLedgerEntry>(protector.Unprotect(row.After));if(!Guid.TryParse(row.Target,out var versionId)||entry.VersionId!=versionId)throw new InvalidDataException("SUPPORT_LEDGER_V1: Target/VersionId không khớp.");entries.Add(entry);}
  return SupportHistorySnapshot.FromLedger(entries,year,currentTeacherIds) with{TenantId=g.TenantId};
 }
 public async Task Feedback(ClaimsPrincipal p,QualityFeedback value){
  var job=await Authorized(p,value.JobId);
  if(value.Category is not("PARSER" or "PLAN_QUALITY" or "UI")||value.Decision is not("ACCEPT" or "REJECT")||value.ReasonCode is not("WRONG_INTENT" or "TOO_MANY_MOVES" or "UNHELPFUL" or "CLEAR" or "CONFUSING" or "OTHER")||value.Note==null||value.Note.Length>1000)throw new ArgumentException("Phản hồi không hợp lệ.");
  await using var db=await factory.CreateDbContextAsync();await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
  var version=await db.DataVersions.SingleAsync(x=>x.TenantId==job.TenantId);if(version.Revision!=job.DataRevision)throw new AccessDeniedException("Baseline đã đổi.");
  db.AuditLogs.Add(new(){ActorId=job.UserId,TenantId=job.TenantId,Action="QUALITY_FEEDBACK_V1",Target=job.Id.ToString(),After=Protector(job).Protect(DataJson.Write(value)),Reason="User feedback; no automatic policy or HARD mutation"});await db.SaveChangesAsync();await tx.CommitAsync();
 }
 public async Task<QualityFeedback[]> FeedbackHistory(ClaimsPrincipal p,Guid jobId){var job=await Authorized(p,jobId);await using var db=await factory.CreateDbContextAsync();var rows=await db.AuditLogs.Where(x=>x.TenantId==job.TenantId&&x.ActorId==job.UserId&&x.Target==jobId.ToString()&&x.Action=="QUALITY_FEEDBACK_V1").ToArrayAsync();return rows.OrderBy(x=>x.At).Select(x=>DataJson.Read<QualityFeedback>(Protector(job).Unprotect(x.After))).ToArray();}
}
