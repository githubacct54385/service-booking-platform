using System.Globalization;
using System.Text.RegularExpressions;
using Booking.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Booking.Web.Payments;

/// <summary>What the customer is shown about paying.</summary>
public record PayCard(decimal Amount, bool Paid, string? Username, string Code)
{
    /// <summary>Opens Venmo. Carries the amount and the code, and nothing about the customer.</summary>
    public string Link => string.Create(CultureInfo.InvariantCulture,
        $"https://venmo.com/u/{Uri.EscapeDataString(Username!)}?txn=pay&amount={Amount:0.##}&note={Code}");
}

/// <summary>
/// Venmo payments. The app never handles money and can't see Venmo: the owner checks there and
/// records what they found.
/// </summary>
public partial class PaymentService(BookingDbContext db, TimeProvider clock)
{
    private const int SettingsId = 1;

    public Task<string?> VenmoAsync() =>
        db.ShopSettings.Where(s => s.Id == SettingsId).Select(s => s.VenmoUsername).SingleOrDefaultAsync();

    /// <summary>The username without its "@", or null if it can't be one.</summary>
    public static string? Clean(string? username)
    {
        var name = username?.Trim().TrimStart('@') ?? "";
        return UsernameShape().IsMatch(name) ? name : null;
    }

    public async Task SaveVenmoAsync(string? username)
    {
        var settings = await db.ShopSettings.SingleOrDefaultAsync(s => s.Id == SettingsId);
        if (settings is null)
        {
            settings = new ShopSettings { Id = SettingsId };
            db.ShopSettings.Add(settings);
        }

        settings.VenmoUsername = username;
        await db.SaveChangesAsync();
    }

    public async Task<PayCard?> CardAsync(Appointment appointment)
    {
        if (appointment.PaidAt is not null)
        {
            return new PayCard(appointment.PaidAmount!.Value, true, null, appointment.PaymentCode);
        }

        return appointment.Status == AppointmentStatus.Confirmed &&
            Money.Due(appointment) is { } due &&
            await VenmoAsync() is { } username
                ? new PayCard(due, false, username, appointment.PaymentCode)
                : null;
    }

    public async Task MarkPaidAsync(int id)
    {
        var appointment = await db.Appointments.AsNoTracking().Include(a => a.Slot).ThenInclude(s => s.Service)
            .SingleOrDefaultAsync(a => a.Id == id);
        if (appointment is null || Money.Due(appointment) is not { } due)
        {
            return;
        }

        var now = clock.GetUtcNow();
        // Conditional, so pressing twice records it once.
        await ChangeAsync(id, $"Marked paid ({Money.Format(due)})",
            a => a.Status == AppointmentStatus.Confirmed && a.PaidAt == null,
            q => q.ExecuteUpdateAsync(u => u.SetProperty(a => a.PaidAt, now).SetProperty(a => a.PaidAmount, due)));
    }

    public Task UndoPaidAsync(int id) => ChangeAsync(id, "Marked not paid",
        a => a.PaidAt != null && a.RefundedAt == null,
        q => q.ExecuteUpdateAsync(u => u.SetProperty(a => a.PaidAt, (DateTimeOffset?)null)
            .SetProperty(a => a.PaidAmount, (decimal?)null)));

    public Task MarkRefundedAsync(int id)
    {
        var now = clock.GetUtcNow();
        return ChangeAsync(id, "Marked refunded",
            a => a.Status == AppointmentStatus.Cancelled && a.PaidAt != null && a.RefundedAt == null,
            q => q.ExecuteUpdateAsync(u => u.SetProperty(a => a.RefundedAt, now)));
    }

    public Task UndoRefundAsync(int id) => ChangeAsync(id, "Marked not refunded",
        a => a.RefundedAt != null,
        q => q.ExecuteUpdateAsync(u => u.SetProperty(a => a.RefundedAt, (DateTimeOffset?)null)));

    /// <summary>Kept until handled, however old: the slot has passed but the money is still owed.</summary>
    public Task<List<Appointment>> RefundsDueAsync() =>
        db.Appointments.AsNoTracking()
            .Where(a => a.Status == AppointmentStatus.Cancelled && a.PaidAt != null && a.RefundedAt == null)
            .OrderBy(a => a.PaidAt)
            .ToListAsync();

    private async Task ChangeAsync(
        int id,
        string action,
        System.Linq.Expressions.Expression<Func<Appointment, bool>> allowed,
        Func<IQueryable<Appointment>, Task<int>> update)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (await update(db.Appointments.Where(a => a.Id == id).Where(allowed)) != 1)
        {
            return;
        }

        db.AppointmentEvents.Add(new AppointmentEvent
        {
            AppointmentId = id,
            At = clock.GetUtcNow(),
            Actor = Actor.Owner,
            Action = action,
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{5,30}$")]
    private static partial Regex UsernameShape();
}
