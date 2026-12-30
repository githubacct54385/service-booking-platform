using System.ComponentModel.DataAnnotations;
using Booking.Web.Bookings;
using Booking.Web.Data;
using Booking.Web.Email;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Bookings;

public class NewModel(
    BookingService bookings, IOptions<BookingOptions> options, IOptions<SmtpOptions> smtp, DemoOutbox outbox) : PageModel
{
    public class Form
    {
        [Required, StringLength(100)]
        public string Name { get; set; } = "";

        [Required, EmailAddress, StringLength(254)]
        public string Email { get; set; } = "";

        public Guid SubmissionId { get; set; }
    }

    [BindProperty]
    public Form Input { get; set; } = new();

    /// <summary>The customer chose "Anyone", so the page says who was picked.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Any { get; set; }

    public Slot? Slot { get; private set; }
    public bool Sent { get; private set; }
    public int HoldMinutes => options.Value.HoldMinutes;
    public bool Demo => !smtp.Value.Enabled;

    /// <summary>Set only in a demo, where there is no email to carry the link.</summary>
    public string? DemoLink => Demo ? outbox.Link : null;

    public BookingOptions Options => options.Value;

    public async Task OnGetAsync(int slotId)
    {
        Input.SubmissionId = Guid.NewGuid();
        Slot = await bookings.FindOpenSlotAsync(slotId);
    }

    public async Task<IActionResult> OnPostAsync(int slotId)
    {
        // The attribute above accepts some things the mail library can't send to.
        if (ModelState.IsValid &&
            (!MimeKit.MailboxAddress.TryParse(Input.Email, out var parsed) || parsed.Address != Input.Email.Trim()))
        {
            ModelState.AddModelError("Input.Email", "Enter a valid email address.");
        }

        if (!ModelState.IsValid)
        {
            Slot = await bookings.FindOpenSlotAsync(slotId);
            return Page();
        }

        // Don't check availability first: a repeated submit finds its own slot already taken.
        switch (await bookings.HoldAsync(slotId, Input.Name, Input.Email, Input.SubmissionId))
        {
            case HoldResult.Held:
                Sent = true;
                Slot = await bookings.FindSlotAsync(slotId);
                break;
            case HoldResult.TooManyPending:
                Slot = await bookings.FindOpenSlotAsync(slotId);
                ModelState.AddModelError("", "Confirm the times you're already holding, or wait for them to expire.");
                break;
        }

        return Page();
    }
}
