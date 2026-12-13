using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Tkb.Data;
using Tkb.Engine;
using Tkb.Security;
namespace Tkb.Web.Security;
public sealed record DraftView(CommandDraft Draft,string Hash);
public sealed record SearchAcceptance(Guid JobId,Guid ConfirmedCommandId,string ConfirmedHash);
public sealed class CommandService(IDbContextFactory<SecurityDb> factory,DataPipeline data,TenantResources resources,IWishInterpreter ai,IDataProtectionProvider protection,SchoolConfigurations schools){
 IDataProtector Protector(Guid tenant,Guid user)=>protection.CreateProtector("TKB.Command.v2",tenant.ToString(),user.ToString());
 static CommandDraft ValidateOperational(CommandDraft draft,NormalizedData data,SchoolConfiguration school){
  var checkedDraft=CommandRules.Validate(draft,data,resourcesVerified:true);
  var sourceIssues=SnapshotIntegrity.Check(data).Concat(SchoolVerifier.Configuration(data,school,draft.TenantId)).ToList();
  if(sourceIssues.Count==0&&draft.Scope.Weeks.Length==1)
    sourceIssues.AddRange(SchoolVerifier.Policies(data,school,SchoolVerifier.Original(data,draft.Scope.Weeks[0]),checkStanding:false));
  var questions=checkedDraft.UnresolvedQuestions.Concat(sourceIssues.Select(i=>new CommandQuestion("INPUT_"+i.Code,null,"Lịch hoặc cấu hình gốc · "+i.Location+" · "+i.Message)));
  if(sourceIssues.Count==0)questions=questions.Concat(SchoolVerifier.LockConflicts(data,draft,school).Select(i=>new CommandQuestion("WISH_"+i.Code,null,"Nguyện vọng và vùng được đổi · "+i.Location+" · "+i.Message)));
  return checkedDraft with{UnresolvedQuestions=questions.DistinctBy(x=>(x.Code,x.ConstraintId,x.Message)).ToArray()};
 }
 public async Task<DraftView> Analyze(ClaimsPrincipal p,Guid dataset,string text,int[] weeks,bool useAi,CancellationToken ct=default){
  var loaded=await data.Load(p,dataset);var school=await schools.Load(p);var actor=await resources.Require(p,Feature.Search);
  var local=WishDecisionPipeline.ParseLocal(text,loaded.Data,weeks,school.WishCalendar,actor.TenantId,new DatasetVersion(loaded.Id,loaded.Revision,loaded.Data.NormalizedHash),school.Hash);
  var localDraft=new CommandDraft(Guid.NewGuid(),actor.TenantId,text,new(loaded.Id,loaded.Revision,loaded.Data.NormalizedHash),local.Scope,local.Constraints.SelectMany(c=>c.TeacherIds).Distinct().ToArray(),local.Constraints,local.Questions,"tkb.command.v2","LOCAL",null){Calendar=school.WishCalendar};
  local=WishDecisionPipeline.Bind(text,actor.TenantId,localDraft.DatasetVersion,school.Hash,school.WishCalendar,local.Scope,local.Constraints,ValidateOperational(localDraft,loaded.Data,school).UnresolvedQuestions,"LOCAL");
  var parsed=(local.Scope,local.Constraints,local.Questions);string mode="LOCAL",decisionEngine="LOCAL";
  if(useAi&&local.Status!="READY"){try{var proposed=await ai.Interpret(text,loaded.Data,weeks,school.WishCalendar,ct);var proposal=WishDecisionPipeline.ProposalFrom(local,proposed);var reconciled=WishDecisionPipeline.Reconcile(local,proposal,loaded.Data);parsed=(reconciled.Scope,reconciled.Constraints,reconciled.Questions);mode="AI_ASSISTED";decisionEngine="AI_PROPOSAL";}catch(Exception e)when(!ct.IsCancellationRequested&&e is InvalidDataException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException){mode="FALLBACK_MANUAL";decisionEngine="FALLBACK_MANUAL";}}
  ct.ThrowIfCancellationRequested();
  return await Save(p,new(dataset,null,text,parsed.Scope,parsed.Constraints),mode,parsed.Questions,decisionEngine);
 }
 public Task<DraftView> Manual(ClaimsPrincipal p,CommandSubmission submission)=>Save(p,submission,"MANUAL",[],"MANUAL");
 async Task<DraftView> Save(ClaimsPrincipal p,CommandSubmission input,string mode,CommandQuestion[] parserQuestions,string decisionEngine){
  CommandSchema.ValidateSubmission(DataJson.Write(input));
  if(input.SourceText==null||input.SourceText.Length>2000||input.Constraints==null||input.Constraints.Length>20||input.Scope==null||input.Constraints.Any(c=>c==null||c.TeacherIds==null||c.LessonIds==null||c.Days==null||c.Sessions==null||c.Periods==null||c.ExceptDays==null||c.EvidenceQuote==null))throw new InvalidDataException("Schema lệnh thiếu hoặc vượt giới hạn.");
  if(input.Constraints.Any(c=>!CommandTypes.All.Contains(c.Type)))throw new InvalidDataException("Loại ràng buộc chưa được engine hỗ trợ.");
  var loaded=await data.Load(p,input.DatasetId);var g=await resources.Require(p,Feature.Search);var questions=parserQuestions.ToList();
  if(input.ParentCommandId is Guid parent){await using var history=await factory.CreateDbContextAsync();var row=await history.CommandDrafts.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==parent&&x.TenantId==g.TenantId&&x.UserId==g.UserId&&x.SessionId==g.SessionId)??throw new AccessDeniedException();
   if(row.DatasetId!=input.DatasetId)throw new AccessDeniedException();var old=DataJson.Read<CommandDraft>(Protector(g.TenantId,g.UserId).Unprotect(row.ProtectedJson));
   foreach(var ambiguity in old.UnresolvedQuestions.Where(x=>x.Code.StartsWith("PARSE_")))if(!(input.ReviewedQuestionCodes??[]).Contains(ambiguity.Code))questions.Add(ambiguity);}
  var school=await schools.Load(p);
  long revision=await resources.CurrentRevision(p);var version=new DatasetVersion(input.DatasetId,revision,loaded.Data.NormalizedHash);
  var constraints=input.Constraints.Select(c=>c with{ConstraintId=c.ConstraintId==Guid.Empty?Guid.NewGuid():c.ConstraintId}).ToArray();
  var draft=CommandRules.Validate(new(Guid.NewGuid(),g.TenantId,input.SourceText,version,input.Scope,constraints.SelectMany(c=>c.TeacherIds).Distinct().Order().ToArray(),constraints,questions.ToArray(),"tkb.command.v2",mode,input.ParentCommandId){Calendar=school.WishCalendar,Suggestions=questions.Where(q=>q.Code is "PARSE_BEAUTIFY" or "PARSE_INFERRED").Select(q=>new WishSuggestion("","INFERRED","INACTIVE",q.Message)).ToArray()},loaded.Data,resourcesVerified:true);
  var policyHash=school.Hash;
  draft=ValidateOperational(draft,loaded.Data,school);
  var decision=WishDecisionPipeline.Bind(input.SourceText,g.TenantId,version,policyHash,school.WishCalendar,draft.Scope,draft.Constraints,draft.UnresolvedQuestions,decisionEngine);
  draft=draft with{DecisionContractVersion=decision.ContractVersion,DecisionStatus=decision.Status,DecisionSourceHash=decision.SourceTextHash,DecisionHash=decision.JsonHash};
  string json=DataJson.Write(draft);var record=new CommandDraftRecord{Id=draft.CommandId,TenantId=g.TenantId,DatasetId=input.DatasetId,UserId=g.UserId,SessionId=g.SessionId,MembershipRevision=g.Revision,DataRevision=revision,PolicyHash=policyHash,Hash=DataJson.Hash(json),ProtectedJson=Protector(g.TenantId,g.UserId).Protect(json)};
  if((await schools.Load(p)).Hash!=policyHash)throw new AccessDeniedException("Cấu hình đã đổi trong lúc lưu draft.");
  await resources.ValidateInput(p,revision);
  await using var db=await factory.CreateDbContextAsync();
  await using var transaction=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
  if(input.ParentCommandId is Guid previous){
   var parentRow=await db.CommandDrafts.AsNoTracking().SingleAsync(x=>x.Id==previous&&x.TenantId==g.TenantId&&x.UserId==g.UserId&&x.SessionId==g.SessionId);
   if(parentRow.ExpiresAt<=DateTimeOffset.UtcNow||parentRow.MembershipRevision!=g.Revision||parentRow.DataRevision!=revision||parentRow.PolicyHash!=policyHash||await Superseded(db,g.TenantId,previous))
    throw new AccessDeniedException("Bản yêu cầu đã thay đổi. Mở lại yêu cầu hiện hành.");
   db.AuditLogs.Add(new(){ActorId=g.UserId,TenantId=g.TenantId,Action="COMMAND_DRAFT_REPLACED",Target=previous.ToString(),After=record.Id.ToString(),Reason="Giáo viên đã lưu bản sửa."});
  }
  db.CommandDrafts.Add(record);
  await db.SaveChangesAsync();await transaction.CommitAsync();return new(draft,record.Hash);
 }
 internal static Task<bool> Superseded(SecurityDb db,Guid tenant,Guid draft)=>db.AuditLogs.AnyAsync(a=>a.TenantId==tenant&&a.Action=="COMMAND_DRAFT_REPLACED"&&a.Target==draft.ToString());
 public async Task<DraftView> LoadDraft(ClaimsPrincipal p,Guid id){var g=await resources.Require(p,Feature.Search);await using var db=await factory.CreateDbContextAsync();var r=await db.CommandDrafts.AsNoTracking().SingleOrDefaultAsync(c=>c.Id==id&&c.TenantId==g.TenantId&&c.UserId==g.UserId&&c.SessionId==g.SessionId)??throw new AccessDeniedException();if(await Superseded(db,g.TenantId,r.Id)||r.MembershipRevision!=g.Revision||r.ExpiresAt<=DateTimeOffset.UtcNow)throw new AccessDeniedException("Draft hết hạn hoặc quyền đã đổi.");await resources.ValidateInput(p,r.DataRevision);var loaded=await data.Load(p,r.DatasetId);var json=Protector(g.TenantId,g.UserId).Unprotect(r.ProtectedJson);if(DataJson.Hash(json)!=r.Hash)throw new InvalidDataException("Hash draft không khớp.");var school=await schools.Load(p);var draft=ValidateOperational(DataJson.Read<CommandDraft>(json),loaded.Data,school);if(r.PolicyHash!=school.Hash)throw new AccessDeniedException("Cấu hình trường đã thay đổi; phải chốt lại.");VerifyDecisionBinding(draft,loaded,school);return new(draft,r.Hash);}
 static void VerifyDecisionBinding(CommandDraft draft,ImportedVersion loaded,SchoolConfiguration school){string engine=draft.Mode switch{"AI_ASSISTED"=>"AI_PROPOSAL","FALLBACK_MANUAL"=>"FALLBACK_MANUAL","MANUAL"=>"MANUAL",_=>"LOCAL"};var expected=WishDecisionPipeline.Bind(draft.SourceText,draft.TenantId,new DatasetVersion(loaded.Id,loaded.Revision,loaded.Data.NormalizedHash),school.Hash,school.WishCalendar,draft.Scope,draft.Constraints,draft.UnresolvedQuestions,engine);if(draft.DecisionContractVersion!=WishDecisionContract.Version||draft.DecisionSourceHash!=expected.SourceTextHash||draft.DecisionHash!=expected.JsonHash)throw new InvalidDataException("Hợp đồng diễn giải hoặc predicate đã bị thay đổi; phải phân tích lại.");}
 public async Task<ConfirmedCommand> Confirm(ClaimsPrincipal p,Guid id,string hash){var view=await LoadDraft(p,id);if(view.Hash!=hash||!view.Draft.CanConfirm)throw new AccessDeniedException("Còn điểm chưa rõ, mâu thuẫn hoặc hash đã thay đổi; chưa thể chốt.");var loaded=await data.Load(p,view.Draft.DatasetVersion.DatasetId);var school=await schools.Load(p);
  var compiled=WishCompiler.Compile(view.Draft);var trial=new ConfirmedCommand(Guid.NewGuid(),view.Draft,Guid.NewGuid(),DateTimeOffset.UtcNow,""){Compiled=compiled};trial=trial with{ContentHash=DataJson.Hash(DataJson.Write(trial))};EngineRunner.Prepare(new(view.Draft.TenantId,loaded.Data,trial,school,school.Hash));var g=await resources.Require(p,Feature.Search);
  await using var db=await factory.CreateDbContextAsync();await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);var existing=await db.ConfirmedCommands.AsNoTracking().SingleOrDefaultAsync(x=>x.DraftId==id&&x.TenantId==g.TenantId);if(existing!=null)return Decode(existing);
  if(!await db.DataVersions.AnyAsync(x=>x.TenantId==g.TenantId&&x.Revision==view.Draft.DatasetVersion.Revision))throw new AccessDeniedException();
  var value=new ConfirmedCommand(Guid.NewGuid(),view.Draft,g.UserId,DateTimeOffset.UtcNow,""){Compiled=compiled};value=value with{ContentHash=DataJson.Hash(DataJson.Write(value))};var row=new ConfirmedCommandRecord{Id=value.ConfirmedCommandId,DraftId=id,TenantId=g.TenantId,DatasetId=view.Draft.DatasetVersion.DatasetId,UserId=g.UserId,SessionId=g.SessionId,MembershipRevision=g.Revision,DataRevision=view.Draft.DatasetVersion.Revision,PolicyHash=school.Hash,Hash=value.ContentHash,ConfirmedAt=value.ConfirmedAt,ProtectedJson=Protector(g.TenantId,g.UserId).Protect(DataJson.Write(value))};db.ConfirmedCommands.Add(row);db.AuditLogs.Add(new(){ActorId=g.UserId,TenantId=g.TenantId,Action="CONFIRM_COMMAND_V2",Target=row.Id.ToString(),After=value.ContentHash,Reason="Immutable user-confirmed snapshot; search not started"});await db.SaveChangesAsync();await tx.CommitAsync();return value;
 }
 ConfirmedCommand Decode(ConfirmedCommandRecord r){var c=DataJson.Read<ConfirmedCommand>(Protector(r.TenantId,r.UserId).Unprotect(r.ProtectedJson));if(c.ContentHash!=r.Hash||DataJson.Hash(DataJson.Write(c with{ContentHash=""}))!=r.Hash)throw new InvalidDataException("Hash bản chốt không khớp.");if(c.Compiled==null||DataJson.Write(WishCompiler.Compile(c.Draft))!=DataJson.Write(c.Compiled))throw new InvalidDataException("Predicate/bản chốt không đồng nhất; phải chốt lại.");return c;}
 public async Task<ConfirmedCommand[]> OtherConfirmed(ClaimsPrincipal p,ConfirmedCommand current){
  var g=await resources.Require(p,Feature.Search);var policy=await schools.Load(p);
  await using var db=await factory.CreateDbContextAsync();
  var now=DateTimeOffset.UtcNow;
  var rows=await db.ConfirmedCommands.AsNoTracking().Where(c=>c.TenantId==g.TenantId&&c.UserId==g.UserId&&c.SessionId==g.SessionId&&c.Id!=current.ConfirmedCommandId&&c.DatasetId==current.Draft.DatasetVersion.DatasetId&&c.DataRevision==current.Draft.DatasetVersion.Revision&&c.PolicyHash==policy.Hash&&c.MembershipRevision==g.Revision).ToArrayAsync();
  var result=new List<ConfirmedCommand>();foreach(var row in rows.OrderByDescending(c=>c.ConfirmedAt).Take(60)){
   if(await Superseded(db,g.TenantId,row.DraftId))continue;
   var draft=await db.CommandDrafts.AsNoTracking().SingleOrDefaultAsync(d=>d.Id==row.DraftId);
   if(draft!=null&&draft.ExpiresAt>now){var confirmed=Decode(row);if(confirmed.Draft.Scope.Weeks.SequenceEqual(current.Draft.Scope.Weeks))result.Add(confirmed);}
  }
  return result.ToArray();
 }
 public async Task<ConfirmedCommand> LoadConfirmed(ClaimsPrincipal p,Guid id){var g=await resources.Require(p,Feature.Search);await using var db=await factory.CreateDbContextAsync();var row=await db.ConfirmedCommands.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id&&x.TenantId==g.TenantId&&x.UserId==g.UserId&&x.SessionId==g.SessionId)??throw new AccessDeniedException("API tìm chỉ nhận ConfirmedCommand, không nhận draft.");if(row.MembershipRevision!=g.Revision||row.PolicyHash!=(await schools.Load(p)).Hash)throw new AccessDeniedException();await resources.ValidateInput(p,row.DataRevision);await LoadDraft(p,row.DraftId);var confirmed=Decode(row);if(confirmed.Draft.DatasetVersion.Revision!=row.DataRevision||confirmed.ConfirmedBy!=g.UserId)throw new AccessDeniedException();return confirmed;}
 public async Task<(ImportedVersion Data,ConfirmedCommand Confirmed,SearchJob Job)> Start(ClaimsPrincipal p,Guid id,bool freshAttempt=false,long? deadlineUtcTicks=null){var confirmed=await LoadConfirmed(p,id);var loaded=await data.Load(p,confirmed.Draft.DatasetVersion.DatasetId);var school=await schools.Load(p);EngineRunner.Prepare(new(confirmed.Draft.TenantId,loaded.Data,confirmed,school,school.Hash));var job=await resources.Start(p,freshAttempt?Guid.NewGuid():id,confirmed.Draft.DatasetVersion.Revision,queued:true,deadlineUtcTicks:deadlineUtcTicks);if(job.State is not("RUNNING" or "QUEUED"))throw new AccessDeniedException("Lượt tìm này đã kết thúc. Cần bản chốt mới.");return(loaded,confirmed,job);}
}
