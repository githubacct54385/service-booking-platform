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
    StaffService staff,
    Tenant tenant,
    TimeProvider clock,
    ILogger<BookingService> logger)
{
    private readonly BookingOptions _options = options.Value;

    public Task<List<Slot>> OpenSlotsAsync()
    {
        var now = clock.GetUtcNow();
        if (tenant.Current.Paused)
        {
            return Task.FromResult(new List<Slot>());
        }

        return db.Slots
            .Include(s => s.Service)
            .Include(s => s.Staff)
            .Where(s => s.StartsAt > now && s.RemovedAt == null && !s.Service.Retired && !s.Staff.Removed && !s.Appointments.Any(a =>
                a.Status == AppointmentStatus.Confirmed ||
                (a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > now)))
            .OrderBy(s => s.StartsAt)
            .ToListAsync();
    }

    /// <summary>
    /// For a customer happy with anyone: one slot for each start time, going to whoever has the
    /// fewest appointments that day.
    /// </summary>
    public async Task<List<Slot>> OnePerTimeAsync(IEnumerable<Slot> open)
    {
        var now = clock.GetUtcNow();
        var taken = await db.Appointments
            .Where(a => a.Slot.StartsAt > now && (a.Status == AppointmentStatus.Confirmed ||
                (a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > now)))
            .Select(a => new { a.Slot.StaffId, a.Slot.StartsAt })
            .ToListAsync();
        var load = taken.CountBy(a => (a.StaffId, ShopTime.Of(a.StartsAt, tenant.Current).Date)).ToDictionary();
        return [.. open.GroupBy(s => s.StartsAt)
            .Select(g => g.OrderBy(s => load.GetValueOrDefault((s.StaffId, ShopTime.Of(s, tenant.Current).Date)))
                .ThenBy(s => s.StaffId).First())
            .OrderBy(s => s.StartsAt)];
    }

    /// <summary>A slot whether or not it is still open, to describe what someone has just held.</summary>
    public Task<Slot?> FindSlotAsync(int slotId) =>
        db.Slots.Include(s => s.Service).Include(s => s.Staff).SingleOrDefaultAsync(s => s.Id == slotId);

    public async Task<Slot?> FindOpenSlotAsync(int slotId) =>
        (await OpenSlotsAsync()).SingleOrDefault(s => s.Id == slotId);

    /// <summary>
    /// Holds a slot and emails the confirmation link. Sending the same submission again
    /// (a double click, or a retry after a dropped connection) succeeds without a second email.
    /// </summary>
    public async Task<HoldResult> HoldAsync(int slotId, string name, string address, Guid submissionId)
    {
        address = address.Trim().ToLowerInvariant();
        var result = await TryHoldAsync(slotId, name, address, submissionId);

        // Checked after a refusal, not before, so it also covers two copies arriving at once:
        // the database lets one in, and the other finds it here.
        return result != HoldResult.Held && await IsRepeatAsync(slotId, address, submissionId)
            ? HoldResult.Held
            : result;
    }

    private Task<bool> IsRepeatAsync(int slotId, string address, Guid submissionId)
    {
        var now = clock.GetUtcNow();
        // The id must come with the same slot and email, and the booking must still be live.
        return submissionId == Guid.Empty
            ? Task.FromResult(false)
            : db.Appointments.AnyAsync(a =>
                a.SubmissionId == submissionId && a.SlotId == slotId && a.CustomerEmail == address &&
                (a.Status == AppointmentStatus.Confirmed ||
                    (a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > now)));
    }

    private async Task<HoldResult> TryHoldAsync(int slotId, string name, string address, Guid submissionId)
    {
        var now = clock.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync();
        if (tenant.Current.Paused || !await db.LockOpenSlotAsync(slotId, now))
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
            Price = await db.Slots.Where(s => s.Id == slotId).Select(s => s.Service.Price).SingleAsync(),
            CustomerName = name.Trim(),
            CustomerEmail = address,
            TokenHash = LinkToken.Hash(token),
            SubmissionId = submissionId,
            Status = AppointmentStatus.Pending,
            CreatedAt = now,
            HoldExpiresAt = now.AddMinutes(_options.HoldMinutes),
        };
        db.Appointments.Add(appointment);

        try
        {
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException
        {
            ConstraintName: BookingDbContext.OneActiveAppointmentPerSlot,
        })
        {
            return HoldResult.SlotUnavailable;
        }

        var link = tenant.Current.Link(_options, $"Bookings/Confirm/{token}");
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
            .Include(a => a.Slot).ThenInclude(s => s.Staff)
            .SingleOrDefaultAsync(a => a.TokenHash == hash);
    }

    public bool CanConfirm(Appointment a) =>
        !tenant.Current.Paused &&
        a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > clock.GetUtcNow() && a.Slot.StartsAt > clock.GetUtcNow();

    public async Task<bool> ConfirmAsync(string token)
    {
        var hash = LinkToken.Hash(token);
        var now = clock.GetUtcNow();
        if (tenant.Current.Paused)
        {
            return false;
        }

        // A single conditional update, so an expiry happening at the same moment can't be overwritten.
        var updated = await db.Appointments
            .Where(a => a.TokenHash == hash && a.Status == AppointmentStatus.Pending
                && a.HoldExpiresAt > now && a.Slot.StartsAt > now)
            .ExecuteUpdateAsync(u => u
                .SetProperty(a => a.Status, AppointmentStatus.Confirmed)
                .SetProperty(a => a.ConfirmedAt, now));
        if (updated != 1)
        {
            return false;
        }

        var appointment = (await FindByTokenAsync(token))!;
        db.AppointmentEvents.Add(new AppointmentEvent
        {
            AppointmentId = appointment.Id,
            At = now,
            Actor = Actor.Customer,
            Action = "Confirmed",
        });
        await db.SaveChangesAsync();

        await email.TrySendAsync(logger, appointment.CustomerEmail, "You're booked",
            $"{ShopTime.Describe(appointment.Slot, tenant.Current, await staff.HasTeamAsync())}\n\n" +
            $"Cancel or reschedule here:\n\n{tenant.Current.Link(_options, $"Bookings/Manage/{token}")}");
        return true;
    }
}
