using Booking.Web.Data;
using Booking.Web.Email;
using Booking.Web.Payments;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Owner;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class PaymentsModel(
    PaymentService payments, UserManager<Login> users, IEmailSender email,
    IOptions<SmtpOptions> smtp, ILogger<PaymentsModel> logger) : PageModel
{
    public string? Username { get; private set; }
    public string? Message { get; private set; }

    [BindProperty(SupportsGet = true)]
    public bool Setup { get; set; }

    public async Task OnGetAsync() => Username = await payments.VenmoAsync();

    public async Task<IActionResult> OnPostSaveAsync(string? username, string? code)
    {
        Username = await payments.VenmoAsync();
        var user = (await users.GetUserAsync(User))!;
        if (PaymentService.Clean(username) is not { } name)
        {
            Message = "A Venmo username is 5 to 30 letters, numbers, hyphens or underscores.";
            return Page();
        }

        // Where the money goes is worth more than a session left open, so ask for a fresh code.
        // Wrong ones count toward lockout, so a stolen session can't guess it.
        if (await users.IsLockedOutAsync(user) || !await users.VerifyTwoFactorTokenAsync(
            user, users.Options.Tokens.AuthenticatorTokenProvider, (code ?? "").Replace(" ", "")))
        {
            await users.AccessFailedAsync(user);
            Message = "That code didn't work. After several failures, wait 15 minutes.";
            return Page();
        }

        await users.ResetAccessFailedCountAsync(user);
        await payments.SaveVenmoAsync(name);
        Message = await TellAsync(user, "Saved.", $"Customers are now asked to pay @{name} on Venmo.");
        Username = name;
        Setup = false;
        return Page();
    }

    public async Task<IActionResult> OnPostOffAsync()
    {
        var user = (await users.GetUserAsync(User))!;
        await payments.SaveVenmoAsync(null);
        Message = await TellAsync(user, "Venmo is off.", "The Pay with Venmo button has been turned off.");
        return Page();
    }

    private async Task<string> TellAsync(Login user, string done, string change)
    {
        var sent = await email.TrySendAsync(logger, user.Email!, "Your Venmo setting changed",
            $"{change}\n\nIf this wasn't you, sign in and turn it off, then change your password.");
        return !smtp.Value.Enabled ? $"{done} An email would be sent to {user.Email}."
            : sent ? $"{done} We emailed {user.Email}."
            : $"{done} The email to {user.Email} failed.";
    }
}
