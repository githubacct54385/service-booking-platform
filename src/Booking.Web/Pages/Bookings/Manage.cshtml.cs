using Booking.Web.Bookings;
using Booking.Web.Data;
using Booking.Web.Payments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Bookings;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ManageModel(AppointmentService appointments, PaymentService payments, IOptions<BookingOptions> options) : PageModel
{
    public Appointment? Appointment { get; private set; }
    public List<Slot> Alternatives { get; private set; } = [];
    public bool CanChange { get; private set; }
    public string? Message { get; private set; }
    public BookingOptions Options => options.Value;
    public PayCard? Pay { get; private set; }
    public DayPicker? Days { get; private set; }
    public List<Slot> Times { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public DateOnly? Day { get; set; }

    public Task OnGetAsync(string token) => LoadAsync(token);

    public async Task OnPostCancelAsync(string token)
    {
        // The appointment is always found from the secret link, never from a posted id.
        if (await appointments.FindAsync(token) is { } found &&
            await appointments.CancelAsync(found.Id, Actor.Customer) == ChangeResult.NotAllowed)
        {
            Message = "This appointment can no longer be changed online.";
        }

        await LoadAsync(token);
    }

    public async Task OnPostMoveAsync(string token, int slotId)
    {
        if (await appointments.FindAsync(token) is { } found)
        {
            Message = await appointments.MoveAsync(found.Id, slotId, Actor.Customer, token) switch
            {
                ChangeResult.Done => "Your appointment has moved.",
                ChangeResult.DoneNotNotified => "Your appointment has moved, but we couldn't email you.",
                ChangeResult.SlotUnavailable => "That time was just taken. Pick another.",
                _ => "This appointment can no longer be changed online.",
            };
        }

        await LoadAsync(token);
    }

    private async Task LoadAsync(string token)
    {
        var appointment = await appointments.FindAsync(token);
        // Unconfirmed, expired and past bookings have nothing to manage.
        if (appointment?.Status is not (AppointmentStatus.Confirmed or AppointmentStatus.Cancelled))
        {
            return;
        }

        Appointment = appointment;
        Pay = await payments.CardAsync(appointment);
        CanChange = appointments.CustomerCanChange(appointment);
        if (CanChange)
        {
            Alternatives = await appointments.AlternativesAsync(appointment);
            Days = DayPicker.For(Alternatives.Select(s => ShopTime.Day(s, options.Value)), Day);
            Times = [.. Alternatives.Where(s => ShopTime.Day(s, options.Value) == Days.Selected)];
        }
    }
}
