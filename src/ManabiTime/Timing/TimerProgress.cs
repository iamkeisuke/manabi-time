namespace ManabiTime.Timing;

internal readonly record struct TimerProgress(int RemainingMinutes, bool IsWarning, bool IsFinished)
{
    public static TimerProgress Calculate(TimeSpan duration, TimeSpan elapsed)
    {
        TimeSpan remaining = duration - elapsed;
        if (remaining <= TimeSpan.Zero)
        {
            return new TimerProgress(0, false, true);
        }

        return new TimerProgress(
            (int)Math.Ceiling(remaining.TotalMinutes),
            remaining <= TimeSpan.FromMinutes(5),
            false);
    }
}
