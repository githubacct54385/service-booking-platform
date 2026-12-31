using Booking.Web.Data;
using Booking.Web.Email;
using Booking.Web.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Booking.Web.Bookings;

public enum OwnerBookingResult
{
    Booked,
    /// <summary>Booked, but the email telling the customer could not be sent.</summary>
    BookedNotNotified,
    /// <summary>Nothing saved yet: the time would replace open ones, which the owner has not seen.</summary>
    WouldReplace,
    /// <summary>Someone else has that barber then.</summary>
    Taken,
    InThePast,
    Invalid,
    Paused,
}

/// <param name="Replaces">The open times a new one overlaps, when <see cref="OwnerBookingResult.WouldReplace"/>.</param>
public record OwnerBooking(OwnerBookingResult Result, Appointment? Appointment = null, List<Slot>? Replaces = null);

/// <summary>
/// An appointment the owner makes for someone, say over the phone. It is confirmed at once, and the
/// customer is emailed a link to cancel or move it.
/// </summary>
public class OwnerBookingService(
    BookingDbContext db,
    IEmailSender email,
    IOptions<BookingOptions> options,
    StaffService staff,
    Tenant tenant,
    TimeProvider clock,
    ILogger<OwnerBookingService> logger)
{
    private readonly BookingOptions _options = options.Value;

    /// <summary>Books one of the open times.</summary>
    public async Task<OwnerBooking> BookSlotAsync(int slotId, string address, string? name, Guid submissionId)
    {
        if (tenant.Current.Paused)
        {
            return new(OwnerBookingResult.Paused);
        }

        address = address.Trim().ToLowerInvariant();
        var now = clock.GetUtcNow();
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            if (await db.LockOpenSlotAsync(slotId, now))
            {
                await db.Appointments
                    .Where(a => a.SlotId == slotId && a.Status == AppointmentStatus.Pending && a.HoldExpiresAt <= now)
                    .ExecuteUpdateAsync(u => u.SetProperty(a => a.Status, AppointmentStatus.Expired));
                var service = await db.Slots.Where(s => s.Id == slotId).Select(s => s.Service).SingleAsync();
                try
                {
                    var (appointment, token) = await SaveAsync(slotId, service.Price, address, name, submissionId);
                    await transaction.CommitAsync();
                    return await NotifyAsync(appointment.Id, token);
                }
                catch (DbUpdateException e) when (e.InnerException is PostgresException
                {
                    ConstraintName: BookingDbContext.OneActiveAppointmentPerSlot,
                })
                {
                    // Falls through: it may be this same submission that got there first.
                }
            }
        }

        db.ChangeTracker.Clear();
        return await RepeatOfAsync(address, submissionId, a => a.SlotId == slotId)
            ?? new(OwnerBookingResult.Taken);
    }

    /// <summary>
    /// Books a time that isn't listed, adding it. Open times it overlaps are withdrawn, but only
    /// the ones named in <paramref name="replace"/>, so nothing goes that the owner wasn't told about.
    /// </summary>
    public async Task<OwnerBooking> BookNewTimeAsync(
        int serviceId, int staffId, DateTime shopTime, string address, string? name, Guid submissionId,
        IReadOnlyCollection<int> replace)
    {
        if (tenant.Current.Paused)
        {
            return new(OwnerBookingResult.Paused);
        }

        address = address.Trim().ToLowerInvariant();
        var service = await db.Services.AsNoTracking().SingleOrDefaultAsync(s => s.Id == serviceId && !s.Retired);
        var zone = ShopTime.Zone(tenant.Current);
        var local = DateTime.SpecifyKind(shopTime, DateTimeKind.Unspecified);
        if (service is null || !await db.Staff.AnyAsync(s => s.Id == staffId && !s.Removed) ||
            zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local))
        {
            return new(OwnerBookingResult.Invalid);
        }

        var now = clock.GetUtcNow();
        var start = new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
        var end = start.AddMinutes(service.DurationMinutes);
        if (start <= now)
        {
            return new(OwnerBookingResult.InThePast);
        }

        Task<OwnerBooking?> Repeat() => RepeatOfAsync(address, submissionId,
            a => a.Slot.StartsAt == start && a.Slot.StaffId == staffId && a.Slot.ServiceId == serviceId);

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            // Waits for any booking of these that is being saved right now, and holds off new ones.
            var overlapping = await db.Slots
                .FromSql($"""SELECT * FROM "Slots" WHERE "StaffId" = {staffId} AND "RemovedAt" IS NULL AND "StartsAt" < {end} AND "EndsAt" > {start} ORDER BY "Id" FOR UPDATE""")
                .AsNoTracking()
                .ToListAsync();
            var ids = overlapping.Select(s => s.Id).ToList();
            var taken = await db.Appointments.AnyAsync(a => ids.Contains(a.SlotId) && (a.Status == AppointmentStatus.Confirmed ||
                (a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > now)));
            if (!taken)
            {
                if (ids.Except(replace).Any())
                {
                    var listed = await db.Slots.AsNoTracking().Include(s => s.Service)
                        .Where(s => ids.Contains(s.Id)).OrderBy(s => s.StartsAt).ToListAsync();
                    return new(OwnerBookingResult.WouldReplace, Replaces: listed);
                }

                await db.Slots.Where(s => ids.Contains(s.Id))
                    .ExecuteUpdateAsync(u => u.SetProperty(s => s.RemovedAt, now));
                var slot = new Slot { ServiceId = serviceId, StaffId = staffId, StartsAt = start, EndsAt = end };
                db.Slots.Add(slot);
                try
                {
                    await db.SaveChangesAsync();
                    var (appointment, token) = await SaveAsync(slot.Id, service.Price, address, name, submissionId);
                    await transaction.CommitAsync();
                    return await NotifyAsync(appointment.Id, token);
                }
                catch (DbUpdateException e) when (e.InnerException is PostgresException
                {
                    ConstraintName: ScheduleService.NoOverlappingSlots,
                })
                {
                    // Someone added a time here first, possibly this same submission.
                }
            }
        }

        db.ChangeTracker.Clear();
        return await Repeat() ?? new(OwnerBookingResult.Taken);
    }

    private async Task<(Appointment, string Token)> SaveAsync(
        int slotId, decimal? price, string address, string? name, Guid submissionId)
    {
        var now = clock.GetUtcNow();
        var token = LinkToken.Create();
        var called = name?.Trim();
        var appointment = new Appointment
        {
            SlotId = slotId,
            Price = price,
            // Lists need something to call them, so the address stands in for a name.
            CustomerName = string.IsNullOrEmpty(called) ? address[..Math.Min(address.Length, 100)] : called,
            CustomerEmail = address,
            TokenHash = LinkToken.Hash(token),
            SubmissionId = submissionId,
            Status = AppointmentStatus.Confirmed,
            CreatedAt = now,
            HoldExpiresAt = now,
            ConfirmedAt = now,
        };
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        db.AppointmentEvents.Add(new AppointmentEvent
        {
            AppointmentId = appointment.Id,
            At = now,
            Actor = Actor.Owner,
            Action = "Booked",
        });
        await db.SaveChangesAsync();
        return (appointment, token);
    }

    private IQueryable<Appointment> Query() =>
        db.Appointments.AsNoTracking()
            .Include(a => a.Slot).ThenInclude(s => s.Service)
            .Include(a => a.Slot).ThenInclude(s => s.Staff);

    private async Task<OwnerBooking> NotifyAsync(int id, string token)
    {
        var appointment = await Query().SingleAsync(a => a.Id == id);
        logger.LogInformation("Appointment {AppointmentId} booked by the owner", id);
        // The name is left out, as it is from every email.
        var sent = await email.TrySendAsync(logger, appointment.CustomerEmail, "You're booked",
            $"{ShopTime.Describe(appointment.Slot, tenant.Current, await staff.HasTeamAsync())}\n\n" +
            $"Cancel or reschedule here:\n\n{tenant.Current.Link(_options, $"Bookings/Manage/{token}")}");
        return new(sent ? OwnerBookingResult.Booked : OwnerBookingResult.BookedNotNotified, appointment);
    }

    /// <summary>The same form sent twice books once, and doesn't email twice.</summary>
    private async Task<OwnerBooking?> RepeatOfAsync(
        string address, Guid submissionId, System.Linq.Expressions.Expression<Func<Appointment, bool>> sameTime)
    {
        if (submissionId == Guid.Empty)
        {
            return null;
        }

        var earlier = await Query()
            .Where(a => a.SubmissionId == submissionId && a.CustomerEmail == address && a.Status == AppointmentStatus.Confirmed)
            .Where(sameTime)
            .FirstOrDefaultAsync();
        return earlier is null ? null : new(OwnerBookingResult.Booked, earlier);
    }
}
