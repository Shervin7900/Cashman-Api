using System.Globalization;

namespace Cashman.Api.Infrastructure;

public readonly record struct MonthWindow(int Year, int Month)
{
    public static MonthWindow Current() => new(DateTime.UtcNow.Year, DateTime.UtcNow.Month);

    public DateTime StartUtc => new(Year, Month, 1, 0, 0, 0, DateTimeKind.Utc);
    public DateTime EndUtc => StartUtc.AddMonths(1);
    public int DaysInMonth => DateTime.DaysInMonth(Year, Month);

    public bool IsCurrent
    {
        get
        {
            var now = DateTime.UtcNow;
            return now.Year == Year && now.Month == Month;
        }
    }

    public int DaysLeft
    {
        get
        {
            var now = DateTime.UtcNow;
            if (IsCurrent) return Math.Max(1, DaysInMonth - now.Day + 1);
            return EndUtc <= now ? 0 : DaysInMonth;
        }
    }

    public MonthWindow Previous => new(StartUtc.AddMonths(-1).Year, StartUtc.AddMonths(-1).Month);

    public static bool TryCreate(int? year, int? month, out MonthWindow window, out string? error)
    {
        var now = DateTime.UtcNow;
        var y = year ?? now.Year;
        var m = month ?? now.Month;
        window = new MonthWindow(y, m);
        error = null;

        if (y is < 2000 or > 2200)
        {
            error = "Year must be between 2000 and 2200.";
            return false;
        }

        if (m is < 1 or > 12)
        {
            error = "Month must be between 1 and 12.";
            return false;
        }

        return true;
    }
}

public static class CashmanTime
{
    public static DateTime UtcNow => DateTime.UtcNow;

    public static string ShortDate(DateTime utc) => utc.ToString("dd MMM", CultureInfo.InvariantCulture);

    public static string DayGroupLabel(DateTime utc)
    {
        var day = utc.Date;
        var today = DateTime.UtcNow.Date;
        if (day == today) return $"Today · {ShortDate(utc)}";
        if (day == today.AddDays(-1)) return $"Yesterday · {ShortDate(utc)}";
        return ShortDate(utc);
    }

    public static string NotificationGroupLabel(DateTime utc)
    {
        var day = utc.Date;
        var today = DateTime.UtcNow.Date;
        if (day == today) return "Today";
        if (day == today.AddDays(-1)) return "Yesterday";
        return "Earlier";
    }

    public static string Relative(DateTime utc)
    {
        var now = DateTime.UtcNow;
        var delta = now - utc;

        if (delta < TimeSpan.Zero) return "Just now";
        if (delta.TotalMinutes < 1) return "Just now";
        if (delta.TotalMinutes < 60)
        {
            var minutes = Math.Max(1, (int)delta.TotalMinutes);
            return minutes == 1 ? "1 minute ago" : $"{minutes} minutes ago";
        }

        if (delta.TotalHours < 24 && utc.Date == now.Date)
        {
            var hours = Math.Max(1, (int)delta.TotalHours);
            return hours == 1 ? "1 hour ago" : $"{hours} hours ago";
        }

        if (utc.Date == now.Date.AddDays(-1)) return "Yesterday";
        if (delta.TotalDays < 7) return $"{utc:ddd} · {utc.ToString("HH:mm", CultureInfo.InvariantCulture)}";
        return ShortDate(utc);
    }

    public static (DateTime startUtc, DateTime endUtc) CurrentWeek()
    {
        var today = DateTime.UtcNow.Date;
        var offset = ((int)today.DayOfWeek + 6) % 7; // Monday = 0
        var start = today.AddDays(-offset);
        return (start, start.AddDays(7));
    }

    public static string WeekdayLetter(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "M",
        DayOfWeek.Tuesday => "T",
        DayOfWeek.Wednesday => "W",
        DayOfWeek.Thursday => "T",
        DayOfWeek.Friday => "F",
        DayOfWeek.Saturday => "S",
        _ => "S"
    };
}

public static class BudgetStatus
{
    public const string OnTrack = "onTrack";
    public const string NearLimit = "nearLimit";
    public const string Over = "over";

    public static decimal Percent(decimal spent, decimal limit) =>
        limit <= 0 ? 0 : Math.Round(spent / limit * 100, 1);

    public static (string Status, string Label) For(decimal spent, decimal limit)
    {
        if (limit <= 0) return (OnTrack, "On track");
        var percent = spent / limit * 100;
        if (percent >= 100) return (Over, "Over budget");
        if (percent >= 80) return (NearLimit, "Near limit");
        return (OnTrack, "On track");
    }
}
