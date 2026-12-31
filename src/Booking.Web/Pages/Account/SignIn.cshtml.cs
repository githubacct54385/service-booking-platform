using System.ComponentModel.DataAnnotations;
using Booking.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Booking.Web.Pages.Account;

public class SignInModel(SignInManager<Login> signIn) : PageModel
{
    [BindProperty, Required, EmailAddress]
    public string Email { get; set; } = "";

    [BindProperty, Required, DataType(DataType.Password)]
    public string Password { get; set; } = "";

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var result = await signIn.PasswordSignInAsync(Email, Password, isPersistent: false, lockoutOnFailure: true);
        if (result.RequiresTwoFactor)
        {
            return RedirectToPage("TwoFactor");
        }

        if (result.Succeeded)
        {
            return RedirectToPage("Setup");
        }

        // One message for every failure, so it doesn't reveal which accounts exist or are locked.
        ModelState.AddModelError("", "Sign-in failed. After several failures, wait 15 minutes.");
        return Page();
    }
}
