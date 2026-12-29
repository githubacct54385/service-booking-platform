using Booking.Web.Data;

namespace Booking.Web.Bookings;

public static class ShopTime
{
    public static DateTime Of(Slot slot, BookingOptions options) =>
        TimeZoneInfo.ConvertTime(slot.StartsAt, TimeZoneInfo.FindSystemTimeZoneById(options.TimeZone)).DateTime;
}
