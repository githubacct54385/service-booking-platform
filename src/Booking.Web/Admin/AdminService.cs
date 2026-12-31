using Booking.Web.Bookings;
using Booking.Web.Data;
using Booking.Web.Email;
using Booking.Web.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Booking.Web.Admin;

public enum BusinessStatus
{
    Active,
    /// <summary>Nobody has used the invite yet.</summary>
    InviteSent,
    /// <summary>No owner, and no invite that still works.</summary>
    NoOwner,
    Paused,
}

public record BusinessSummary(Business Business, BusinessStatus Status, string? OwnerEmail, Login? Removed);

/// <summary>What a business's setup looks like to an admin. No bookings and no customers.</summary>
public record SetupView(
    List<Service> Services, List<Staff> Staff, int Times, DateTimeOffset? NextTime,
    string? Venmo, bool? TwoFactor);

public enum CreateResult
{
    Done,
    BadName,
    BadAddress,
    AddressTaken,
    BadTimeZone,
    BadEmail,
}

/// <summary>What admins do with businesses. Every change is recorded with who made it.</summary>
public class AdminService(
    BookingDbContext db, Tenant tenant, IEmailSender email, IOptions<BookingOptions> options,
    TimeProvider clock, ILogger<AdminService> logger)
{
    public static readonly TimeSpan InviteLasts = TimeSpan.FromDays(7);

    public Task<Business?> FindAsync(int id) => db.Businesses.AsNoTracking().SingleOrDefaultAsync(b => b.Id == id);

    public async Task<List<BusinessSummary>> ListAsync()
    {
        var businesses = await db.Businesses.AsNoTracking().OrderBy(b => b.Name).ToListAsync();
        var summaries = new List<BusinessSummary>();
        foreach (var business in businesses)
        {
            summaries.Add(await SummaryAsync(business));
        }

        return summaries;
    }

    public async Task<BusinessSummary> SummaryAsync(Business business)
    {
        var accounts = await db.Users.AsNoTracking().Where(u => u.BusinessId == business.Id).ToListAsync();
        var owner = accounts.SingleOrDefault(a => a.RemovedAt is null);
        var removed = owner is null ? accounts.OrderByDescending(a => a.RemovedAt).FirstOrDefault() : null;
        var invite = owner is null ? await OpenInviteAsync(business.Id) : null;
        var status = owner is not null
            ? (business.Paused ? BusinessStatus.Paused : BusinessStatus.Active)
            : invite is not null ? BusinessStatus.InviteSent : BusinessStatus.NoOwner;
        return new BusinessSummary(business, status, owner?.Email ?? invite?.Email, removed);
    }

    private Task<Invite?> OpenInviteAsync(int businessId)
    {
        var now = clock.GetUtcNow();
        return db.Invites.AsNoTracking()
            .Where(i => i.BusinessId == businessId && i.UsedAt == null && i.RevokedAt == null && i.ExpiresAt > now)
            .OrderByDescending(i => i.Id)
            .FirstOrDefaultAsync();
    }

    public Task<List<AuditEntry>> HistoryAsync(int businessId) =>
        db.AuditEntries.AsNoTracking().Where(a => a.BusinessId == businessId)
            .OrderByDescending(a => a.Id).Take(20).ToListAsync();

    /// <summary>Adds a business and makes the invite for its owner.</summary>
    public async Task<(CreateResult Result, Business? Business, string? Link)> CreateAsync(
        string? name, string? slug, string? timeZone, string? ownerEmail, string admin)
    {
        name = name?.Trim() ?? "";
        slug = string.IsNullOrWhiteSpace(slug) ? Slugs.From(name) : slug.Trim().ToLowerInvariant();
        if (name.Length is 0 or > Business.MaxNameLength || name.Any(char.IsControl))
        {
            return (CreateResult.BadName, null, null);
        }

        if (!Slugs.IsValid(slug))
        {
            return (CreateResult.BadAddress, null, null);
        }

        if (timeZone is null || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _))
        {
            return (CreateResult.BadTimeZone, null, null);
        }

        if (await CleanOwnerEmailAsync(ownerEmail, businessId: null) is not { } address)
        {
            return (CreateResult.BadEmail, null, null);
        }

        var business = new Business { Name = name, Slug = slug, TimeZone = timeZone };
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Businesses.Add(business);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return (CreateResult.AddressTaken, null, null);
        }

        // A shop needs someone to book. The owner renames them.
        db.Staff.Add(new Staff { BusinessId = business.Id, Name = "Barber" });
        // The one time an admin writes to a business's own tables, so say which to the open connection.
        await db.Database.ExecuteSqlAsync(
            $"SELECT set_config('app.business_id', {business.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)}, true), set_config('app.admin', '', true)");
        await db.SaveChangesAsync();

        Record(business.Id, admin, $"Added the business and invited {address}");
        var link = AddInvite(business.Id, address);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return (CreateResult.Done, business, link);
    }

    /// <summary>
    /// A new link for the owner, or for someone to take over a business with none. Using it sets a new
    /// password and two-factor. Returns null if that address can't be used.
    /// </summary>
    public async Task<string?> InviteAsync(Business business, string? ownerEmail, string admin)
    {
        var summary = await SummaryAsync(business);
        // Only one owner at a time: someone else has to be removed first.
        var wanted = summary.Status is BusinessStatus.Active or BusinessStatus.Paused ? summary.OwnerEmail : ownerEmail;
        if (await CleanOwnerEmailAsync(wanted, business.Id) is not { } address)
        {
            return null;
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        await RevokeInvitesAsync(business.Id);
        var link = AddInvite(business.Id, address);
        Record(business.Id, admin, $"Made a new invite for {address}");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        if (summary.Status is BusinessStatus.Active or BusinessStatus.Paused)
        {
            await email.TrySendAsync(logger, address, "A new sign-in invite was made",
                $"An admin made a new invite for {business.Name}. Using it replaces your password and two-factor.\n\n" +
                "If you didn't ask for this, tell your admin.");
        }

        return link;
    }

    /// <summary>Signs the owner out for good and stops new bookings. Everything is kept.</summary>
    public async Task<bool> RemoveOwnerAsync(int businessId, string admin)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var owner = await db.Users.SingleOrDefaultAsync(u => u.BusinessId == businessId && u.RemovedAt == null);
        if (owner is null)
        {
            return false;
        }

        owner.RemovedAt = now;
        // Ends their sessions, even if they are restored later.
        owner.SecurityStamp = Guid.NewGuid().ToString("N");
        await RevokeInvitesAsync(businessId);
        await db.Businesses.Where(b => b.Id == businessId).ExecuteUpdateAsync(u => u.SetProperty(b => b.Paused, true));
        Record(businessId, admin, $"Removed the owner {owner.Email}");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<bool> RestoreOwnerAsync(int businessId, string admin)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (await db.Users.AnyAsync(u => u.BusinessId == businessId && u.RemovedAt == null))
        {
            return false;
        }

        var owner = await db.Users.Where(u => u.BusinessId == businessId)
            .OrderByDescending(u => u.RemovedAt).FirstOrDefaultAsync();
        if (owner is null)
        {
            return false;
        }

        owner.RemovedAt = null;
        await RevokeInvitesAsync(businessId);
        await db.Businesses.Where(b => b.Id == businessId).ExecuteUpdateAsync(u => u.SetProperty(b => b.Paused, false));
        Record(businessId, admin, $"Restored the owner {owner.Email}");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task SetPausedAsync(int businessId, bool paused, string admin)
    {
        // Not while the owner is removed: there would be nobody to look after new bookings.
        var owners = db.Users.Where(u => u.BusinessId == businessId);
        if (!paused && !await owners.AnyAsync(u => u.RemovedAt == null) && await owners.AnyAsync())
        {
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var changed = await db.Businesses.Where(b => b.Id == businessId && b.Paused != paused)
            .ExecuteUpdateAsync(u => u.SetProperty(b => b.Paused, paused));
        if (changed != 1)
        {
            return;
        }

        Record(businessId, admin, paused ? "Paused" : "Resumed");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    /// <summary>Read only: the database refuses changes and hides bookings while looking as an admin.</summary>
    public async Task<SetupView> SetupAsync(Business business)
    {
        tenant.UseAsAdmin(business);
        var now = clock.GetUtcNow();
        var until = now.AddDays(14);
        var times = db.Slots.Where(s => s.StartsAt > now && s.StartsAt < until && s.RemovedAt == null &&
            !s.Service.Retired && !s.Staff.Removed);
        var owner = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(u => u.BusinessId == business.Id && u.RemovedAt == null);
        return new SetupView(
            await db.Services.AsNoTracking().Where(s => !s.Retired).OrderBy(s => s.Name).ToListAsync(),
            await db.Staff.AsNoTracking().Where(s => !s.Removed).OrderBy(s => s.Id).ToListAsync(),
            await times.CountAsync(),
            await times.OrderBy(s => s.StartsAt).Select(s => (DateTimeOffset?)s.StartsAt).FirstOrDefaultAsync(),
            await db.ShopSettings.Select(s => s.VenmoUsername).SingleOrDefaultAsync(),
            owner?.TwoFactorEnabled);
    }

    /// <summary>Lower-cased, or null if it isn't an address or already signs in somewhere else.</summary>
    private async Task<string?> CleanOwnerEmailAsync(string? text, int? businessId)
    {
        var address = text?.Trim().ToLowerInvariant() ?? "";
        if (address.Length is 0 or > 254 || !MimeKit.MailboxAddress.TryParse(address, out var parsed) ||
            parsed.Address != address || !address.Contains('@'))
        {
            return null;
        }

        var normal = address.ToUpperInvariant();
        var taken = await db.Users.AnyAsync(u => u.NormalizedEmail == normal &&
            (u.IsAdmin || businessId == null || u.BusinessId != businessId));
        return taken ? null : address;
    }

    private string AddInvite(int businessId, string address)
    {
        var token = LinkToken.Create();
        var now = clock.GetUtcNow();
        db.Invites.Add(new Invite
        {
            BusinessId = businessId,
            Email = address,
            TokenHash = LinkToken.Hash(token),
            CreatedAt = now,
            ExpiresAt = now + InviteLasts,
        });
        return new Uri(options.Value.PublicUrl, $"invite/{token}").ToString();
    }

    private Task RevokeInvitesAsync(int businessId)
    {
        var now = clock.GetUtcNow();
        return db.Invites.Where(i => i.BusinessId == businessId && i.UsedAt == null && i.RevokedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(i => i.RevokedAt, now));
    }

    private void Record(int businessId, string admin, string action) => db.AuditEntries.Add(new AuditEntry
    {
        BusinessId = businessId,
        At = clock.GetUtcNow(),
        Who = admin,
        Action = action.Length > 200 ? action[..200] : action,
    });
}
