namespace StitchMate.Application.Common;

/// <summary>India Standard Time (UTC+5:30, no daylight saving). The business's "today" is an IST day, not a UTC day.</summary>
public static class Ist
{
    public const int OffsetMinutes = 330;

    public static DateTime ToIst(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).AddMinutes(OffsetMinutes);
    /// <summary>The IST calendar date (time 00:00) containing the instant.</summary>
    public static DateTime DateOf(DateTime utc) => ToIst(utc).Date;
    /// <summary>The UTC instant at which the given IST calendar date starts.</summary>
    public static DateTime StartUtc(DateTime istDate) => DateTime.SpecifyKind(istDate.Date, DateTimeKind.Utc).AddMinutes(-OffsetMinutes);
    public static string Day(DateTime utc) => ToIst(utc).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    public static string Day(DateTime istDate, bool alreadyIst) => istDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    public static DateTime Parse(string yyyyMmDd) => DateTime.ParseExact(yyyyMmDd, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    /// <summary>Monday of the week containing the IST date.</summary>
    public static DateTime WeekStart(DateTime istDate) => istDate.Date.AddDays(-(((int)istDate.DayOfWeek + 6) % 7));
}
