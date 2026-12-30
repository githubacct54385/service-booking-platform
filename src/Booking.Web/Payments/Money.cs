using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Booking.Web.Data;

namespace Booking.Web.Payments;

public static partial class Money
{
    public const string PriceRule = "A price is from $1 to $10,000, with at most two decimals.";

    public static string Format(decimal amount) =>
        "$" + amount.ToString(amount == decimal.Truncate(amount) ? "0" : "0.00", CultureInfo.InvariantCulture);

    /// <summary>Blank means no price. Returns false for anything else that isn't a sensible amount.</summary>
    public static bool TryParsePrice(string? text, out decimal? price)
    {
        price = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var trimmed = text.Trim().TrimStart('$');
        if (!PriceShape().IsMatch(trimmed))
        {
            return false;
        }

        price = decimal.Parse(trimmed, CultureInfo.InvariantCulture);
        return price is >= 1 and <= 10_000;
    }

    /// <summary>What this booking costs. Bookings made before a price existed use the service's.</summary>
    public static decimal? Due(Appointment appointment) => appointment.Price ?? appointment.Slot.Service.Price;

    /// <summary>A short reference without look-alike characters. It is not a secret.</summary>
    public static string NewCode() => RandomNumberGenerator.GetString("23456789ABCDEFGHJKMNPQRSTUVWXYZ", 6);

    [GeneratedRegex(@"^[0-9]{1,5}(\.[0-9]{1,2})?$")]
    private static partial Regex PriceShape();
}
