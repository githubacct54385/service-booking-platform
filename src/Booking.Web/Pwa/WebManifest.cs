using Booking.Web.Data;

namespace Booking.Web.Pwa;

/// <summary>What a phone needs to install the site as an app. Each business gets its own, with its name.</summary>
public static class WebManifest
{
    public static void MapWebManifest(this IEndpointRouteBuilder app)
    {
        app.MapGet("/manifest.webmanifest", () => Manifest("Booking", "/"));
        app.MapGet("/b/{shop}/manifest.webmanifest",
            (Tenant tenant) => Manifest(tenant.Current.Name, $"/b/{tenant.Current.Slug}"));
    }

    private static IResult Manifest(string name, string start) => Results.Json(
        new
        {
            id = start,
            name,
            short_name = name,
            start_url = start,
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
        contentType: "application/manifest+json");

    private static object Icon(string file, string sizes, string purpose) =>
        new { src = $"/icons/{file}", sizes, type = "image/png", purpose };
}
