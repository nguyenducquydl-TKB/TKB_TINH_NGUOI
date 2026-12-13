using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Tkb.Security;
namespace Tkb.Web.Security;
public static class AuthEndpoints {
 public static void MapTkbAuth(this WebApplication app){
  app.MapPost("/admin/email-access",async(HttpContext h,IAntiforgery csrf,SimpleAccessService access)=>{await csrf.ValidateRequestAsync(h);var f=await h.Request.ReadFormAsync();await access.OwnerTenant(h.User);if(!bool.TryParse(f["enabled"],out var enabled))return Results.BadRequest("Trạng thái quyền chưa hợp lệ.");long? revision=null;if(!string.IsNullOrEmpty(f["revision"])){if(!long.TryParse(f["revision"],out var n)||n<0)return Results.LocalRedirect("/cap-quyen?result=conflict");revision=n;}try{await access.Set(h.User,f["email"]!,enabled,revision);}catch(AccessDeniedException){return Results.LocalRedirect("/cap-quyen?result=conflict");}return Results.LocalRedirect(enabled?"/cap-quyen?result=granted":"/cap-quyen?result=revoked");});
  app.MapPost("/auth/google",async(HttpContext h,IAntiforgery csrf)=>{await csrf.ValidateRequestAsync(h);await h.ChallengeAsync("google",new AuthenticationProperties{RedirectUri="/account"});}).AllowAnonymous();
  app.MapPost("/auth/logout",async(HttpContext h,IAntiforgery csrf,AccessService access)=>{await csrf.ValidateRequestAsync(h);await access.Revoke(h.User);await h.SignOutAsync("tkb-cookie");return Results.LocalRedirect("/login");});
  app.MapPost("/auth/logout-all",async(HttpContext h,IAntiforgery csrf,AccessService access)=>{await csrf.ValidateRequestAsync(h);await access.Revoke(h.User,true);await h.SignOutAsync("tkb-cookie");return Results.LocalRedirect("/login");});
  app.MapPost("/account/select",async(HttpContext h,IAntiforgery csrf,AccessService access)=>{await csrf.ValidateRequestAsync(h);var f=await h.Request.ReadFormAsync();await access.SelectTenant(h.User,Guid.Parse(f["tenant"]!));return Results.LocalRedirect("/account");});
  app.MapPost("/account/join",async(HttpContext h,IAntiforgery csrf,AccessService access)=>{await csrf.ValidateRequestAsync(h);var f=await h.Request.ReadFormAsync();await access.RequestJoin(h.User,f["code"].ToString().Trim().ToUpperInvariant());return Results.LocalRedirect("/account");});
  app.MapPost("/admin/membership",async(HttpContext h,IAntiforgery csrf,AccessService access)=>{await csrf.ValidateRequestAsync(h);var f=await h.Request.ReadFormAsync();await access.ChangeMembership(h.User,Guid.Parse(f["id"]!),long.Parse(f["revision"]!),Enum.Parse<MembershipState>(f["state"]!),Enum.Parse<SchoolRole>(f["role"]!),f["reason"]!);return Results.LocalRedirect("/admin-access");});
  app.MapPost("/admin/teacher-link",async(HttpContext h,IAntiforgery csrf,AccessService access)=>{await csrf.ValidateRequestAsync(h);var f=await h.Request.ReadFormAsync();await access.LinkTeacher(h.User,Guid.Parse(f["id"]!),f["code"]!,f["evidence"]!);return Results.LocalRedirect("/admin-access");});
  app.MapPost("/admin/tenant",async(HttpContext h,IAntiforgery csrf,AccessService access)=>{await csrf.ValidateRequestAsync(h);var f=await h.Request.ReadFormAsync();await access.CreateTenant(h.User,f["code"]!,f["name"]!);return Results.LocalRedirect("/admin-access");});
 }
}
