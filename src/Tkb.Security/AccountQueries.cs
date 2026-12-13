using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
namespace Tkb.Security;
public sealed class MemberRow {public Guid Id{get;set;} public Guid TenantId{get;set;} public string Tenant{get;set;}=""; public string Name{get;set;}=""; public string Email{get;set;}=""; public MembershipState State{get;set;} public SchoolRole Role{get;set;} public long Revision{get;set;} public string Reason{get;set;}=""; public string? TeacherCode{get;set;}}
public sealed record AccountView(Guid UserId,string Name,string Email,bool SuperAdmin,Guid? SelectedTenant,List<MemberRow> Memberships);
public sealed class AccountQueries(IDbContextFactory<SecurityDb> factory){
 static IQueryable<MemberRow> Rows(SecurityDb db)=>from m in db.Memberships join u in db.Users on m.UserId equals u.Id join t in db.Tenants on m.TenantId equals t.Id join link in db.TeacherLinks on m.Id equals link.MembershipId into links from link in links.DefaultIfEmpty() select new MemberRow {Id=m.Id,TenantId=t.Id,Tenant=t.Name,Name=u.Name,Email=u.Email,State=m.State,Role=m.Role,Revision=m.Revision,Reason=m.Reason,TeacherCode=link==null?null:link.TeacherCode};
 public async Task<List<Tenant>> TenantOptions(ClaimsPrincipal p){await using var db=await factory.CreateDbContextAsync();var(u,s)=await AccessService.Identity(db,p);if(u.IsSuperAdmin)return await db.Tenants.OrderBy(t=>t.Name).ToListAsync();return await db.Tenants.Where(t=>t.Id==s.TenantId&&t.Enabled).ToListAsync();}
 public async Task<AccountView> Own(ClaimsPrincipal p){await using var db=await factory.CreateDbContextAsync();var(u,s)=await AccessService.Identity(db,p);var ids=db.Memberships.Where(m=>m.UserId==u.Id).Select(m=>m.Id);return new(u.Id,u.Name,u.Email,u.IsSuperAdmin,s.TenantId,await Rows(db).Where(r=>ids.Contains(r.Id)).ToListAsync());}
 public async Task<List<MemberRow>> Admin(ClaimsPrincipal p,Guid? tenant,MembershipState? state,string? search){
  await using var db=await factory.CreateDbContextAsync();var(u,s)=await AccessService.Identity(db,p);
  if(!u.IsSuperAdmin){if(s.TenantId==null||!await db.Memberships.AnyAsync(m=>m.UserId==u.Id&&m.TenantId==s.TenantId&&m.State==MembershipState.ACTIVE&&m.Role==SchoolRole.BGH_MANAGER)||!await db.Tenants.AnyAsync(t=>t.Id==s.TenantId&&t.Enabled))throw new AccessDeniedException();if(tenant!=null&&tenant!=s.TenantId)throw new AccessDeniedException();tenant=s.TenantId;}
  var q=Rows(db);if(tenant!=null)q=q.Where(r=>r.TenantId==tenant);if(state!=null)q=q.Where(r=>r.State==state);
  if(!string.IsNullOrWhiteSpace(search)){search=search.Trim();if(search.Length>100)throw new AccessDeniedException();q=q.Where(r=>r.Name.Contains(search)||r.Email.Contains(search)||(r.TeacherCode!=null&&r.TeacherCode.Contains(search)));}
  return await q.OrderBy(r=>r.Tenant).ThenBy(r=>r.Name).Take(100).ToListAsync();
 }
 public async Task<List<AuditLog>> Audit(ClaimsPrincipal p){await using var db=await factory.CreateDbContextAsync();var(u,s)=await AccessService.Identity(db,p);if(!u.IsSuperAdmin&&(!await db.Memberships.AnyAsync(m=>m.UserId==u.Id&&m.TenantId==s.TenantId&&m.State==MembershipState.ACTIVE&&m.Role==SchoolRole.BGH_MANAGER)||!await db.Tenants.AnyAsync(t=>t.Id==s.TenantId&&t.Enabled)))throw new AccessDeniedException();return await db.AuditLogs.Where(a=>u.IsSuperAdmin||a.TenantId==s.TenantId).OrderByDescending(a=>a.At).Take(100).ToListAsync();}
}
