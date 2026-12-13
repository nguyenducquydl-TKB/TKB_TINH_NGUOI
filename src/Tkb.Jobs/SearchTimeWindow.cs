namespace Tkb.Web.Security;

// A restarted worker has only the durable UTC deadline. Inside a process, moving the
// system clock backwards cannot replenish time already spent, including validation.
public sealed class SearchTimeWindow
{
    private readonly TimeProvider clock;
    private readonly long start;
    private readonly TimeSpan initial;
    public long Deadline {get;}
    public SearchTimeWindow(long deadline,TimeProvider? clock=null)
    {
        this.clock=clock??TimeProvider.System;
        start=this.clock.GetTimestamp();
        Deadline=deadline;
        initial=TimeSpan.FromTicks(Math.Max(0,Math.Min(TimeSpan.FromMinutes(10).Ticks,deadline-this.clock.GetUtcNow().UtcTicks)));
    }
    public TimeSpan Remaining=>TimeSpan.FromTicks(Math.Max(0,Math.Min(
        Deadline-clock.GetUtcNow().UtcTicks,(initial-clock.GetElapsedTime(start)).Ticks)));
    public bool Open=>Remaining>TimeSpan.Zero;
}

