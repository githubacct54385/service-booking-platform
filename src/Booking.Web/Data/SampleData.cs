using Microsoft.EntityFrameworkCore;

namespace Booking.Web.Data;

/// <summary>Demo barber shop data, until the owner can manage services and slots.</summary>
public static class SampleData
{
    public static async Task SeedAsync(BookingDbContext db, TimeZoneInfo zone, DateTimeOffset now)
    {
        var services = await db.Services.ToListAsync();
        if (services.Count == 0)
        {
            services =
            [
                new Service { Name = "Haircut", DurationMinutes = 30, Price = 30 },
                new Service { Name = "Beard trim", DurationMinutes = 30, Price = 15 },
            ];
            db.Services.AddRange(services);
        }

        if (await db.Slots.AnyAsync(s => s.StartsAt > now))
        {
            return;
        }

        // The migration adds the first person, so there is always someone to book.
        var staff = await db.Staff.Where(s => !s.Removed).OrderBy(s => s.Id).FirstAsync();

        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        for (var day = 1; day <= 14; day++)
        {
            for (var hour = 10; hour < 16; hour++)
            {
                var local = today.AddDays(day).AddHours(hour);
                var start = new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
                var service = services[hour % services.Count];
                db.Slots.Add(new Slot { Staff = staff, Service = service, StartsAt = start, EndsAt = start.AddMinutes(service.DurationMinutes) });
            }
        }

        await db.SaveChangesAsync();
    }
}
