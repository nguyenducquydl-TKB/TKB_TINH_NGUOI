using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Tkb.Security;

var folder=Directory.CreateTempSubdirectory("tkb-gmail-");
var factory=new PooledDbContextFactory<SecurityDb>(new DbContextOptionsBuilder<SecurityDb>().UseSqlite($"Data Source={Path.Combine(folder.FullName,"accounts.db")};Pooling=False").Options);
var options=new SimpleAccessOptions{Enabled=true};
var grants=new SimpleAccessService(factory,options);
var users=new AccessService(factory,options);
const string guest="teacher-qa@gmail.com";
static ClaimsPrincipal Principal(LoginSession s)=>new(new ClaimsIdentity([new Claim("uid",s.UserId.ToString()),new Claim("sid",s.Id.ToString())],"local-check"));
static void Check(bool value,string name){if(!value)throw new InvalidOperationException(name);Console.WriteLine("PASS "+name);}
static async Task Denied(Func<Task> action,string name){try{await action();}catch(AccessDeniedException){Check(true,name);return;}throw new InvalidOperationException(name);}
try{
    await using(var db=await factory.CreateDbContextAsync())await db.Database.EnsureCreatedAsync();
    await Denied(()=>grants.RequireInvitedLogin(options.OwnerEmail,false),"Unverified owner rejected");
    await Denied(()=>grants.RequireInvitedLogin(guest,true),"Unlisted teacher rejected before creating identity");
    await using(var db=await factory.CreateDbContextAsync())Check(!await db.Users.AnyAsync()&&!await db.Sessions.AnyAsync(),"Denied preflight writes no personal data");
    await grants.RequireInvitedLogin(options.OwnerEmail,true);
    var owner=await users.SignIn(AccessService.GoogleIssuer,"owner","Owner",options.OwnerEmail,true);
    Check(await grants.Open(owner),"Verified configured owner activated");
    var principal=Principal(owner);
    await grants.Set(principal,guest,true,null);
    await grants.RequireInvitedLogin(guest.ToUpperInvariant(),true);
    var first=await users.SignIn(AccessService.GoogleIssuer,"teacher","Teacher",guest,true);
    Check(await grants.Open(first),"Invited Gmail can access school");
    var teacher=Principal(first);
    Check((await users.Require(teacher,Permission.Search)).Role==SchoolRole.INVITED_TEACHER,"Teacher can request timetable changes");
    await Denied(()=>grants.Set(teacher,"another@gmail.com",true,null),"Only owner grants access");
    await Denied(()=>users.Require(teacher,Permission.Import),"Teacher cannot replace school timetable");
    await Denied(()=>users.Require(teacher,Permission.ApplyPlan),"Teacher cannot apply a timetable");
    await grants.Set(principal,guest,false,(await grants.List(principal)).Single().Revision);
    await Denied(()=>grants.RequireInvitedLogin(guest,true),"Revoked address denied at sign-in");
    Check(!await users.ValidSession(teacher),"Previously active session revoked");
    await grants.Set(principal,guest,true,(await grants.List(principal)).Single().Revision);
    Check(!await users.ValidSession(teacher),"Restoring access leaves old session revoked");
    var second=await users.SignIn(AccessService.GoogleIssuer,"teacher","Teacher",guest,true);
    Check(await grants.Open(second),"Restored teacher can start a new session");
    var other=await users.SignIn(AccessService.GoogleIssuer,"different","Other",guest,true);
    await Denied(()=>grants.Open(other),"Grant remains bound to original Google subject");
    await Denied(()=>grants.Set(principal,options.OwnerEmail,false,null),"Owner address cannot be revoked from teacher form");
}finally{folder.Delete(true);}
