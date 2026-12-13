using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Tkb.Security;
namespace Tkb.Web.Security;
public static class AuthSetup {
 public const string ValidatedIssuerKey=".tkb.validated-google-issuer";
 public static void AddTkbSecurity(this WebApplicationBuilder b){
  b.Services.AddScoped<SchoolPolicySetupService>();
  var connection=b.Configuration.GetConnectionString("Security")??throw new InvalidOperationException("Configure ConnectionStrings__Security on server.");
  var origin=b.Configuration["Auth:PublicOrigin"]??throw new InvalidOperationException("Configure Auth__PublicOrigin.");
  if(!Uri.TryCreate(origin,UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.AbsolutePath!="/"||uri.Query!=""||uri.Fragment!=""||uri.UserInfo!="")throw new InvalidOperationException("PublicOrigin must be an HTTPS origin.");
  string id=b.Configuration["Auth:Google:ClientId"]??throw new InvalidOperationException("Configure Google ClientId.");
  string secret=b.Configuration["Auth:Google:ClientSecret"]??throw new InvalidOperationException("Configure Google ClientSecret through server secret store.");
  var contest=new ContestOptions();if(b.Configuration.GetSection("Contest:Features").Exists())contest.Features=[];b.Configuration.GetSection("Contest").Bind(contest);
  if(contest.Features.Any(f=>!Enum.TryParse<Feature>(f,false,out var parsed)||!Enum.IsDefined(parsed)))throw new InvalidOperationException("Invalid contest feature allowlist.");
  if(contest.Plan!="CONTEST_FREE")throw new InvalidOperationException("Unsupported server plan.");
  if(b.Configuration.GetValue<bool>("Demo:Enabled"))throw new InvalidOperationException("Demo is a separate static fixture preview; never enable demo identity in this host.");
  if(!b.Environment.IsDevelopment()&&b.Configuration.GetValue<bool>("Workflow:DemoData"))throw new InvalidOperationException("Demo workflow data is development-only.");
  var simple=new SimpleAccessOptions();b.Configuration.GetSection("SimpleAccess").Bind(simple);b.Services.AddSingleton(simple);b.Services.AddScoped<SimpleAccessService>();
  if(!simple.Enabled || !string.Equals(simple.OwnerEmail,b.Configuration["Bootstrap:OwnerEmail"],StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(simple.OwnerEmail))
   throw new InvalidOperationException("Cần bật cấp quyền Gmail và cấu hình cùng một Gmail chủ sở hữu.");
  if(string.IsNullOrWhiteSpace(secret)||secret.StartsWith("REPLACE_",StringComparison.OrdinalIgnoreCase)||!id.EndsWith(".apps.googleusercontent.com",StringComparison.OrdinalIgnoreCase)||id.StartsWith("REPLACE_",StringComparison.OrdinalIgnoreCase))
   throw new InvalidOperationException("Cần cấu hình OAuth Web của Google cho máy chủ.");
  b.Services.AddSingleton(contest);b.Services.AddSearchServices(b.Configuration);
  if(b.Configuration.GetValue<bool>("Engine:EmbeddedWorker")) {if(!b.Environment.IsDevelopment())throw new InvalidOperationException("Embedded worker is development-only; run Tkb.Worker separately in production.");b.Services.AddHostedService<SearchBackgroundService>();}
  b.Services.AddDbContextFactory<SecurityDb>(o=>SchoolDatabase.Configure(o,b.Configuration));b.Services.AddScoped<AccessService>();b.Services.AddScoped<AccountQueries>();b.Services.AddScoped<WorkspaceOverview>();
  b.Services.AddDataProtection().SetApplicationName("TKB.TinhNguoi.Auth.v1").PersistKeysToFileSystem(new DirectoryInfo(b.Configuration["Auth:KeyPath"]??throw new InvalidOperationException("Configure Auth__KeyPath with private persistent storage.")));
  b.Services.AddAntiforgery(o=>{o.Cookie.Name="__Host-tkb-csrf";o.Cookie.SecurePolicy=CookieSecurePolicy.Always;o.Cookie.HttpOnly=true;o.Cookie.SameSite=SameSiteMode.Strict;});
  b.Services.AddAuthentication(o=>{o.DefaultScheme="tkb-cookie";o.DefaultChallengeScheme="tkb-cookie";})
   .AddCookie("tkb-cookie",o=>{
    o.Cookie.Name="__Host-tkb-session";o.Cookie.Path="/";o.Cookie.HttpOnly=true;o.Cookie.SecurePolicy=CookieSecurePolicy.Always;o.Cookie.SameSite=SameSiteMode.Lax;
    o.LoginPath="/login";o.AccessDeniedPath="/account";o.ExpireTimeSpan=TimeSpan.FromHours(8);o.SlidingExpiration=false;
    o.Events.OnValidatePrincipal=async ctx=>{if(ctx.Principal==null||!await ctx.HttpContext.RequestServices.GetRequiredService<AccessService>().ValidSession(ctx.Principal)){ctx.RejectPrincipal();await ctx.HttpContext.SignOutAsync("tkb-cookie");}};
    o.Events.OnRedirectToLogin=ctx=>{if(ctx.Request.Path.StartsWithSegments("/api")||ctx.Request.Path.StartsWithSegments("/_blazor")){ctx.Response.StatusCode=401;}else ctx.Response.Redirect("/login");return Task.CompletedTask;};
    o.Events.OnRedirectToAccessDenied=ctx=>{ctx.Response.StatusCode=403;return Task.CompletedTask;};
   }).AddOpenIdConnect("google",o=>{
    o.Authority=AccessService.GoogleIssuer;o.RequireHttpsMetadata=true;o.ClientId=id;o.ClientSecret=secret;o.SignInScheme="tkb-cookie";
    o.ResponseType="code";o.UsePkce=true;o.MapInboundClaims=false;o.SaveTokens=false;o.GetClaimsFromUserInfoEndpoint=false;o.CallbackPath="/signin-google";
    o.Scope.Clear();foreach(var scope in new[]{"openid","profile","email"})o.Scope.Add(scope);
    o.ProtocolValidator.RequireNonce=true;o.ProtocolValidator.RequireState=true;o.ProtocolValidator.NonceLifetime=TimeSpan.FromMinutes(10);
    o.CorrelationCookie.SecurePolicy=CookieSecurePolicy.Always;o.NonceCookie.SecurePolicy=CookieSecurePolicy.Always;
    o.TokenValidationParameters=new TokenValidationParameters {ValidAlgorithms=new[]{SecurityAlgorithms.RsaSha256},ValidateIssuer=true,ValidIssuers=new[]{AccessService.GoogleIssuer,"accounts.google.com"},ValidateAudience=true,ValidAudience=id,ValidateLifetime=true,RequireExpirationTime=true,RequireSignedTokens=true,ValidateIssuerSigningKey=true,ClockSkew=TimeSpan.FromMinutes(1),NameClaimType="name"};
    o.Events.OnRedirectToIdentityProvider=ctx=>{ctx.ProtocolMessage.RedirectUri=origin.TrimEnd('/')+"/signin-google";return Task.CompletedTask;};
    o.Events.OnTokenValidated=ctx=>{
     // ClaimActions removes iss later. Preserve only the already validated issuer.
     (ctx.Properties??throw new SecurityTokenInvalidIssuerException()).Items[ValidatedIssuerKey]=AccessService.CanonicalIssuer(ctx.SecurityToken.Issuer);
     return Task.CompletedTask;
    };
    o.Events.OnTicketReceived=async ctx=>{
     try{
      var identity=ctx.Principal??throw new AccessDeniedException();
      if(ctx.Properties==null||!ctx.Properties.Items.Remove(ValidatedIssuerKey,out var issuer)||issuer!=AccessService.GoogleIssuer)throw new SecurityTokenInvalidIssuerException();
      var access=ctx.HttpContext.RequestServices.GetRequiredService<AccessService>();
      var email=identity.FindFirstValue("email")??"";
      bool verified=string.Equals(identity.FindFirstValue("email_verified"),"true",StringComparison.OrdinalIgnoreCase);
      var grants=ctx.HttpContext.RequestServices.GetRequiredService<SimpleAccessService>();
      await grants.RequireInvitedLogin(email,verified);
      var session=await access.SignIn(issuer,identity.FindFirstValue("sub")??"",identity.FindFirstValue("name")??"",email,verified);
      var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("uid",session.UserId.ToString()),new Claim("sid",session.Id.ToString())},"tkb-cookie"));
      bool direct;try{direct=await grants.Open(session);if(!direct)throw new AccessDeniedException();}catch{await access.Revoke(principal);throw;}
      ctx.Principal=principal;ctx.Properties.IsPersistent=false;ctx.Properties.ExpiresUtc=session.ExpiresAt;ctx.ReturnUri=direct?"/":"/account";
     }catch(Exception e)when(e is AccessDeniedException or SecurityTokenInvalidIssuerException){ctx.HandleResponse();ctx.Response.Redirect(e is SecurityTokenInvalidIssuerException?"/login?error=issuer":"/login?error=access");}
    };
    o.Events.OnRemoteFailure=ctx=>{ctx.HandleResponse();ctx.Response.Redirect("/login?error=oidc");return Task.CompletedTask;};
   });
  b.Services.AddAuthorization(o=>{
   o.FallbackPolicy=new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
   foreach(var permission in Enum.GetValues<Permission>())o.AddPolicy(permission.ToString(),p=>p.RequireAuthenticatedUser().AddRequirements(new SchoolPermission(permission)));
  });
  b.Services.AddScoped<IAuthorizationHandler,SchoolPermissionHandler>();b.Services.AddCascadingAuthenticationState();
 }
}
public sealed record SchoolPermission(Permission Permission):IAuthorizationRequirement;
public sealed class SchoolPermissionHandler(AccessService access):AuthorizationHandler<SchoolPermission>{protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context,SchoolPermission requirement){try{await access.Require(context.User,requirement.Permission);context.Succeed(requirement);}catch(AccessDeniedException){}}}
