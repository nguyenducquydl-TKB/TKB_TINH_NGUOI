using Tkb.Data;
using Tkb.Engine;
namespace Tkb.Web.Security;
public sealed record ValidationCertificate(Guid TenantId,DatasetVersion BaselineVersion,string BaselineHash,string CandidateHash,Guid WishId,long WishRevision,string WishHash,long RuleSetVersion,string RuleSetHash,long CalendarVersion,string VerifierVersion,string SchoolYearId,int[] Weeks,CalendarDay[] EffectiveDates,string ReportHash,string StructuralValidity,string RequestSatisfaction,string ColleagueProtection,VerificationCoverage[] Coverage){
 [System.Text.Json.Serialization.JsonIgnore] public string Hash=>DataJson.Hash(DataJson.Write(this with{}));
}
public sealed partial class PlanWorkflow {
 // Called only by authenticated server service; no API accepts a client certificate.
 static ValidationCertificate Certify(WorkflowEnvelope e,PlanValidationReport report){
  var v=report.Independent;var c=e.Input.Command;var s=e.Input.School;
  if(!report.Valid||v?.Acceptable!=true||c.Compiled==null)throw new InvalidDataException("Cần chốt lệnh và kiểm định lại trước khi cấp chứng nhận.");
  // Unknown rooms/equipment remain NOT_CHECKED in a scoped proposal. OfficialReasons blocks official output.
  if(v.Coverage.Where(x=>x.Dimension is "Teacher" or "Class").Any(x=>x.Status=="NOT_CHECKED"))throw new InvalidDataException("Chưa kiểm tra đủ hai nguồn GV/HS.");
  return new(e.Input.TenantId,c.Draft.DatasetVersion,e.Input.Snapshot.NormalizedHash,v.CandidateHash,c.ConfirmedCommandId,c.Compiled.Revision,c.Compiled.JsonHash,s.Version,s.Hash,c.Compiled.CalendarVersion,IndependentVerifier.Version,s.AcademicYear,c.Draft.Scope.Weeks,s.CalendarDates.Where(d=>c.Draft.Scope.Weeks.Contains(d.Week)).ToArray(),report.ReportHash,v.StructuralValidity,v.RequestSatisfaction,v.ColleagueProtection,v.Coverage);
 }
}
