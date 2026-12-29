using Booking.Web.Bookings;
using Booking.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Owner;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class IndexModel(AppointmentService service, IOptions<BookingOptions> options) : PageModel
{
    public List<Appointment> Appointments { get; private set; } = [];
    public string Describe(Appointment a) => ShopTime.Describe(a.Slot, options.Value);
    public async Task OnGetAsync() => Appointments = await service.UpcomingAsync();
}
