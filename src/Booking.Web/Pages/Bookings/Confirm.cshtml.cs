using Booking.Web.Bookings;
using Booking.Web.Data;
using Booking.Web.Payments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Bookings;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ConfirmModel(BookingService bookings, PaymentService payments, IOptions<BookingOptions> options, Tenant tenant) : PageModel
{
    public bool Confirmed { get; private set; }
    public bool CanConfirm { get; private set; }
    public Slot? Slot { get; private set; }
    public BookingOptions Options => options.Value;
    public Business Business => tenant.Current;
    public PayCard? Pay { get; private set; }

    public Task OnGetAsync(string token) => LoadAsync(token);

    public async Task OnPostAsync(string token)
    {
        await bookings.ConfirmAsync(token);
        await LoadAsync(token);
    }

    private async Task LoadAsync(string token)
    {
        var appointment = await bookings.FindByTokenAsync(token);
        if (appointment is null)
        {
            return;
        }

        Confirmed = appointment.Status == AppointmentStatus.Confirmed;
        CanConfirm = bookings.CanConfirm(appointment);
        Slot = appointment.Slot;
        Pay = await payments.CardAsync(appointment);
    }
}
