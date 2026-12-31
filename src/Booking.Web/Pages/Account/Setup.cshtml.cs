using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Booking.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Booking.Web.Pages.Account;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class SetupModel(UserManager<Login> users, SignInManager<Login> signIn) : PageModel
{
    [BindProperty, Required, StringLength(16)]
    public string Code { get; set; } = "";

    public string Key { get; private set; } = "";
    public string AppLink { get; private set; } = "";
    public List<string> RecoveryCodes { get; private set; } = [];
    public bool IsAdmin { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await users.GetUserAsync(User);
        // Once it's on, the key is never shown again.
        if (user is null || user.TwoFactorEnabled)
        {
            return RedirectToPage("SignIn");
        }

        await LoadKeyAsync(user);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var user = await users.GetUserAsync(User);
        if (user is null || user.TwoFactorEnabled)
        {
            return RedirectToPage("SignIn");
        }

        if (!ModelState.IsValid || !await users.VerifyTwoFactorTokenAsync(
            user, users.Options.Tokens.AuthenticatorTokenProvider, Code.Replace(" ", "")))
        {
            ModelState.AddModelError("", "That code didn't work.");
            await LoadKeyAsync(user);
            return Page();
        }

        await users.SetTwoFactorEnabledAsync(user, true);
        IsAdmin = user.IsAdmin;
        RecoveryCodes = [.. await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10) ?? []];
        await signIn.SignInWithClaimsAsync(user, isPersistent: false, [new Claim("amr", "mfa")]);
        return Page();
    }

    private async Task LoadKeyAsync(Login user)
    {
        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await users.ResetAuthenticatorKeyAsync(user);
            // A new key changes the account's security stamp, so the session has to be reissued with it.
            await signIn.RefreshSignInAsync(user);
            key = await users.GetAuthenticatorKeyAsync(user);
        }

        Key = key!;
        AppLink = $"otpauth://totp/Booking:{Uri.EscapeDataString(user.Email!)}?secret={key}&issuer=Booking";
    }
}
