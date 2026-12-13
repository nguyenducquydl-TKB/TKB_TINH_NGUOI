namespace Tkb.Security;
public static class BootstrapIdentity {
 public static void Require(AppUser user,string? ownerEmail){
  if(user.Locked||!user.EmailVerified||user.Issuer!=AccessService.GoogleIssuer||string.IsNullOrWhiteSpace(user.Subject))
   throw new InvalidOperationException("Require an unlocked verified Google subject.");
  if(!string.IsNullOrWhiteSpace(ownerEmail)&&!string.Equals(user.Email,ownerEmail.Trim(),StringComparison.OrdinalIgnoreCase))
   throw new InvalidOperationException("Identity does not match configured owner.");
 }
}
