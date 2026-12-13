using Tkb.Data;
namespace Tkb.Engine;

public sealed record OfficialGateDecision(bool CanApply, bool CanExport, string[] Reasons, PlanValidationReport Validation);
public static class ValidationReceipt
{
    // A receipt is evidence, never authority. Recompute it before returning or consuming a server-held plan.
    public static PlanValidationReport Recheck(ValidationContext context, PlanDocument plan, PlanValidationReport? receipt, string expectedPlanHash)
    {
        var fresh = PlanValidator.Check(context, plan);
        if (!fresh.Valid || receipt == null || receipt.Binding.ValidatorVersion != PlanValidator.Version ||
            receipt.Binding != fresh.Binding || receipt.ReportHash != fresh.ReportHash || expectedPlanHash != fresh.Binding.PlanHash)
            throw new InvalidDataException("REVALIDATION_REQUIRED: phương án hoặc biên bản không còn khớp phiên dữ liệu, lệnh, cấu hình, planHash và validator.");
        return fresh;
    }
    public static OfficialGateDecision ClosedGate(PlanValidationReport fresh, string conclusion)
    {
        var reasons = new List<string>();
        if (!fresh.Valid) reasons.Add("Kiểm định phương án không đạt.");
        if (conclusion != "FOUND_FEASIBLE") reasons.Add("Lượt tìm chưa kết thúc với phương án khả thi để đề nghị duyệt; dừng/hết giới hạn không đồng nghĩa đã giải quyết.");
        reasons.Add("Chưa nghiệm thu dữ liệu thật và nền Q77_10 đầy đủ.");
        reasons.Add("Quy trình BGH phê duyệt bất biến, áp dụng và xuất chính thức chưa được mở ở RC6.");
        return new(false, false, reasons.ToArray(), fresh);
    }
}
