using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
namespace Tkb.Security;
public sealed class SimpleAccessOptions {
 public bool Enabled {get;set;}
 public string OwnerEmail {get;set;}="nguyenducquydl@gmail.com";
 public string SchoolCode {get;set;}="TKB-PRIMARY";
 public string SchoolName {get;set;}="Trường của tôi";
}
public sealed class EmailAccess {
 public string Email {get;set;}="";
 public Guid TenantId {get;set;}
 public Guid? UserId {get;set;}
 public bool Enabled {get;set;}
 public long Revision {get;set;}
}
public sealed class SimpleAccessService(IDbContextFactory<SecurityDb> factory,SimpleAccessOptions options){
 static string Email(string value){if(string.IsNullOrWhiteSpace(value)||value.Length>254)throw new AccessDeniedException("Gmail chưa hợp lệ.");var email=value.Trim().ToLowerInvariant();if(!System.Text.RegularExpressions.Regex.IsMatch(email,@"^[a-z0-9._%+\-]+@gmail\.com$"))throw new AccessDeniedException("Nhập địa chỉ Gmail hợp lệ.");return email;}
 void On(){if(!options.Enabled)throw new AccessDeniedException();}
 public async Task RequireInvitedLogin(string address, bool emailVerified){
  On();
  if(!emailVerified)throw new AccessDeniedException("Google chưa xác minh Gmail.");
  var email=Email(address);
  if(email==Email(options.OwnerEmail))return;
  await using var db=await factory.CreateDbContextAsync();
  var invited=await (from grant in db.EmailAccesses
                     join school in db.Tenants on grant.TenantId equals school.Id
                     where grant.Email==email && grant.Enabled && school.Enabled && school.Code==options.SchoolCode
                     select grant.Email).AnyAsync();
  if(!invited)throw new AccessDeniedException("Gmail chưa được cấp quyền.");
 }
 async Task<(AppUser,Tenant)> Owner(SecurityDb db,ClaimsPrincipal p){
  On();var(u,s)=await AccessService.Identity(db,p);
  if(!u.IsSuperAdmin||!u.EmailVerified||u.Issuer!=AccessService.GoogleIssuer||!string.Equals(u.Email,options.OwnerEmail,StringComparison.OrdinalIgnoreCase))throw new AccessDeniedException();
  var t=await db.Tenants.SingleAsync(t=>t.Code==options.SchoolCode&&t.Enabled);
  if(s.TenantId!=t.Id)throw new AccessDeniedException();return(u,t);
 }
 public async Task<bool> Open(LoginSession session){
  if(!options.Enabled)return false;
  await using var db=await factory.CreateDbContextAsync();await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
  var u=await db.Users.SingleAsync(u=>u.Id==session.UserId);
  if(u.Locked||!u.EmailVerified||u.Issuer!=AccessService.GoogleIssuer||string.IsNullOrWhiteSpace(u.Subject))throw new AccessDeniedException("Cần Gmail đã được Google xác thực.");
  var email=Email(u.Email);var owner=email==Email(options.OwnerEmail);
  if(u.IsSuperAdmin&&!owner)throw new AccessDeniedException();
  // Never transfer an existing email grant between Google subjects.
  if(await db.Users.AnyAsync(x=>x.Id!=u.Id&&x.Email.ToLower()==email))throw new AccessDeniedException("Email có nhiều danh tính; cần xác minh trước khi cấp quyền.");
  var t=await db.Tenants.SingleOrDefaultAsync(t=>t.Code==options.SchoolCode);
  if(owner){
   if(await db.Users.AnyAsync(x=>x.IsSuperAdmin&&x.Id!=u.Id))throw new AccessDeniedException("Đã có chủ quản trị khác; không tự thay thế.");
   if(!u.IsSuperAdmin){u.IsSuperAdmin=true;db.AuditLogs.Add(new(){ActorId=u.Id,Action="OWNER_GOOGLE_ACTIVATED",Target=u.Id.ToString(),Reason="Configured Gmail, verified Google issuer/subject"});}
   if(t==null){t=new Tenant{Code=options.SchoolCode,Name=options.SchoolName};db.Tenants.Add(t);}
  }
  if(t==null||!t.Enabled){await tx.RollbackAsync();return false;}
  if(!owner){
   var grant=await db.EmailAccesses.SingleOrDefaultAsync(x=>x.Email==email&&x.TenantId==t.Id);
   if(grant==null||!grant.Enabled){await tx.RollbackAsync();return false;}
   if(grant.UserId!=null&&grant.UserId!=u.Id)throw new AccessDeniedException("Gmail đã gắn với danh tính khác.");
   grant.UserId=u.Id;
  }
  var m=await db.Memberships.SingleOrDefaultAsync(x=>x.UserId==u.Id&&x.TenantId==t.Id);
  var role=owner?SchoolRole.FULL_OPERATOR:SchoolRole.INVITED_TEACHER;
  if(m==null){m=new Membership{UserId=u.Id,TenantId=t.Id,State=MembershipState.ACTIVE,Role=role,Reason="Chủ sở hữu cấp quyền sử dụng"};db.Memberships.Add(m);}
  else if(m.State==MembershipState.PENDING_APPROVAL){m.State=MembershipState.ACTIVE;m.Role=role;m.Revision++;}
  else if(m.State!=MembershipState.ACTIVE)throw new AccessDeniedException("Quyền đã bị khóa/thu hồi; liên hệ chủ sở hữu.");
  else if(m.Role!=role){m.Role=role;m.Revision++;}
  var stored=await db.Sessions.SingleAsync(s=>s.Id==session.Id&&s.UserId==u.Id&&!s.Revoked);stored.TenantId=t.Id;session.TenantId=t.Id;
  await db.SaveChangesAsync();await tx.CommitAsync();return true;
 }
 public async Task<Guid> OwnerTenant(ClaimsPrincipal p){await using var db=await factory.CreateDbContextAsync();var (_,tenant)=await Owner(db,p);return tenant.Id;}
 public async Task<List<EmailAccess>> List(ClaimsPrincipal p){await using var db=await factory.CreateDbContextAsync();var(_,t)=await Owner(db,p);return await db.EmailAccesses.Where(x=>x.TenantId==t.Id).OrderBy(x=>x.Email).ToListAsync();}
 public async Task Set(ClaimsPrincipal p,string address,bool enabled,long? expectedRevision){
  var email=Email(address);if(email==Email(options.OwnerEmail))throw new AccessDeniedException("Không sửa quyền chủ sở hữu tại đây.");
  await using var db=await factory.CreateDbContextAsync();await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);var(u,t)=await Owner(db,p);
  var row=await db.EmailAccesses.SingleOrDefaultAsync(x=>x.Email==email&&x.TenantId==t.Id);
  if(row==null){if(expectedRevision!=null)throw new AccessDeniedException("Danh sách đã thay đổi.");row=new EmailAccess{Email=email,TenantId=t.Id};db.EmailAccesses.Add(row);}
  else if(expectedRevision!=row.Revision)throw new AccessDeniedException("Gmail đã có trong danh sách; tải lại trước khi sửa.");
  row.Enabled=enabled;row.Revision++;
  if(row.UserId is Guid id){
   var m=await db.Memberships.SingleOrDefaultAsync(x=>x.UserId==id&&x.TenantId==t.Id);
   if(m!=null){m.State=enabled?MembershipState.ACTIVE:MembershipState.LOCKED;m.Revision++;}
   foreach(var s in await db.Sessions.Where(x=>x.UserId==id&&x.TenantId==t.Id).ToArrayAsync())s.Revoked=true;
  }
  db.AuditLogs.Add(new(){ActorId=u.Id,TenantId=t.Id,Action=enabled?"EMAIL_ACCESS_GRANTED":"EMAIL_ACCESS_REVOKED",Target=email,Reason="Owner explicit decision"});await db.SaveChangesAsync();await tx.CommitAsync();
 }
}
