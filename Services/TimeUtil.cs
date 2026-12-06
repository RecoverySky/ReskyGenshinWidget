namespace ReskyGenshinWidget.Services;

public static class TimeUtil
{
    /// <summary>HH:mm:ss（超过一天时显示“N天 HH:mm”）。</summary>
    public static string FormatClock(long totalSeconds)
    {
        if (totalSeconds < 0)
        {
            totalSeconds = 0;
        }

        var t = TimeSpan.FromSeconds(totalSeconds);
        if (t.TotalDays >= 1)
        {
            return $"{(int)t.TotalDays}天 {t.Hours:D2}:{t.Minutes:D2}";
        }

        return $"{(int)t.TotalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}";
    }

    /// <summary>适合小字号的简短时长，例如“2小时14分”。</summary>
    public static string FormatShort(long totalSeconds)
    {
        if (totalSeconds <= 0)
        {
            return "0秒";
        }

        var t = TimeSpan.FromSeconds(totalSeconds);
        if (t.TotalDays >= 1)
        {
            return $"{(int)t.TotalDays}天{t.Hours}小时";
        }

        if (t.TotalHours >= 1)
        {
            return $"{(int)t.TotalHours}小时{t.Minutes}分";
        }

        if (t.TotalMinutes >= 1)
        {
            return $"{(int)t.TotalMinutes}分{t.Seconds}秒";
        }

        return $"{t.Seconds}秒";
    }

    public static string FormatRelative(DateTimeOffset time)
    {
        var delta = DateTimeOffset.Now - time;
        if (delta.TotalSeconds < 45)
        {
            return "刚刚同步";
        }

        if (delta.TotalMinutes < 60)
        {
            return $"{(int)delta.TotalMinutes} 分钟前同步";
        }

        if (delta.TotalHours < 24)
        {
            return $"{(int)delta.TotalHours} 小时前同步";
        }

        return $"{(int)delta.TotalDays} 天前同步";
    }

    public static long ParseSeconds(string? value)
    {
        return long.TryParse(value, out var seconds) ? Math.Max(0, seconds) : 0;
    }
}
