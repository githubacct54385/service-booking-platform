using Booking.Web.Data;

namespace Booking.Web.Bookings;

public static class BusinessLinks
{
    /// <summary>A page of this business, built from configuration and never from the request's Host header.</summary>
    public static Uri Link(this Business business, BookingOptions options, string path) =>
        new(options.PublicUrl, $"b/{business.Slug}/{path}".TrimEnd('/'));
}
