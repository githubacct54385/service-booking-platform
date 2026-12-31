using System.ComponentModel.DataAnnotations;
using Booking.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Booking.Web.Pages.Account;

public class TwoFactorModel(SignInManager<Login> signIn) : PageModel
{
    [BindProperty, Required, StringLength(32)]
    public string Code { get; set; } = "";

    public async Task<IActionResult> OnGetAsync() =>
        await signIn.GetTwoFactorAuthenticationUserAsync() is null ? RedirectToPage("SignIn") : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (user is null)
        {
            return RedirectToPage("SignIn");
        }

        if (!ModelState.IsValid || await signIn.UserManager.IsLockedOutAsync(user))
        {
            return Failed();
        }

        var code = Code.Replace(" ", "");
        // Recovery codes contain a hyphen. Failed ones count toward lockout like any other code.
        var result = code.Contains('-')
            ? await signIn.TwoFactorRecoveryCodeSignInAsync(code)
            : await signIn.TwoFactorAuthenticatorSignInAsync(code, isPersistent: false, rememberClient: false);
        if (result.Succeeded)
        {
            return RedirectToPage(user.IsAdmin ? "/Admin/Index" : "/Owner/Index");
        }

        if (code.Contains('-'))
        {
            await signIn.UserManager.AccessFailedAsync(user);
        }

        return Failed();
    }

    private PageResult Failed()
    {
        ModelState.AddModelError("", "That code didn't work. After several failures, wait 15 minutes.");
        return Page();
    }
}
