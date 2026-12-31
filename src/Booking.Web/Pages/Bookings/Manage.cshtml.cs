using Booking.Web.Bookings;
using Booking.Web.Data;
using Booking.Web.Payments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Booking.Web.Pages.Bookings;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ManageModel(AppointmentService appointments, PaymentService payments,
    BookingService bookings, StaffService staff, Tenant tenant) : PageModel
{
    public Appointment? Appointment { get; private set; }
    public List<Slot> Alternatives { get; private set; } = [];
    public bool CanChange { get; private set; }
    /// <summary>A paused business lets people cancel, but takes no new times.</summary>
    public bool CanMove { get; private set; }
    public string? Message { get; private set; }
    public PayCard? Pay { get; private set; }
    public DayPicker? Days { get; private set; }
    public List<Slot> Times { get; private set; } = [];
    public StaffPicker? Barbers { get; private set; }

    /// <summary>Who to move to. Unset means the same person, and 0 means anyone.</summary>
    [BindProperty(SupportsGet = true)]
    public int? Barber { get; set; }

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
        CanMove = CanChange && !tenant.Current.Paused;
        if (CanMove)
        {
            Alternatives = await appointments.AlternativesAsync(appointment);
            var offered = Alternatives;
            if (await staff.HasTeamAsync())
            {
                Barbers = StaffPicker.For(await staff.CurrentAsync(), Barber ?? appointment.Slot.StaffId, "Anyone");
                offered = Barbers.Selected == 0
                    ? await bookings.OnePerTimeAsync(offered)
                    : [.. offered.Where(s => s.StaffId == Barbers.Selected)];
            }

            Days = DayPicker.For(offered.Select(s => ShopTime.Day(s, tenant.Current)), Day);
            Times = [.. offered.Where(s => ShopTime.Day(s, tenant.Current) == Days.Selected)];
        }
    }
}
