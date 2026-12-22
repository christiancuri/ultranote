namespace UltraNote.Desktop.Localization;

/// <summary>"yesterday", "2 hours ago": how the lists show dates.</summary>
public static class RelativeTime
{
    /// <summary><paramref name="now"/> is in the user's time zone, which decides what "yesterday" is.</summary>
    public static string Format(DateTimeOffset date, DateTimeOffset now, Strings strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        var elapsed = now - date;
        if (elapsed < TimeSpan.FromMinutes(1))
        {
            return strings[StringKey.Now]; // Also a clock that runs ahead.
        }
        if (elapsed < TimeSpan.FromHours(1))
        {
            return Count((int)elapsed.TotalMinutes, StringKey.OneMinuteAgo, StringKey.MinutesAgo);
        }
        var days = (now.Date - date.ToOffset(now.Offset).Date).Days;
        if (days == 0 || elapsed < TimeSpan.FromHours(6))
        {
            return Count((int)elapsed.TotalHours, StringKey.OneHourAgo, StringKey.HoursAgo);
        }
        return days switch
        {
            < 7 => Count(days, StringKey.Yesterday, StringKey.DaysAgo),
            < 30 => Count(days / 7, StringKey.LastWeek, StringKey.WeeksAgo),
            < 365 => Count(days / 30, StringKey.LastMonth, StringKey.MonthsAgo),
            _ => Count(days / 365, StringKey.LastYear, StringKey.YearsAgo),
        };

        string Count(int number, StringKey one, StringKey many) => number == 1 ? strings[one] : strings.Format(many, number);
    }
}
