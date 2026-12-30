using Booking.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Booking.Web.Bookings;

public enum StaffResult
{
    Done,
    Invalid,
    NameTaken,
    /// <summary>They still have appointments coming, which need moving or cancelling first.</summary>
    Booked,
    /// <summary>A shop needs at least one person to book.</summary>
    LastOne,
}

/// <summary>The people customers can book. Only the owner changes them.</summary>
public class StaffService(BookingDbContext db, TimeProvider clock)
{
    private Task<List<Staff>>? _current;

    /// <summary>Everyone who can be booked. Read once per request.</summary>
    public Task<List<Staff>> CurrentAsync() =>
        _current ??= db.Staff.AsNoTracking().Where(s => !s.Removed).OrderBy(s => s.Id).ToListAsync();

    /// <summary>With one person there is nothing to choose, and their name is left off.</summary>
    public async Task<bool> HasTeamAsync() => (await CurrentAsync()).Count > 1;

    /// <summary>Whether the owner needs to see who each appointment was with, including people since removed.</summary>
    public async Task<bool> ShowNamesAsync() => await db.Staff.CountAsync() > 1;

    /// <summary>How many appointments each person has coming.</summary>
    public async Task<Dictionary<int, int>> UpcomingCountsAsync()
    {
        var now = clock.GetUtcNow();
        return await Upcoming(now).GroupBy(a => a.Slot.StaffId)
            .ToDictionaryAsync(g => g.Key, g => g.Count());
    }

    public async Task<StaffResult> AddAsync(string? name)
    {
        if (Clean(name) is not { } cleaned)
        {
            return StaffResult.Invalid;
        }

        if (await IsTakenAsync(cleaned, null))
        {
            return StaffResult.NameTaken;
        }

        db.Staff.Add(new Staff { Name = cleaned });
        await db.SaveChangesAsync();
        _current = null;
        return StaffResult.Done;
    }

    public async Task<StaffResult> RenameAsync(int id, string? name)
    {
        if (Clean(name) is not { } cleaned)
        {
            return StaffResult.Invalid;
        }

        if (await IsTakenAsync(cleaned, id))
        {
            return StaffResult.NameTaken;
        }

        var updated = await db.Staff.Where(s => s.Id == id && !s.Removed)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.Name, cleaned));
        _current = null;
        return updated == 1 ? StaffResult.Done : StaffResult.Invalid;
    }

    /// <summary>Takes someone off the booking page, along with their open times.</summary>
    public async Task<StaffResult> RemoveAsync(int id)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync();
        // One removal at a time, so two can't each see the other as the person left over.
        var staff = await db.Staff
            .FromSql($"""SELECT * FROM "Staff" WHERE NOT "Removed" ORDER BY "Id" FOR UPDATE""")
            .AsNoTracking()
            .ToListAsync();
        if (staff.All(s => s.Id != id))
        {
            return StaffResult.Invalid;
        }

        if (staff.Count == 1)
        {
            return StaffResult.LastOne;
        }

        // Waits for any booking of their times that is being saved right now.
        await db.Database.ExecuteSqlAsync(
            $"""SELECT 1 FROM "Slots" WHERE "StaffId" = {id} AND "StartsAt" > {now} FOR UPDATE""");
        if (await Upcoming(now).AnyAsync(a => a.Slot.StaffId == id))
        {
            return StaffResult.Booked;
        }

        await db.Slots.Where(s => s.StaffId == id && s.StartsAt > now && s.RemovedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RemovedAt, now));
        await db.Staff.Where(s => s.Id == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.Removed, true));
        await transaction.CommitAsync();
        _current = null;
        return StaffResult.Done;
    }

    private IQueryable<Appointment> Upcoming(DateTimeOffset now) =>
        db.Appointments.Where(a => a.Slot.StartsAt > now && (a.Status == AppointmentStatus.Confirmed ||
            (a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > now)));

    private Task<bool> IsTakenAsync(string name, int? except) =>
        db.Staff.AnyAsync(s => !s.Removed && s.Id != except && s.Name.ToLower() == name.ToLower());

    private static string? Clean(string? name)
    {
        var cleaned = name?.Trim() ?? "";
        // "Anyone" and "Everyone" are choices of their own on the booking and owner pages.
        return cleaned.Length is > 0 and <= Staff.MaxNameLength && !cleaned.Any(char.IsControl) &&
            !cleaned.Equals("Anyone", StringComparison.OrdinalIgnoreCase) &&
            !cleaned.Equals("Everyone", StringComparison.OrdinalIgnoreCase)
                ? cleaned
                : null;
    }
}
