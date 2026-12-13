using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
namespace Tkb.Security;
public sealed class AccessDeniedException(string message="Không có quyền thực hiện thao tác trong trường này."):Exception(message);
public sealed record AccessGrant(Guid UserId,Guid SessionId,Guid TenantId,Guid MembershipId,long Revision,SchoolRole Role,string? TeacherCode);
public sealed class AccessService(IDbContextFactory<SecurityDb> factory,SimpleAccessOptions? simple=null) {
 public static readonly string GoogleIssuer="https://accounts.google.com";
 public static string CanonicalIssuer(string issuer)=>issuer is "https://accounts.google.com" or "accounts.google.com"?GoogleIssuer:throw new AccessDeniedException("Issuer không hợp lệ.");
 public static bool Allows(SchoolRole role,Permission permission)=>role==SchoolRole.FULL_OPERATOR ? permission is Permission.Import or Permission.Search or Permission.SubmitPlan or Permission.ReadPlans or Permission.DecidePlan or Permission.ApplyPlan : permission switch {
  Permission.ReadPlans=>role is SchoolRole.BGH_MANAGER or SchoolRole.TKB_SCHEDULER or SchoolRole.INVITED_TEACHER,
  Permission.ManageMembers or Permission.DecidePlan or Permission.ApplyPlan=>role==SchoolRole.BGH_MANAGER,
  Permission.Import=>role==SchoolRole.TKB_SCHEDULER,
  Permission.Search or Permission.SubmitPlan=>role is SchoolRole.TKB_SCHEDULER or SchoolRole.INVITED_TEACHER,
  Permission.SendWish or Permission.ReadOwnTimetable=>role==SchoolRole.TEACHER,
  _=>false
 };
 internal static async Task<(AppUser User,LoginSession Session)> Identity(SecurityDb db,ClaimsPrincipal principal){
  if(principal.Identity?.IsAuthenticated!=true || !Guid.TryParse(principal.FindFirst("uid")?.Value,out var uid)||!Guid.TryParse(principal.FindFirst("sid")?.Value,out var sid))throw new AccessDeniedException("Phiên không hợp lệ.");
  var session=await db.Sessions.SingleOrDefaultAsync(s=>s.Id==sid&&s.UserId==uid);
  var user=await db.Users.SingleOrDefaultAsync(u=>u.Id==uid);
  if(session is null || session.Revoked || session.ExpiresAt<=DateTimeOffset.UtcNow || user is null || user.Locked)throw new AccessDeniedException("Phiên đã hết hạn hoặc bị thu hồi.");
  return(user,session);
 }
 public async Task<bool> IsSchoolApprovalAuthority(SecurityDb db,Guid tenant,Guid userId){
  if(simple?.Enabled!=true)return true;
  string email=simple.OwnerEmail.Trim().ToLowerInvariant();
  return await db.Tenants.AnyAsync(t=>t.Id==tenant&&t.Enabled&&t.Code==simple.SchoolCode)
   &&await db.Users.AnyAsync(u=>u.Id==userId&&!u.Locked&&u.IsSuperAdmin&&u.EmailVerified&&u.Issuer==GoogleIssuer&&u.Email.ToLower()==email);
 }
 public async Task<bool> ValidSession(ClaimsPrincipal principal){await using var db=await factory.CreateDbContextAsync();try{if(simple?.Enabled==true)await RequireInTransaction(db,principal,Permission.ReadPlans);else await Identity(db,principal);return true;}catch(AccessDeniedException){return false;}}
 public async Task<AccessGrant> Require(ClaimsPrincipal principal,Permission permission){
  await using var db=await factory.CreateDbContextAsync();return await RequireInTransaction(db,principal,permission);
 }
 public async Task<AccessGrant> RequireInTransaction(SecurityDb db,ClaimsPrincipal principal,Permission permission){
  var (user,session)=await Identity(db,principal);
  if(session.TenantId is not Guid tenant)throw new AccessDeniedException("Chưa chọn trường đang được cấp quyền.");
  SchoolRole? requiredRole=null;
  if(simple?.Enabled==true){
   if(!user.EmailVerified||user.Issuer!=GoogleIssuer||!await db.Tenants.AnyAsync(t=>t.Id==tenant&&t.Code==simple.SchoolCode&&t.Enabled))throw new AccessDeniedException();
   bool owner=user.IsSuperAdmin&&string.Equals(user.Email,simple.OwnerEmail,StringComparison.OrdinalIgnoreCase);
   if(user.IsSuperAdmin&&!owner)throw new AccessDeniedException();
   requiredRole=owner?SchoolRole.FULL_OPERATOR:SchoolRole.INVITED_TEACHER;
   if(!owner&&!await db.EmailAccesses.AnyAsync(x=>x.TenantId==tenant&&x.UserId==user.Id&&x.Email==user.Email.ToLower()&&x.Enabled))throw new AccessDeniedException("Gmail chưa được chủ sở hữu cấp quyền hoặc đã bị thu hồi.");
  }
  var member=await db.Memberships.SingleOrDefaultAsync(m=>m.UserId==user.Id&&m.TenantId==tenant);
  if(member is null || (requiredRole.HasValue&&member.Role!=requiredRole.Value) || member.State!=MembershipState.ACTIVE || !await db.Tenants.AnyAsync(t=>t.Id==tenant&&t.Enabled)||!Allows(member.Role,permission))throw new AccessDeniedException();
  string? teacher=await db.TeacherLinks.Where(t=>t.MembershipId==member.Id&&t.TenantId==tenant).Select(t=>t.TeacherCode).SingleOrDefaultAsync();
  if(permission is Permission.SendWish or Permission.ReadOwnTimetable && teacher is null)throw new AccessDeniedException("Mã giáo viên chưa được quản trị xác minh.");
  return new(user.Id,session.Id,tenant,member.Id,member.Revision,member.Role,teacher);
 }
 public async Task<LoginSession> SignIn(string issuer,string subject,string name,string email,bool verified){
  issuer=CanonicalIssuer(issuer);if(string.IsNullOrWhiteSpace(subject)||subject.Length>255)throw new AccessDeniedException();
  await using var db=await factory.CreateDbContextAsync();
  var user=await db.Users.SingleOrDefaultAsync(u=>u.Issuer==issuer&&u.Subject==subject);
  if(user==null){user=new(){Issuer=issuer,Subject=subject};db.Users.Add(user);}
  if(user.Locked)throw new AccessDeniedException();
  user.Name=name.Length<=200?name:name[..200];user.Email=email.Length<=320?email:email[..320];user.EmailVerified=verified;
  var session=new LoginSession{UserId=user.Id,ExpiresAt=DateTimeOffset.UtcNow.AddHours(8)};db.Sessions.Add(session);
  db.AuditLogs.Add(new(){ActorId=user.Id,Action="LOGIN",Target=user.Id.ToString(),Reason="Google OIDC validated"});
  await db.SaveChangesAsync();return session;
 }
 public async Task Revoke(ClaimsPrincipal principal,bool all=false){await using var db=await factory.CreateDbContextAsync();var(u,s)=await Identity(db,principal);foreach(var session in await db.Sessions.Where(x=>x.UserId==u.Id&&(all||x.Id==s.Id)).ToListAsync())session.Revoked=true;db.AuditLogs.Add(new(){ActorId=u.Id,Action=all?"LOGOUT_ALL":"LOGOUT",Target=u.Id.ToString()});await db.SaveChangesAsync();}
 void RequireLegacyMode(){if(simple?.Enabled==true)throw new AccessDeniedException("Quản trị quyền truy cập tại trang Cấp quyền Gmail.");}
 public async Task SelectTenant(ClaimsPrincipal p,Guid tenant){RequireLegacyMode();await using var db=await factory.CreateDbContextAsync();var(u,s)=await Identity(db,p);if(!await db.Memberships.AnyAsync(m=>m.UserId==u.Id&&m.TenantId==tenant&&m.State==MembershipState.ACTIVE)||!await db.Tenants.AnyAsync(t=>t.Id==tenant&&t.Enabled))throw new AccessDeniedException();s.TenantId=tenant;await db.SaveChangesAsync();}
 public async Task RequestJoin(ClaimsPrincipal p,string code){RequireLegacyMode();await using var db=await factory.CreateDbContextAsync();var(u,s)=await Identity(db,p);var tenant=await db.Tenants.SingleOrDefaultAsync(t=>t.Code==code&&t.Enabled)??throw new AccessDeniedException("Mã trường chưa hợp lệ.");if(await db.Memberships.AnyAsync(m=>m.UserId==u.Id&&m.TenantId==tenant.Id))throw new AccessDeniedException("Yêu cầu đã tồn tại; xem trạng thái hiện tại.");var m=new Membership{UserId=u.Id,TenantId=tenant.Id};db.Memberships.Add(m);db.AuditLogs.Add(new(){ActorId=u.Id,TenantId=tenant.Id,Action="REQUEST_JOIN",Target=m.Id.ToString(),After=JsonSerializer.Serialize(m)});await db.SaveChangesAsync();}
 public async Task<bool> SuperAdmin(ClaimsPrincipal p){await using var db=await factory.CreateDbContextAsync();var(u,_)=await Identity(db,p);return u.IsSuperAdmin;}
 public async Task ChangeMembership(ClaimsPrincipal p,Guid id,long revision,MembershipState state,SchoolRole role,string reason){RequireLegacyMode();
  if(!Enum.IsDefined(state)||!Enum.IsDefined(role)||string.IsNullOrWhiteSpace(reason)||reason.Trim().Length>500)throw new AccessDeniedException("Cần trạng thái, vai trò hợp lệ và lý do 1–500 ký tự.");
  await using var db=await factory.CreateDbContextAsync();await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);var(u,s)=await Identity(db,p);
  var target=await db.Memberships.SingleOrDefaultAsync(m=>m.Id==id)??throw new AccessDeniedException();
  if(target.UserId==u.Id)throw new AccessDeniedException("Không tự thay trạng thái hoặc quyền của mình.");
  if(!u.IsSuperAdmin){var actor=await db.Memberships.SingleOrDefaultAsync(m=>m.UserId==u.Id&&m.TenantId==s.TenantId);if(actor is null||actor.TenantId!=target.TenantId||actor.State!=MembershipState.ACTIVE||actor.Role!=SchoolRole.BGH_MANAGER||!await db.Tenants.AnyAsync(t=>t.Id==actor.TenantId&&t.Enabled)||target.Role==SchoolRole.BGH_MANAGER||role is SchoolRole.BGH_MANAGER or SchoolRole.FULL_OPERATOR)throw new AccessDeniedException();}
  if(target.Revision!=revision)throw new AccessDeniedException("Bản ghi đã thay đổi. Tải lại trước khi duyệt.");
  var before=JsonSerializer.Serialize(target);target.State=state;target.Role=role;target.Reason=reason.Trim();target.Revision++;
  var after=JsonSerializer.Serialize(target);db.ApprovalHistory.Add(new(){MembershipId=id,ActorId=u.Id,Before=before,After=after,Reason=target.Reason});db.AuditLogs.Add(new(){ActorId=u.Id,TenantId=target.TenantId,Action="MEMBERSHIP_CHANGE",Target=id.ToString(),Before=before,After=after,Reason=target.Reason});await db.SaveChangesAsync();await tx.CommitAsync();
 }
 public async Task LinkTeacher(ClaimsPrincipal p,Guid membershipId,string code,string evidence){RequireLegacyMode();
  if(string.IsNullOrWhiteSpace(code)||code.Length>64||string.IsNullOrWhiteSpace(evidence)||evidence.Length>500)throw new AccessDeniedException("Nhập mã giáo viên và căn cứ xác minh.");
  await using var db=await factory.CreateDbContextAsync();await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);var(u,s)=await Identity(db,p);var m=await db.Memberships.SingleOrDefaultAsync(m=>m.Id==membershipId)??throw new AccessDeniedException();
  if(m.UserId==u.Id||m.State!=MembershipState.ACTIVE||m.Role!=SchoolRole.TEACHER)throw new AccessDeniedException();
  if(!u.IsSuperAdmin&&!await db.Memberships.AnyAsync(a=>a.UserId==u.Id&&a.TenantId==s.TenantId&&a.TenantId==m.TenantId&&a.State==MembershipState.ACTIVE&&a.Role==SchoolRole.BGH_MANAGER))throw new AccessDeniedException();
  if(!await db.Tenants.AnyAsync(t=>t.Id==m.TenantId&&t.Enabled))throw new AccessDeniedException();
  code=code.Trim();if(await db.TeacherLinks.AnyAsync(l=>l.TenantId==m.TenantId&&l.TeacherCode==code&&l.MembershipId!=m.Id))throw new AccessDeniedException("Mã giáo viên đã gán cho người khác. Xác minh lại, không ghép theo tên.");
  var link=await db.TeacherLinks.SingleOrDefaultAsync(l=>l.MembershipId==m.Id);var before=JsonSerializer.Serialize(link);if(link==null){link=new(){MembershipId=m.Id,TenantId=m.TenantId};db.TeacherLinks.Add(link);}link.TeacherCode=code;link.VerifiedBy=u.Id;link.VerifiedAt=DateTimeOffset.UtcNow;link.Evidence=evidence.Trim();m.Revision++;
  db.AuditLogs.Add(new(){ActorId=u.Id,TenantId=m.TenantId,Action="TEACHER_LINK",Target=m.Id.ToString(),Before=before,After=JsonSerializer.Serialize(link),Reason=evidence});await db.SaveChangesAsync();await tx.CommitAsync();
 }
 public async Task CreateTenant(ClaimsPrincipal p,string code,string name){RequireLegacyMode();await using var db=await factory.CreateDbContextAsync();var(u,_)=await Identity(db,p);if(!u.IsSuperAdmin||!System.Text.RegularExpressions.Regex.IsMatch(code,"^[A-Z0-9-]{3,32}$")||string.IsNullOrWhiteSpace(name)||name.Length>200)throw new AccessDeniedException();var t=new Tenant{Code=code,Name=name.Trim()};db.Tenants.Add(t);db.AuditLogs.Add(new(){ActorId=u.Id,TenantId=t.Id,Action="CREATE_TENANT",Target=t.Id.ToString(),After=JsonSerializer.Serialize(t),Reason="Created by SaaS operator"});await db.SaveChangesAsync();}
}
