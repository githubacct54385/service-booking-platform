using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Booking.Web.Bookings;
using Booking.Web.Data;
using Booking.Web.Email;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Owner;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class BookModel(
    OwnerBookingService owner, BookingService bookings, ScheduleService schedule, StaffService staff,
    Tenant tenant, TimeProvider clock, IOptions<SmtpOptions> smtp, DemoOutbox outbox) : PageModel
{
    /// <summary>The value of the time choice that means "a time I'll type".</summary>
    public const string Other = "other";

    /// <summary>How far ahead a day can be picked for a time that isn't listed.</summary>
    private const int DaysShown = 14;

    public class Form
    {
        [Required(ErrorMessage = "Enter the customer's email."), EmailAddress, StringLength(254)]
        public string Email { get; set; } = "";

        [StringLength(100)]
        public string? Name { get; set; }

        /// <summary>A slot id, or <see cref="Other"/>.</summary>
        public string? Time { get; set; }

        /// <summary>The typed time of day, with <see cref="Other"/>.</summary>
        public string? StartsAt { get; set; }

        /// <summary>Open times the owner has been told this one replaces.</summary>
        public List<int> Replace { get; set; } = [];

        public Guid SubmissionId { get; set; }
    }

    [BindProperty]
    public Form Input { get; set; } = new();

    public Business Business => tenant.Current;
    public List<Service> Services { get; private set; } = [];
    public IReadOnlyList<Staff> Barbers { get; private set; } = [];
    public int ServiceId { get; private set; }
    public int StaffId { get; private set; }
    public DayPicker Days { get; private set; } = new([], null);
    public List<Slot> Open { get; private set; } = [];
    public List<Slot> Replaces { get; private set; } = [];
    public Appointment? Booked { get; private set; }
    public bool Notified { get; private set; }
    public bool Demo => !smtp.Value.Enabled;
    public string? DemoLink => Demo ? outbox.Link : null;

    public async Task OnGetAsync(int? service, int? barber, DateOnly? day, int? slot)
    {
        Input.SubmissionId = Guid.NewGuid();
        Input.Time = slot?.ToString(CultureInfo.InvariantCulture);
        await LoadAsync(service, barber, day);
    }

    public async Task<IActionResult> OnPostAsync(int? service, int? barber, DateOnly? day)
    {
        await LoadAsync(service, barber, day);

        // The attribute above accepts some things the mail library can't send to.
        if (ModelState.IsValid &&
            (!MimeKit.MailboxAddress.TryParse(Input.Email, out var parsed) || parsed.Address != Input.Email.Trim()))
        {
            ModelState.AddModelError("Input.Email", "Enter a valid email address.");
        }

        var other = Input.Time == Other;
        TimeOnly typed = default;
        var slotId = 0;
        if (other && !TimeOnly.TryParse(Input.StartsAt, CultureInfo.InvariantCulture, out typed))
        {
            ModelState.AddModelError("", "Enter the time it starts.");
        }
        else if (!other && !int.TryParse(Input.Time, NumberStyles.None, CultureInfo.InvariantCulture, out slotId))
        {
            ModelState.AddModelError("", "Pick a time.");
        }

        if (!ModelState.IsValid || Days.Selected is not { } date)
        {
            return Page();
        }

        var made = other
            ? await owner.BookNewTimeAsync(ServiceId, StaffId, date.ToDateTime(typed), Input.Email, Input.Name,
                Input.SubmissionId, Input.Replace)
            : await owner.BookSlotAsync(slotId, Input.Email, Input.Name, Input.SubmissionId);
        switch (made.Result)
        {
            case OwnerBookingResult.Booked or OwnerBookingResult.BookedNotNotified:
                Booked = made.Appointment;
                Notified = made.Result == OwnerBookingResult.Booked;
                break;
            case OwnerBookingResult.WouldReplace:
                Replaces = made.Replaces!;
                Input.Replace = [.. Replaces.Select(s => s.Id)];
                // The hidden fields must carry the new list, not the one that was posted.
                ModelState.Clear();
                break;
            default:
                ModelState.AddModelError("", made.Result switch
                {
                    OwnerBookingResult.Taken => "That time is already taken.",
                    OwnerBookingResult.InThePast => "That time is in the past.",
                    OwnerBookingResult.Paused => "Your business is paused, so nothing new can be booked.",
                    _ => "That isn't a valid time.",
                });
                // Someone may just have taken it.
                await LoadAsync(service, barber, day);
                break;
        }

        return Page();
    }

    private async Task LoadAsync(int? service, int? barber, DateOnly? day)
    {
        Services = await schedule.ServicesAsync();
        Barbers = await staff.CurrentAsync();
        ServiceId = Services.FirstOrDefault(s => s.Id == service)?.Id ?? Services.FirstOrDefault()?.Id ?? 0;
        StaffId = Barbers.FirstOrDefault(s => s.Id == barber)?.Id ?? Barbers[0].Id;

        var open = (await bookings.OpenSlotsAsync()).Where(s => s.ServiceId == ServiceId && s.StaffId == StaffId).ToList();
        var today = DateOnly.FromDateTime(ShopTime.Of(clock.GetUtcNow(), tenant.Current));
        var days = Enumerable.Range(0, DaysShown).Select(today.AddDays)
            .Concat(open.Select(s => ShopTime.Day(s, tenant.Current)))
            // A day already chosen stays, even if its last open time has just gone, so that
            // a typed time is never booked on a different day.
            .Concat(day is { } wanted && wanted >= today ? [wanted] : Array.Empty<DateOnly>())
            .ToList();
        // Opens on the first day with something free.
        Days = DayPicker.For(days, day, open.Count > 0 ? ShopTime.Day(open[0], tenant.Current) : today);
        Open = [.. open.Where(s => ShopTime.Day(s, tenant.Current) == Days.Selected)];
    }
}
