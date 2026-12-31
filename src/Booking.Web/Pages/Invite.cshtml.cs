using System.ComponentModel.DataAnnotations;
using Booking.Web.Data;
using Booking.Web.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Booking.Web.Pages;

/// <summary>Where an invited owner sets their password, on the way to setting up two-factor.</summary>
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class InviteModel(
    BookingDbContext db, UserManager<Login> users, SignInManager<Login> signIn, Tenant tenant,
    TimeProvider clock) : PageModel
{
    [BindProperty, DataType(DataType.Password)]
    public string? Password { get; set; }

    [BindProperty, DataType(DataType.Password)]
    public string? Again { get; set; }

    public Invite? Invite { get; private set; }

    public Task OnGetAsync(string token) => LoadAsync(token);

    public async Task<IActionResult> OnPostAsync(string token)
    {
        await LoadAsync(token);
        if (Invite is null)
        {
            return Page();
        }

        if (string.IsNullOrEmpty(Password) || Password != Again)
        {
            ModelState.AddModelError("", "Enter the same password twice.");
            return Page();
        }

        foreach (var validator in users.PasswordValidators)
        {
            var valid = await validator.ValidateAsync(users, new Login(), Password);
            foreach (var error in valid.Errors)
            {
                ModelState.AddModelError("", error.Description);
            }
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync();
        // Conditional, so a link can be used once however many times it is sent.
        var used = await db.Invites
            .Where(i => i.Id == Invite.Id && i.UsedAt == null && i.RevokedAt == null && i.ExpiresAt > now)
            .ExecuteUpdateAsync(u => u.SetProperty(i => i.UsedAt, now));
        if (used != 1)
        {
            Invite = null;
            return Page();
        }

        var account = await users.FindByEmailAsync(Invite.Email);
        if (account is not null && (account.IsAdmin || account.BusinessId != Invite.BusinessId))
        {
            Invite = null;
            return Page();
        }

        // A business left without its owner is paused. Whoever this invite brings in starts it again.
        // Otherwise a pause stays as the admin left it.
        var owners = db.Users.Where(u => u.BusinessId == Invite.BusinessId);
        var vacated = !await owners.AnyAsync(u => u.RemovedAt == null) && await owners.AnyAsync(u => u.RemovedAt != null);

        // One owner at a time.
        var others = await db.Users
            .Where(u => u.BusinessId == Invite.BusinessId && u.RemovedAt == null && (account == null || u.Id != account.Id))
            .ToListAsync();
        foreach (var other in others)
        {
            other.RemovedAt = now;
            other.SecurityStamp = Guid.NewGuid().ToString("N");
        }

        await db.SaveChangesAsync();
        IdentityResult result;
        if (account is null)
        {
            account = new Login { UserName = Invite.Email, Email = Invite.Email, BusinessId = Invite.BusinessId };
            result = await users.CreateAsync(account, Password);
        }
        else
        {
            account.RemovedAt = null;
            account.PasswordHash = users.PasswordHasher.HashPassword(account, Password);
            account.TwoFactorEnabled = false;
            account.LockoutEnd = null;
            account.AccessFailedCount = 0;
            // The old key and recovery codes stop working with the old password.
            await users.ResetAuthenticatorKeyAsync(account);
            await users.GenerateNewTwoFactorRecoveryCodesAsync(account, 10);
            result = await users.UpdateSecurityStampAsync(account);
        }

        if (!result.Succeeded)
        {
            throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        if (vacated)
        {
            await db.Businesses.Where(b => b.Id == Invite.BusinessId)
                .ExecuteUpdateAsync(u => u.SetProperty(b => b.Paused, false));
        }

        await transaction.CommitAsync();
        await signIn.SignOutAsync();
        await signIn.SignInAsync(account, isPersistent: false);
        return RedirectToPage("/Account/Setup");
    }

    private async Task LoadAsync(string token)
    {
        var hash = LinkToken.Hash(token);
        var now = clock.GetUtcNow();
        Invite = await db.Invites.AsNoTracking().SingleOrDefaultAsync(
            i => i.TokenHash == hash && i.UsedAt == null && i.RevokedAt == null && i.ExpiresAt > now);
        if (Invite is not null)
        {
            tenant.Use(await db.Businesses.AsNoTracking().SingleAsync(b => b.Id == Invite.BusinessId));
        }
    }
}
