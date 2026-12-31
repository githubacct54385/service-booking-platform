using Booking.Web.Data;
using Booking.Web.Owner;
using Microsoft.EntityFrameworkCore;

namespace Booking.Web;

public static class TenantRouting
{
    /// <summary>
    /// Settles which business a request is about, after routing and sign-in. A customer page names it
    /// in its address. An owner's pages take it from their account, never from anything they send.
    /// </summary>
    public static void UseTenant(this WebApplication app) =>
        app.Use(async (context, next) =>
        {
            var slug = context.Request.RouteValues["shop"] as string;
            var path = context.Request.Path;
            var owned = path.StartsWithSegments("/Owner") || path.StartsWithSegments("/Account")
                ? OwnerAccess.BusinessOf(context.User)
                : null;
            if (slug is not null || owned is not null)
            {
                var db = context.RequestServices.GetRequiredService<BookingDbContext>();
                var business = await db.Businesses.AsNoTracking()
                    .SingleOrDefaultAsync(b => slug != null ? b.Slug == slug : b.Id == owned);
                if (business is null)
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                context.RequestServices.GetRequiredService<Tenant>().Use(business);
            }

            await next(context);
        });
}
