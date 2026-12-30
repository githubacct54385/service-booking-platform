using System.Globalization;
using Booking.Web.Data;

namespace Booking.Web.Bookings;

public static class ShopTime
{
    public static TimeZoneInfo Zone(BookingOptions options) => TimeZoneInfo.FindSystemTimeZoneById(options.TimeZone);

    public static DateTime Of(Slot slot, BookingOptions options) => Of(slot.StartsAt, options);

    public static DateTime Of(DateTimeOffset at, BookingOptions options) =>
        TimeZoneInfo.ConvertTime(at, Zone(options)).DateTime;

    public static DateOnly Day(Slot slot, BookingOptions options) => DateOnly.FromDateTime(Of(slot, options));

    public static string Clock(Slot slot, BookingOptions options) =>
        Of(slot, options).ToString("h:mm tt", CultureInfo.InvariantCulture);

    public static string Format(DateTimeOffset at, BookingOptions options) =>
        Of(at, options).ToString("dddd, MMMM d, h:mm tt", CultureInfo.InvariantCulture);

    public static string Describe(Slot slot, BookingOptions options, bool withStaff) =>
        $"{slot.Service.Name}{(withStaff ? $" with {slot.Staff.Name}" : "")}, {Format(slot.StartsAt, options)}";
}
