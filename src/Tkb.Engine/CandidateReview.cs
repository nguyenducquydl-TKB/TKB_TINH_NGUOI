using Tkb.Data;
namespace Tkb.Engine;

public static class CandidateReview
{
    public static PlanValidationReport Verify(EngineInput input,ValidationContext context,EngineCandidate candidate,bool batchObjective=false)
    {
        if(candidate.PlanHash.Length!=64||candidate.Id!=candidate.PlanHash[..24])throw new InvalidDataException("REVALIDATION_REQUIRED: mã phương án không khớp planHash.");
        var fresh=ValidationReceipt.Recheck(context,PlanValidator.Document(context,candidate.Steps,candidate.Placements),candidate.Validation,candidate.PlanHash);
        if(candidate.Objective!=EngineRunner.VerifiedObjective(fresh))throw new InvalidDataException("REVALIDATION_REQUIRED: điểm hoặc cờ engine không khớp dữ liệu kiểm định.");
        if(candidate.Classification!="UNCLASSIFIED"&&(candidate.Classification!=CandidateSemantics.Label(fresh)||DataJson.Write(candidate.Metrics)!=DataJson.Write(CandidateSemantics.Metrics(input.Snapshot,input.Command.Draft,input.School,candidate.Placements))))throw new InvalidDataException("REVALIDATION_REQUIRED: nhãn hoặc vector chỉ số không khớp.");
        if(!fresh.Coverage.SequenceEqual(candidate.Checks)||DataJson.Write(fresh.Impacts)!=DataJson.Write(candidate.Impacts)||DataJson.Write(fresh.Requirements)!=DataJson.Write(candidate.Requirements))throw new InvalidDataException("REVALIDATION_REQUIRED: tác động hoặc nguyện vọng đã bị sửa.");
        if(candidate.Classification!="UNCLASSIFIED"){
            var old=SchoolVerifier.Original(input.Snapshot,input.Command.Draft.Scope.Weeks.Single()).ToDictionary(l=>l.LessonId);
            var moved=candidate.Placements.Where(l=>old[l.LessonId]!=l).Select(l=>l.LessonId).Order(StringComparer.Ordinal);
            if(!moved.SequenceEqual(candidate.MovedLessonIds.Order(StringComparer.Ordinal)))throw new InvalidDataException("REVALIDATION_REQUIRED: danh sách mã tiết dời không khớp.");
        }
        if(!batchObjective&&candidate.Classification!="UNCLASSIFIED"&&input.Budget!=null){
            var people=fresh.Impacts.Count(t=>t.MovedLessons>0);
            var moves=fresh.Impacts.Sum(t=>t.MovedLessons);
            long[] tieBreak=input.Budget.SolverMode is "HYBRID" or "REGIONAL"
                ? [moves,people] : [people,moves,fresh.Impacts.Sum(t=>(long)t.After.Score),-fresh.Impacts.Count(SwapBenefit.HelpsColleague)];
            var priorities=fresh.Requirements.Where(r=>r.Strength=="soft").GroupBy(r=>r.Weight??1)
                .OrderByDescending(g=>g.Key).Select(g=>g.Sum(r=>(long)r.After));
            if(!priorities.Concat(tieBreak).SequenceEqual(candidate.LexicographicObjective))
                throw new InvalidDataException("REVALIDATION_REQUIRED: thứ tự xếp hạng khác kết quả kiểm định.");
        }
        if(candidate.FinalMapHash!=""&&candidate.FinalMapHash!=MultiObjectiveScoring.Fingerprint(candidate.Placements))throw new InvalidDataException("REVALIDATION_REQUIRED: dấu kiểm tra vị trí cuối không khớp.");
        return fresh;
    }
}
