using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Booking.Web.Bookings;
using Booking.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Bookings;

public class NewModel(BookingService bookings, IOptions<BookingOptions> options) : PageModel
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

    public Slot? Slot { get; private set; }
    public bool Sent { get; private set; }
    public string When => Slot is null
        ? ""
        : ShopTime.Of(Slot, options.Value).ToString("dddd, MMMM d, h:mm tt", CultureInfo.InvariantCulture);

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
                break;
            case HoldResult.TooManyPending:
                Slot = await bookings.FindOpenSlotAsync(slotId);
                ModelState.AddModelError("", "Confirm the times you're already holding, or wait for them to expire.");
                break;
        }

        return Page();
    }
}
