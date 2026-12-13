namespace Tkb.Engine;
public sealed record SearchAdvice(string Code, string Message, bool RequiresNewConfirmation = true);
public static class SearchConclusions
{
    // Beam search never supplies a proof of global optimality or infeasibility.
    public static string Decide(string termination, bool hasFeasible, string outcome) => termination switch
    {
        "STOPPED" or "CANCELLED" => "CANCELLED",
        "MODEL_INVALID" or "ERROR" or "INTERRUPTED" or "STALE" or "WORKER_UNAVAILABLE" => "ERROR",
        "INPUT_BLOCKED"=>"DATA_INCOMPLETE",
        "RUNNING" or "QUEUED" => "SEARCHING",
        _ when hasFeasible => "FOUND_FEASIBLE",
        "TIMEOUT" => "TIME_LIMIT_NO_SOLUTION",
        "NODE_LIMIT" => "RESOURCE_LIMIT_NO_SOLUTION",
        _ when outcome == "NO_CHANGE_NEEDED" => "NO_CHANGE_NEEDED",
        _ => "SEARCH_LIMIT_NO_SOLUTION"
    };
    public static SearchAdvice[] Advice(string termination, string outcome)
    {
        if (termination is "RUNNING" or "QUEUED") return [];
        if (termination is "STOPPED" or "CANCELLED") return [new("REVIEW_STOP", "Lượt tìm đã bị dừng. Rà soát lại lệnh và chốt bản mới nếu muốn tìm tiếp.")];
        if (outcome == "NO_CHANGE_NEEDED" && termination is not ("TIMEOUT" or "NODE_LIMIT" or "ERROR")) return [];
        return [new("KNOWN_LIMITS", "Lượt tìm có giới hạn thời gian, trạng thái, vùng biến và K. Chỉ dùng chứng chỉ phạm vi cụ thể được trả kèm; hết giờ không chứng minh vô nghiệm."),
            new("REVIEW_SCOPE", "Lựa chọn: kiểm tra phạm vi tuần, tiết khóa và ngưỡng bất lợi; nếu thay điều kiện, tạo draft và chốt lại trước lượt mới."),
            new("REVIEW_BUDGET", "Lựa chọn: yêu cầu người vận hành xem xét ngân sách trong giới hạn gói. Không tự tăng ngân sách hoặc nới ràng buộc.")];
    }
}
