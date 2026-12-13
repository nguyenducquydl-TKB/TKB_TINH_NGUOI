using Tkb.Data;
namespace Tkb.Engine;

public static class RegionalChoice
{
    public const string Minimal = "Ít xáo trộn";
    public const string Colleague = "Cải thiện lịch đồng nghiệp";
    static int Compare(long[] x, long[] y)
    {
        for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
            if (x[i] != y[i]) return x[i].CompareTo(y[i]);
        return x.Length.CompareTo(y.Length);
    }
    public static (int Singles,int Gaps) Gain(EngineCandidate c)
    {
        var peers = c.Impacts.Where(p => !p.Requested);
        return (peers.Sum(p => p.Before.SingleSessions - p.After.SingleSessions),
                peers.Sum(p => p.Before.Gaps - p.After.Gaps));
    }
    public static string BenefitText(EngineCandidate plan)
    {
        var gain=Gain(plan);
        var sessions=plan.Impacts.Where(t=>!t.Requested).Sum(t=>t.Before.TeachingSessions-t.After.TeachingSessions);
        return $"Đồng nghiệp giảm {sessions} buổi dạy, {gain.Singles} buổi một tiết, {gain.Gaps} tiết trống";
    }
    static int FewerSessions(EngineCandidate c)=>c.Impacts.Where(p=>!p.Requested).Sum(p=>p.Before.TeachingSessions-p.After.TeachingSessions);
    // For a fixed (K, people) only the best soft floor, its first two maps and its best
    // colleague gain can ever win. Keep this frontier when later incumbents tighten the envelope.
    internal static void Retain(List<EngineCandidate> pool,EngineCandidate value)
    {
        var bucket=pool.Where(p=>p.Objective.MovedLessons==value.Objective.MovedLessons &&
            p.Objective.AffectedTeachers==value.Objective.AffectedTeachers).ToArray();
        if(bucket.Length==0){pool.Add(value);return;}
        int comparison=Compare(value.LexicographicObjective,bucket[0].LexicographicObjective);
        if(comparison>0)return;
        var candidates=(comparison==0?bucket.Append(value):[value]).OrderByDescending(c=>Gain(c).Singles)
            .ThenByDescending(c=>Gain(c).Gaps).ThenByDescending(FewerSessions).ThenBy(p=>p.FinalMapHash,StringComparer.Ordinal).ToArray();
        var gain=candidates.OrderByDescending(p=>Gain(p).Singles).ThenByDescending(p=>Gain(p).Gaps).First();
        foreach(var old in bucket)pool.Remove(old);
        pool.AddRange(candidates.Take(2).Append(gain).DistinctBy(c=>c.FinalMapHash));
    }
    public static EngineCandidate[] Select(IEnumerable<EngineCandidate> source, int limit)
    {
        var ordered = source.DistinctBy(c => c.FinalMapHash)
            .OrderBy(c => c.LexicographicObjective, Comparer<long[]>.Create(Compare))
            .ThenByDescending(c=>Gain(c).Singles).ThenByDescending(c=>Gain(c).Gaps).ThenByDescending(FewerSessions)
            .ThenBy(c => c.FinalMapHash, StringComparer.Ordinal).ToArray();
        if (ordered.Length == 0) return [];
        var first = ordered[0];
        var floor = first.LexicographicObjective[..^2];
        var second = ordered.Where(p => p.LexicographicObjective[..^2].SequenceEqual(floor)
            && (Gain(p).Singles > 0 || Gain(p).Gaps > 0 || FewerSessions(p)>0))
            .OrderByDescending(p => Gain(p).Singles).ThenByDescending(p => Gain(p).Gaps).ThenByDescending(FewerSessions).FirstOrDefault();
        if (second?.FinalMapHash == first.FinalMapHash) {
            first=first with {SearchStyle=Minimal+" · "+Colleague};
            second=ordered.Skip(1).FirstOrDefault(p=>p.LexicographicObjective[..^2].SequenceEqual(floor)
                && (Gain(p).Gaps>Gain(first).Gaps || FewerSessions(p)>FewerSessions(first)));
            if(second==null)return [first];
        }
        var result = new List<EngineCandidate>{first with {SearchStyle=first.SearchStyle==Minimal+" · "+Colleague?first.SearchStyle:Minimal}};
        if (second != null && limit > 1) result.Add(second with {SearchStyle=Colleague});
        // A second distinct move with the same floor can still be useful even if nobody gains a session.
        if (limit > 1 && result.Count == 1 && ordered.Skip(1).FirstOrDefault(c=>c.LexicographicObjective[..^2].SequenceEqual(floor)) is {} other)
            result.Add(other with {SearchStyle="Cách dời khác"});
        return result.ToArray();
    }
}
