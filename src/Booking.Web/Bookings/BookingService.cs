using Booking.Web.Data;
using Booking.Web.Email;
using Booking.Web.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Booking.Web.Bookings;

public enum HoldResult
{
    Held,
    SlotUnavailable,
    TooManyPending,
}

public class BookingService(
    BookingDbContext db,
    IEmailSender email,
    IOptions<BookingOptions> options,
    TimeProvider clock,
    ILogger<BookingService> logger)
{
    private readonly BookingOptions _options = options.Value;

    public Task<List<Slot>> OpenSlotsAsync()
    {
        var now = clock.GetUtcNow();
        return db.Slots
            .Include(s => s.Service)
            .Where(s => s.StartsAt > now && !s.Appointments.Any(a =>
                a.Status == AppointmentStatus.Confirmed ||
                (a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > now)))
            .OrderBy(s => s.StartsAt)
            .ToListAsync();
    }

    public async Task<Slot?> FindOpenSlotAsync(int slotId) =>
        (await OpenSlotsAsync()).SingleOrDefault(s => s.Id == slotId);

    public async Task<HoldResult> HoldAsync(int slotId, string name, string address)
    {
        var now = clock.GetUtcNow();
        address = address.Trim().ToLowerInvariant();

        if (!await db.Slots.AnyAsync(s => s.Id == slotId && s.StartsAt > now))
        {
            return HoldResult.SlotUnavailable;
        }

        // Stops one address being used to hoard slots or to flood someone's inbox.
        var pending = await db.Appointments.CountAsync(a =>
            a.CustomerEmail == address && a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > now);
        if (pending >= _options.MaxPendingPerEmail)
        {
            return HoldResult.TooManyPending;
        }

        await db.Appointments
            .Where(a => a.SlotId == slotId && a.Status == AppointmentStatus.Pending && a.HoldExpiresAt <= now)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.Status, AppointmentStatus.Expired));

        var token = LinkToken.Create();
        var appointment = new Appointment
        {
            SlotId = slotId,
            CustomerName = name.Trim(),
            CustomerEmail = address,
            TokenHash = LinkToken.Hash(token),
            Status = AppointmentStatus.Pending,
            CreatedAt = now,
            HoldExpiresAt = now.AddMinutes(_options.HoldMinutes),
        };
        db.Appointments.Add(appointment);

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException
        {
            ConstraintName: BookingDbContext.OneActiveAppointmentPerSlot,
        })
        {
            return HoldResult.SlotUnavailable;
        }

        var link = new Uri(_options.PublicUrl, $"Bookings/Confirm/{token}");
        try
        {
            // The customer's name is left out so the form can't be used to send chosen text to strangers.
            await email.SendAsync(
                address,
                "Confirm your appointment",
                $"Confirm your appointment within {_options.HoldMinutes} minutes:\n\n{link}\n\n" +
                "If you didn't ask for this, ignore this email.");
        }
        catch (Exception)
        {
            db.Appointments.Remove(appointment);
            await db.SaveChangesAsync();
            throw;
        }

        logger.LogInformation("Appointment {AppointmentId} held for slot {SlotId}", appointment.Id, slotId);
        return HoldResult.Held;
    }

    public async Task<Appointment?> FindByTokenAsync(string token)
    {
        var hash = LinkToken.Hash(token);
        return await db.Appointments
            .Include(a => a.Slot).ThenInclude(s => s.Service)
            .SingleOrDefaultAsync(a => a.TokenHash == hash);
    }

    public bool CanConfirm(Appointment a) =>
        a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > clock.GetUtcNow() && a.Slot.StartsAt > clock.GetUtcNow();

    public async Task<bool> ConfirmAsync(string token)
    {
        var hash = LinkToken.Hash(token);
        var now = clock.GetUtcNow();
        // A single conditional update, so an expiry happening at the same moment can't be overwritten.
        var updated = await db.Appointments
            .Where(a => a.TokenHash == hash && a.Status == AppointmentStatus.Pending
                && a.HoldExpiresAt > now && a.Slot.StartsAt > now)
            .ExecuteUpdateAsync(u => u
                .SetProperty(a => a.Status, AppointmentStatus.Confirmed)
                .SetProperty(a => a.ConfirmedAt, now));
        return updated == 1;
    }
}
