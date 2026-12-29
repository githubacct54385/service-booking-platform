namespace Booking.Web.Pages;

/// <summary>The row of days above a list of times. Days come from what exists, so none is ever empty.</summary>
public record DayPicker(IReadOnlyList<DateOnly> Days, DateOnly? Selected, IReadOnlySet<DateOnly>? Marked = null)
{
    public static DayPicker For(IEnumerable<DateOnly> days, DateOnly? wanted, DateOnly? fallback = null)
    {
        var list = days.Distinct().Order().ToList();
        DateOnly? selected = wanted is { } day && list.Contains(day) ? day
            : fallback ?? (list.Count > 0 ? list[0] : null);
        return new DayPicker(list, selected);
    }
}
