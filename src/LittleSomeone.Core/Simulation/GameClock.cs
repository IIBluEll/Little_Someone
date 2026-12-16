namespace LittleSomeone.Core;

internal sealed class GameClock(DateTimeOffset lastSimulatedAtUtc, TimeZoneInfo timeZone)
{
    private readonly TimeZoneInfo TIME_ZONE = timeZone;

    internal DateTimeOffset LastSimulatedAtUtc { get; private set; } = lastSimulatedAtUtc.ToUniversalTime();

    internal DateOnly GetLocalDate(DateTimeOffset utcTime)
    {
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcTime, TIME_ZONE).DateTime);
    }

    internal bool IsNight(DateTimeOffset utcTime)
    {
        int hour = TimeZoneInfo.ConvertTime(utcTime, TIME_ZONE).Hour;
        return hour >= 22 || hour < 6;
    }

    internal void Advance(TimeSpan elapsedTime, DateTimeOffset? wallClockUtc)
    {
        DateTimeOffset untilUtc = wallClockUtc?.ToUniversalTime() ?? LastSimulatedAtUtc + elapsedTime;
        if (untilUtc > LastSimulatedAtUtc)
        {
            LastSimulatedAtUtc = untilUtc;
        }
    }
}
