using System.Globalization;
using Booking.Web.Data;

namespace Booking.Web.Bookings;

public static class ShopTime
{
    public static TimeZoneInfo Zone(Business business) => TimeZoneInfo.FindSystemTimeZoneById(business.TimeZone);

    public static DateTime Of(Slot slot, Business business) => Of(slot.StartsAt, business);

    public static DateTime Of(DateTimeOffset at, Business business) =>
        TimeZoneInfo.ConvertTime(at, Zone(business)).DateTime;

    public static DateOnly Day(Slot slot, Business business) => DateOnly.FromDateTime(Of(slot, business));

    public static string Clock(Slot slot, Business business) =>
        Of(slot, business).ToString("h:mm tt", CultureInfo.InvariantCulture);

    public static string Format(DateTimeOffset at, Business business) =>
        Of(at, business).ToString("dddd, MMMM d, h:mm tt", CultureInfo.InvariantCulture);

    public static string Describe(Slot slot, Business business, bool withStaff) =>
        $"{slot.Service.Name}{(withStaff ? $" with {slot.Staff.Name}" : "")}, {Format(slot.StartsAt, business)}";
}
