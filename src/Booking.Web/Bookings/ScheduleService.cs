using Booking.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Booking.Web.Bookings;

public enum ScheduleResult
{
    Done,
    Invalid,
    InThePast,
    Overlaps,
    Booked,
}

/// <summary>The owner's services and bookable times.</summary>
public class ScheduleService(BookingDbContext db, IOptions<BookingOptions> options, TimeProvider clock)
{
    public const string NoOverlappingSlots = "EX_Slots_NoOverlap";

    public Task<List<Service>> ServicesAsync() =>
        db.Services.Where(s => !s.Retired).OrderBy(s => s.Name).ToListAsync();

    public Task<List<Slot>> UpcomingSlotsAsync()
    {
        var now = clock.GetUtcNow();
        return db.Slots.Include(s => s.Service).Include(s => s.Staff)
            .Where(s => s.StartsAt > now && s.RemovedAt == null)
            .OrderBy(s => s.StartsAt)
            .ToListAsync();
    }

    public async Task AddServiceAsync(string name, int minutes, decimal? price = null)
    {
        db.Services.Add(new Service { Name = name.Trim(), DurationMinutes = minutes, Price = price });
        await db.SaveChangesAsync();
    }

    /// <summary>Applies to new bookings. Existing ones keep the price they were booked at.</summary>
    public Task SetPriceAsync(int id, decimal? price) =>
        db.Services.Where(s => s.Id == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.Price, price));

    public Task RetireServiceAsync(int id) =>
        db.Services.Where(s => s.Id == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.Retired, true));

    public async Task<ScheduleResult> AddSlotAsync(int serviceId, int staffId, DateTime shopTime)
    {
        var service = await db.Services.SingleOrDefaultAsync(s => s.Id == serviceId && !s.Retired);
        var zone = ShopTime.Zone(options.Value);
        var local = DateTime.SpecifyKind(shopTime, DateTimeKind.Unspecified);
        // Times skipped or repeated by a clock change don't name one moment.
        if (service is null || !await db.Staff.AnyAsync(s => s.Id == staffId && !s.Removed) ||
            zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local))
        {
            return ScheduleResult.Invalid;
        }

        var start = new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
        if (start <= clock.GetUtcNow())
        {
            return ScheduleResult.InThePast;
        }

        db.Slots.Add(new Slot { ServiceId = serviceId, StaffId = staffId, StartsAt = start, EndsAt = start.AddMinutes(service.DurationMinutes) });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { ConstraintName: NoOverlappingSlots })
        {
            return ScheduleResult.Overlaps;
        }

        return ScheduleResult.Done;
    }

    public async Task<ScheduleResult> RemoveSlotAsync(int slotId)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync();
        // Waits for any booking of this slot that is being saved right now.
        await db.Database.ExecuteSqlAsync($"""SELECT 1 FROM "Slots" WHERE "Id" = {slotId} FOR UPDATE""");

        if (await db.Appointments.AnyAsync(a => a.SlotId == slotId && (a.Status == AppointmentStatus.Confirmed ||
            (a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > now))))
        {
            return ScheduleResult.Booked;
        }

        await db.Slots.Where(s => s.Id == slotId).ExecuteUpdateAsync(u => u.SetProperty(s => s.RemovedAt, now));
        await transaction.CommitAsync();
        return ScheduleResult.Done;
    }
}
