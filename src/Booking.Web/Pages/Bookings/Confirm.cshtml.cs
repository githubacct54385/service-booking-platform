using System.Globalization;
using Booking.Web.Bookings;
using Booking.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Bookings;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ConfirmModel(BookingService bookings, IOptions<BookingOptions> options) : PageModel
{
    public bool Confirmed { get; private set; }
    public bool CanConfirm { get; private set; }
    public string Summary { get; private set; } = "";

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
        var when = ShopTime.Of(appointment.Slot, options.Value).ToString("dddd, MMMM d, h:mm tt", CultureInfo.InvariantCulture);
        Summary = $"{appointment.Slot.Service.Name}, {when}";
    }
}
