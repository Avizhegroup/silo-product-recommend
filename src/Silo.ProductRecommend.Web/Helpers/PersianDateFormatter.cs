using System.Globalization;

namespace Silo.ProductRecommend.Web.Helpers;

/// <summary>Formats UTC timestamps as Jalali (Persian calendar) date and time in the Iran time zone.</summary>
public static class PersianDateFormatter
{
    private static readonly PersianCalendar Calendar = new();
    private static readonly Lazy<TimeZoneInfo> DefaultZone = new(ResolveIranZone);

    public static string Format(DateTime utc, TimeZoneInfo? zone = null)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone ?? DefaultZone.Value);
        return string.Create(CultureInfo.InvariantCulture,
            $"{Calendar.GetYear(local):0000}/{Calendar.GetMonth(local):00}/{Calendar.GetDayOfMonth(local):00} {local.Hour:00}:{local.Minute:00}");
    }

    public static string Format(DateTime? utc, string emptyText = "-") => utc is null ? emptyText : Format(utc.Value);

    private static TimeZoneInfo ResolveIranZone()
    {
        foreach (var id in new[] { "Asia/Tehran", "Iran Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }

        return TimeZoneInfo.Utc;
    }
}
