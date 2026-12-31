using Booking.Web.Data;
using Microsoft.AspNetCore.Identity;

namespace Booking.Web.Admin;

public static class FreshCode
{
    public const string Failed = "That code didn't work. After several failures, wait 15 minutes.";

    /// <summary>
    /// Asks an admin for their authenticator code again before touching an owner's access, so a
    /// session left open isn't enough. Wrong ones count toward lockout.
    /// </summary>
    public static async Task<bool> ConfirmCodeAsync(this UserManager<Login> users, Login account, string? code)
    {
        if (await users.IsLockedOutAsync(account) || !await users.VerifyTwoFactorTokenAsync(
            account, users.Options.Tokens.AuthenticatorTokenProvider, (code ?? "").Replace(" ", "")))
        {
            await users.AccessFailedAsync(account);
            return false;
        }

        await users.ResetAccessFailedCountAsync(account);
        return true;
    }
}
