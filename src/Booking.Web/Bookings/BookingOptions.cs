using System.ComponentModel.DataAnnotations;

namespace Booking.Web.Bookings;

public class BookingOptions
{
    public const string Section = "Booking";

    /// <summary>Address customers use to reach the site. Emailed links are built from this, never from the request's Host header.</summary>
    [Required]
    public required Uri PublicUrl { get; set; }

    /// <summary>Names the first business, when the database is first set up. Later businesses are added in the admin pages.</summary>
    [Required, StringLength(30)]
    public string ShopName { get; set; } = "Your Shop";

    /// <summary>The first business's time zone.</summary>
    [Required]
    public required string TimeZone { get; set; }

    [Range(1, 1440)]
    public int HoldMinutes { get; set; } = 15;

    [Range(1, 100)]
    public int MaxPendingPerEmail { get; set; } = 2;

    /// <summary>Customers can cancel or move an appointment until this long before it starts.</summary>
    [Range(0, 720)]
    public int NoticeHours { get; set; } = 24;

    /// <summary>Booking attempts allowed per client address in ten minutes.</summary>
    [Range(1, 10000)]
    public int AttemptsPerTenMinutes { get; set; } = 10;

    public bool SeedSampleData { get; set; }
}
