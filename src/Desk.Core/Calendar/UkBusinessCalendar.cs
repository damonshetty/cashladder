namespace Desk.Calendar;

/// <summary>
/// England and Wales bank holidays, embedded from the public gov.uk bank-holiday list
/// (https://www.gov.uk/bank-holidays) so the desk runs with no network. Weekends are not business days.
/// Settlement in this book is T+2 on this calendar.
/// </summary>
public static class UkBusinessCalendar
{
    private static readonly HashSet<DateOnly> Holidays = new()
    {
        new(2024, 1, 1), new(2024, 3, 29), new(2024, 4, 1), new(2024, 5, 6),
        new(2024, 5, 27), new(2024, 8, 26), new(2024, 12, 25), new(2024, 12, 26),
        new(2025, 1, 1), new(2025, 4, 18), new(2025, 4, 21), new(2025, 5, 5),
        new(2025, 5, 26), new(2025, 8, 25), new(2025, 12, 25), new(2025, 12, 26),
        new(2026, 1, 1), new(2026, 4, 3), new(2026, 4, 6), new(2026, 5, 4),
        new(2026, 5, 25), new(2026, 8, 31), new(2026, 12, 25), new(2026, 12, 28),
        new(2027, 1, 1),
    };

    public static bool IsHoliday(DateOnly date) => Holidays.Contains(date);

    public static bool IsBusinessDay(DateOnly date) =>
        date.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday && !Holidays.Contains(date);

    public static DateOnly AddBusinessDays(DateOnly date, int businessDays)
    {
        var step = Math.Sign(businessDays);
        var left = Math.Abs(businessDays);
        var cursor = date;
        while (left > 0)
        {
            cursor = cursor.AddDays(step);
            if (IsBusinessDay(cursor))
            {
                left--;
            }
        }

        return cursor;
    }

    public static DateOnly OnOrAfter(DateOnly date)
    {
        while (!IsBusinessDay(date))
        {
            date = date.AddDays(1);
        }

        return date;
    }

    public static bool IsLastBusinessDayOfMonth(DateOnly date)
    {
        if (!IsBusinessDay(date))
        {
            return false;
        }

        return AddBusinessDays(date, 1).Month != date.Month;
    }

    public static bool IsDividendPayDate(DateOnly date)
    {
        if (date.Month is not (3 or 6 or 9 or 12) || !IsBusinessDay(date))
        {
            return false;
        }

        var scheduled = new DateOnly(date.Year, date.Month, 15);
        return date == OnOrAfter(scheduled);
    }

    public static List<DateOnly> Range(DateOnly start, DateOnly endInclusive)
    {
        var days = new List<DateOnly>();
        for (var d = start; d <= endInclusive; d = d.AddDays(1))
        {
            if (IsBusinessDay(d))
            {
                days.Add(d);
            }
        }

        return days;
    }
}
