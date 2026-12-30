using Booking.Web.Bookings;
using Booking.Web.Data;
using Booking.Web.Email;
using Booking.Web.Payments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Owner;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AppointmentModel(
    AppointmentService service, PaymentService payments, StaffService staff, TimeProvider clock,
    IOptions<BookingOptions> options, IOptions<SmtpOptions> smtp) : PageModel
{
    public BookingOptions Options => options.Value;
    public Appointment? Appointment { get; private set; }
    public List<Slot> Alternatives { get; private set; } = [];
    public List<AppointmentEvent> History { get; private set; } = [];
    public string? Message { get; private set; }
    public bool TakesVenmo { get; private set; }
    public bool HasTeam { get; private set; }
    public bool CanChange { get; private set; }
    public bool CanMark { get; private set; }
    /// <summary>The customer's other visits and missed appointments before this one.</summary>
    public int EarlierVisits { get; private set; }
    public List<DateTimeOffset> EarlierNoShows { get; private set; } = [];

    public Task<IActionResult> OnGetAsync(int id) => LoadAsync(id);

    public async Task<IActionResult> OnPostAttendanceAsync(int id, bool? attended)
    {
        await service.MarkAttendanceAsync(id, attended);
        return await LoadAsync(id);
    }

    public async Task<IActionResult> OnPostCancelAsync(int id)
    {
        Message = Explain(await service.CancelAsync(id, Actor.Owner), "Cancelled.");
        return await LoadAsync(id);
    }

    public async Task<IActionResult> OnPostMoveAsync(int id, int slotId)
    {
        Message = Explain(await service.MoveAsync(id, slotId, Actor.Owner), "Moved.");
        return await LoadAsync(id);
    }

    public async Task<IActionResult> OnPostPaidAsync(int id)
    {
        await payments.MarkPaidAsync(id);
        return await LoadAsync(id);
    }

    public async Task<IActionResult> OnPostUnpaidAsync(int id)
    {
        await payments.UndoPaidAsync(id);
        return await LoadAsync(id);
    }

    public async Task<IActionResult> OnPostRefundedAsync(int id)
    {
        await payments.MarkRefundedAsync(id);
        return await LoadAsync(id);
    }

    public async Task<IActionResult> OnPostUnrefundedAsync(int id)
    {
        await payments.UndoRefundAsync(id);
        return await LoadAsync(id);
    }

    private string Explain(ChangeResult result, string done) => result switch
    {
        ChangeResult.Done when smtp.Value.Enabled => $"{done} The customer has been emailed.",
        ChangeResult.Done => $"{done} An email would be sent to {Appointment?.CustomerEmail ?? "the customer"}.",
        ChangeResult.DoneNotNotified => $"{done} The email failed, so please contact the customer yourself.",
        ChangeResult.SlotUnavailable => "That time is no longer open.",
        _ => "This appointment can't be changed.",
    };

    private async Task<IActionResult> LoadAsync(int id)
    {
        Appointment = await service.FindAsync(id);
        if (Appointment is null)
        {
            return NotFound();
        }

        Alternatives = await service.AlternativesAsync(Appointment);
        History = await service.HistoryAsync(id);
        TakesVenmo = await payments.VenmoAsync() is not null;
        HasTeam = await staff.HasTeamAsync();
        CanChange = Appointment.Status is AppointmentStatus.Confirmed or AppointmentStatus.Pending &&
            Appointment.Slot.StartsAt > clock.GetUtcNow();
        CanMark = service.CanMarkAttendance(Appointment);
        var startsAt = Appointment.Slot.StartsAt;
        EarlierVisits = await service.VisitsAsync(Appointment.CustomerEmail, startsAt);
        EarlierNoShows = [.. (await service.NoShowTimesAsync([Appointment.CustomerEmail]))[Appointment.CustomerEmail]
            .Where(at => at < startsAt)];
        return Page();
    }
}
