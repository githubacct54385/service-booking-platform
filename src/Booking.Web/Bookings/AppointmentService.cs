using Booking.Web.Data;
using Booking.Web.Email;
using Booking.Web.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Booking.Web.Bookings;

public enum ChangeResult
{
    Done,
    /// <summary>Saved, but the email telling the customer could not be sent.</summary>
    DoneNotNotified,
    NotAllowed,
    SlotUnavailable,
}

/// <summary>Cancelling and moving appointments, by the customer or the owner.</summary>
public class AppointmentService(
    BookingDbContext db,
    IEmailSender email,
    IOptions<BookingOptions> options,
    StaffService staff,
    Tenant tenant,
    TimeProvider clock,
    ILogger<AppointmentService> logger)
{
    private readonly BookingOptions _options = options.Value;

    public Task<Appointment?> FindAsync(int id) => Query().SingleOrDefaultAsync(a => a.Id == id);

    public Task<Appointment?> FindAsync(string token)
    {
        var hash = LinkToken.Hash(token);
        return Query().SingleOrDefaultAsync(a => a.TokenHash == hash);
    }

    private IQueryable<Appointment> Query() =>
        db.Appointments.AsNoTracking()
            .Include(a => a.Slot).ThenInclude(s => s.Service)
            .Include(a => a.Slot).ThenInclude(s => s.Staff);

    public Task<List<Appointment>> UpcomingAsync()
    {
        var now = clock.GetUtcNow();
        return Query()
            .Where(a => a.Slot.StartsAt > now && (a.Status == AppointmentStatus.Confirmed ||
                (a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > now)))
            .OrderBy(a => a.Slot.StartsAt)
            .ToListAsync();
    }

    /// <summary>Appointments whose time has started, newest first. Holds that were never confirmed are left out.</summary>
    public IQueryable<Appointment> Past()
    {
        var now = clock.GetUtcNow();
        return Query().Where(a => a.Slot.StartsAt <= now &&
            (a.Status == AppointmentStatus.Confirmed || a.Status == AppointmentStatus.Cancelled));
    }

    public static IQueryable<Appointment> Unmarked(IQueryable<Appointment> past) =>
        past.Where(a => a.Status == AppointmentStatus.Confirmed && a.Attended == null);

    public static IQueryable<Appointment> NoShows(IQueryable<Appointment> past) =>
        past.Where(a => a.Status == AppointmentStatus.Confirmed && a.Attended == false);

    public bool CanMarkAttendance(Appointment a) =>
        a.Status == AppointmentStatus.Confirmed && a.Slot.StartsAt <= clock.GetUtcNow();

    /// <summary>Records whether the customer came. Null clears the mark.</summary>
    public async Task MarkAttendanceAsync(int id, bool? attended)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync();
        // Conditional, so pressing twice records it once.
        var updated = await db.Appointments
            .Where(a => a.Id == id && a.Status == AppointmentStatus.Confirmed && a.Slot.StartsAt <= now && a.Attended != attended)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.Attended, attended));
        if (updated != 1)
        {
            return;
        }

        await RecordAsync(id, Actor.Owner, attended switch
        {
            true => "Marked came",
            false => "Marked no-show",
            null => "Cleared attendance",
        });
        await transaction.CommitAsync();
    }

    /// <summary>Start times of the missed appointments for each of these email addresses.</summary>
    public async Task<ILookup<string, DateTimeOffset>> NoShowTimesAsync(IEnumerable<string> emails)
    {
        var wanted = emails.Distinct().ToList();
        var missed = await db.Appointments
            .Where(a => wanted.Contains(a.CustomerEmail) && a.Status == AppointmentStatus.Confirmed && a.Attended == false)
            .OrderBy(a => a.Slot.StartsAt)
            .Select(a => new { a.CustomerEmail, a.Slot.StartsAt })
            .ToListAsync();
        return missed.ToLookup(a => a.CustomerEmail, a => a.StartsAt);
    }

    /// <summary>Earlier times this customer kept, or that passed without being marked.</summary>
    public Task<int> VisitsAsync(string email, DateTimeOffset before) =>
        Past().CountAsync(a => a.CustomerEmail == email && a.Slot.StartsAt < before &&
            a.Status == AppointmentStatus.Confirmed && a.Attended != false);

    public Task<List<AppointmentEvent>> HistoryAsync(int appointmentId) =>
        db.AppointmentEvents.Where(e => e.AppointmentId == appointmentId).OrderBy(e => e.Id).ToListAsync();

    public bool CustomerCanChange(Appointment a) =>
        a.Status == AppointmentStatus.Confirmed &&
        a.Slot.StartsAt > clock.GetUtcNow().AddHours(_options.NoticeHours);

    private bool CanChange(Appointment a, Actor actor) => actor == Actor.Customer
        ? CustomerCanChange(a)
        : a.Status is AppointmentStatus.Confirmed or AppointmentStatus.Pending && a.Slot.StartsAt > clock.GetUtcNow();

    public async Task<ChangeResult> CancelAsync(int id, Actor actor)
    {
        var appointment = await FindAsync(id);
        if (appointment is null)
        {
            return ChangeResult.NotAllowed;
        }

        // Repeating a cancellation is harmless and succeeds.
        if (appointment.Status == AppointmentStatus.Cancelled)
        {
            return ChangeResult.Done;
        }

        if (!CanChange(appointment, actor))
        {
            return ChangeResult.NotAllowed;
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var updated = await db.Appointments
            .Where(a => a.Id == id && a.Status == appointment.Status && a.SlotId == appointment.SlotId)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.Status, AppointmentStatus.Cancelled));
        if (updated != 1)
        {
            return ChangeResult.NotAllowed;
        }

        await RecordAsync(id, actor, "Cancelled");
        await transaction.CommitAsync();

        var sent = await email.TrySendAsync(logger, appointment.CustomerEmail, "Your appointment is cancelled",
            $"Cancelled: {ShopTime.Describe(appointment.Slot, tenant.Current, await staff.HasTeamAsync())}\n\n" +
            (appointment.PaidAt is not null && appointment.RefundedAt is null
                ? "You had paid, so the shop will send your refund in Venmo.\n\n"
                : "") +
            $"Book another time at {tenant.Current.Link(_options, "")}");
        return sent ? ChangeResult.Done : ChangeResult.DoneNotNotified;
    }

    /// <summary>Open times the appointment could move to.</summary>
    public Task<List<Slot>> AlternativesAsync(Appointment appointment)
    {
        var now = clock.GetUtcNow();
        return db.Slots
            .Include(s => s.Service)
            .Include(s => s.Staff)
            .Where(s => s.ServiceId == appointment.Slot.ServiceId && s.StartsAt > now && s.RemovedAt == null && !s.Service.Retired && !s.Staff.Removed &&
                !s.Appointments.Any(a => a.Status == AppointmentStatus.Confirmed ||
                    (a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > now)))
            .OrderBy(s => s.StartsAt)
            .ToListAsync();
    }

    /// <param name="token">
    /// The customer's existing link. The owner doesn't have it, so a new one is issued and emailed instead.
    /// </param>
    public async Task<ChangeResult> MoveAsync(int id, int slotId, Actor actor, string? token = null)
    {
        var appointment = await FindAsync(id);
        if (appointment is null)
        {
            return ChangeResult.NotAllowed;
        }

        if (appointment.SlotId == slotId && appointment.Status == AppointmentStatus.Confirmed)
        {
            return ChangeResult.Done;
        }

        if (!CanChange(appointment, actor) || (actor == Actor.Customer && tenant.Current.Paused))
        {
            return ChangeResult.NotAllowed;
        }

        var now = clock.GetUtcNow();
        var link = token ?? LinkToken.Create();
        var hash = LinkToken.Hash(link);

        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!await db.LockOpenSlotAsync(slotId, now) ||
            !await db.Slots.AnyAsync(s => s.Id == slotId && s.ServiceId == appointment.Slot.ServiceId))
        {
            return ChangeResult.SlotUnavailable;
        }

        await db.Appointments
            .Where(a => a.SlotId == slotId && a.Status == AppointmentStatus.Pending && a.HoldExpiresAt <= now)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.Status, AppointmentStatus.Expired));

        try
        {
            var updated = await db.Appointments
                .Where(a => a.Id == id && a.Status == appointment.Status && a.SlotId == appointment.SlotId)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.SlotId, slotId).SetProperty(a => a.TokenHash, hash));
            if (updated != 1)
            {
                return ChangeResult.NotAllowed;
            }
        }
        catch (PostgresException e) when (e.ConstraintName == BookingDbContext.OneActiveAppointmentPerSlot)
        {
            return ChangeResult.SlotUnavailable;
        }

        var moved = await db.Slots.AsNoTracking().Include(s => s.Service).Include(s => s.Staff).SingleAsync(s => s.Id == slotId);
        var change = $"Moved from {ShopTime.Format(appointment.Slot.StartsAt, tenant.Current)} to {ShopTime.Format(moved.StartsAt, tenant.Current)}";
        if (moved.StaffId != appointment.Slot.StaffId)
        {
            change += $", now with {moved.Staff.Name}";
        }

        await RecordAsync(id, actor, change);
        await transaction.CommitAsync();

        // A booking the customer hadn't confirmed yet keeps needing confirmation.
        var page = appointment.Status == AppointmentStatus.Pending ? "Confirm" : "Manage";
        var sent = await email.TrySendAsync(logger, appointment.CustomerEmail, "Your appointment has moved",
            $"Your new time: {ShopTime.Describe(moved, tenant.Current, await staff.HasTeamAsync())}\n\n" +
            $"Manage it here:\n\n{tenant.Current.Link(_options, $"Bookings/{page}/{link}")}");
        return sent ? ChangeResult.Done : ChangeResult.DoneNotNotified;
    }

    private Task RecordAsync(int appointmentId, Actor actor, string action)
    {
        db.AppointmentEvents.Add(new AppointmentEvent
        {
            AppointmentId = appointmentId,
            At = clock.GetUtcNow(),
            Actor = actor,
            Action = action,
        });
        return db.SaveChangesAsync();
    }
}
