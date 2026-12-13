namespace Tkb.Engine;

internal static class SessionQuality
{
    private readonly record struct Shape(int Count, int Gaps, int LongestGap);

    private static Shape Measure(IEnumerable<LessonPlacement> session)
    {
        var periods = session.Select(l => l.Period).Distinct().Order().ToArray();
        int gaps = 0, longest = 0;
        for (int i = 1; i < periods.Length; i++)
        {
            int gap = periods[i] - periods[i - 1] - 1;
            gaps += gap;
            longest = Math.Max(gap, longest);
        }
        return new(periods.Length, gaps, longest);
    }

    public static IEnumerable<EngineIssue> Compare(LessonPlacement[] before, LessonPlacement[] after)
    {
        static (string TeacherId, int Week, int Day, string Session) Key(LessonPlacement l)
            => (l.TeacherId, l.Week, l.Day, l.Session);
        var baseline = before.GroupBy(Key).ToDictionary(g => g.Key, g => Measure(g));
        // A session emptied by the exchange cannot acquire a gap or a lone lesson.
        foreach (var session in after.GroupBy(Key))
        {
            var previous = baseline.GetValueOrDefault(session.Key);
            var next = Measure(session);
            string? reason = next.Count == 1 && previous.Count != 1 ? "phát sinh buổi chỉ dạy một tiết"
                : next.Gaps > previous.Gaps ? $"số tiết trống giữa buổi tăng từ {previous.Gaps} lên {next.Gaps}"
                : next.LongestGap > previous.LongestGap ? $"khoảng trống dài nhất tăng từ {previous.LongestGap} lên {next.LongestGap} tiết"
                : null;
            if (reason != null)
            {
                var key = session.Key;
                yield return new("SESSION_HARM", key.TeacherId, $"Tuần {key.Week}, thứ {key.Day}, {key.Session}", reason);
            }
        }
    }
}
