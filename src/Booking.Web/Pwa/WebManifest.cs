using Booking.Web.Bookings;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pwa;

/// <summary>What a phone needs to install the site as an app. Built here so it carries the shop's name.</summary>
public static class WebManifest
{
    public static void MapWebManifest(this IEndpointRouteBuilder app) =>
        app.MapGet("/manifest.webmanifest", (IOptions<BookingOptions> options) => Results.Json(
            new
            {
                name = options.Value.ShopName,
                short_name = options.Value.ShopName,
                start_url = "/",
                scope = "/",
                display = "standalone",
                background_color = "#141416",
                theme_color = "#141416",
                icons = new[]
                {
                    Icon("icon-192.png", "192x192", "any"),
                    Icon("icon-512.png", "512x512", "any"),
                    Icon("icon-maskable-512.png", "512x512", "maskable"),
                },
            },
            contentType: "application/manifest+json"));

    private static object Icon(string file, string sizes, string purpose) =>
        new { src = $"/icons/{file}", sizes, type = "image/png", purpose };
}
