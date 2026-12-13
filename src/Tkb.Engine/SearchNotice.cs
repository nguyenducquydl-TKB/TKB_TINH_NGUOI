namespace Tkb.Engine;
public sealed record SearchNotice(string Title,string Detail)
{
    public string Reason { get; init; } = "";
    public int Kept { get; init; }
    public static SearchNotice Describe(EngineResult r,EngineCandidate? selection=null)
    {
        var outcome = Outcome(r,selection);
        var scope = r.Evidence?.Proofs.LastOrDefault();
        string reason = r.Termination switch {
            "STOPPED" or "CANCELLED" => "Đã dừng theo yêu cầu.",
            "TIMEOUT" => "Đã hết thời gian của lượt tìm.",
            "NODE_LIMIT" => "Đã đạt giới hạn số trạng thái.",
            "REGION_LIMIT" => "Đã chạm giới hạn vùng tìm.",
            "SCOPE_EXHAUSTED" when scope is { Exhausted:true } => $"Đã xét hết vùng {scope.Scope.VariableLessons} tiết, giữ cố định {scope.Scope.FixedLessons} tiết, cho dời tối đa {scope.Scope.K} tiết.",
            "SCOPE_EXHAUSTED" => "Đã kết thúc việc xét các vùng được chọn.",
            "FAST_REPAIR_FOUND" => "Đã dừng sớm sau khi tìm được lịch hợp lệ.",
            "ALREADY_SATISFIED" => "Đã kiểm tra lịch đầu lượt.",
            "RUNNING" or "QUEUED" => "Lượt tìm đang tiếp tục.",
            "BATCH_COMPLETED" => "Đã hoàn tất việc xét các bản chốt.",
            "STALE" => "Dữ liệu của lượt tìm đã thay đổi.",
            "INPUT_BLOCKED" => "Cần xác nhận thêm dữ liệu.",
            "INTERRUPTED" or "WORKER_UNAVAILABLE" => "Tiến trình tìm lịch bị gián đoạn.",
            "ERROR" or "MODEL_INVALID" => "Bộ giải gặp lỗi.",
            _ => "Lượt tìm đã kết thúc."
        };
        var kept = r.Batch is {} batch
            ? batch.Weeks.Sum(w=>w.Search?.Alternatives.Count(p=>p.Validation?.Valid==true)??0)
            : r.Alternatives.Count(p=>p.Validation?.Valid==true);
        return outcome with { Reason=reason, Kept=kept };
    }
    static SearchNotice Outcome(EngineResult r,EngineCandidate? selection)
    {
        if(r.Termination=="INPUT_BLOCKED")return new("Thiếu dữ liệu để xác nhận phương án",r.Evidence?.MissingData??r.FailureDetail??"Kiểm tra dữ liệu nguồn, phòng, thiết bị và danh sách tham gia.");
        if(r.Termination is "MODEL_INVALID" or "ERROR" or "WORKER_UNAVAILABLE" or "INTERRUPTED")return new("Lỗi bộ giải",r.FailureDetail??$"Lượt tìm dừng ở trạng thái {r.Termination}.");
        if(r.Termination=="STALE")return new("Lịch hoặc bản chốt đã thay đổi","Cần kiểm tra lại yêu cầu trên lịch hiện hành.");
        if(r.Batch is {} batch && r.Alternatives.Length==0){
            int count=batch.Weeks.Count(w=>w.Status=="VALID_SOLUTION");
            return new("Kết quả tìm cùng lúc",$"{count}/{batch.Weeks.Length} tuần có lịch đạt điều kiện của các bản chốt. Xem kết quả và giới hạn của từng tuần bên dưới.");
        }
        var p=selection??r.Alternatives.FirstOrDefault();
        if(p?.Validation?.Valid==true){
            var soft=p.Requirements.Where(x=>x.Strength=="soft"&&x.After>0).ToArray();
            string title=soft.Length>0?"Đạt đủ điều bắt buộc, còn ưu tiên chưa đạt":"Phương án đạt các nguyện vọng đã chốt";
            string detail=$"{p.Objective.MovedLessons} tiết dời, {p.Objective.AffectedTeachers} giáo viên đổi tiết.";
            if(soft.Length>0)detail+=$" Còn {soft.Length} điều kiện ưu tiên, tổng {soft.Sum(x=>x.After)} đơn vị chưa đạt.";
            return new(title,detail);
        }
        if(r.Conclusion=="NO_CHANGE_NEEDED")return new("Lịch hiện tại đã đáp ứng","Kiểm tra ngay trên lịch đầu lượt cho thấy các điều kiện đã đạt.");
        if(r.InfeasibilityProven&&r.Conclusion=="INFEASIBLE_WITHIN_SCOPE"&&r.Evidence?.Proofs.LastOrDefault() is {Exhausted:true,FeasibleWithinScope:false} proof)
            return new("Mâu thuẫn đã được chứng minh trong vùng đã xét",$"Đã xét hết vùng {proof.Scope.VariableLessons} tiết, giữ cố định {proof.Scope.FixedLessons} tiết, tối đa {proof.Scope.K} mã tiết được dời.");
        if(r.BaselineFeasible&&r.BaselineSoftPenalty>0)return new("Lịch gốc đạt đủ bắt buộc, còn ưu tiên chưa đạt","Chưa tìm được cách giảm những ưu tiên còn vướng trên lịch hiện tại.");
        return new("Chưa tìm thấy phương án hợp lệ","Các cách đổi vừa xét chưa đáp ứng đủ yêu cầu và quy tắc của trường. Bạn có thể xem lại giờ, buổi hoặc mức ưu tiên.");
    }
}

