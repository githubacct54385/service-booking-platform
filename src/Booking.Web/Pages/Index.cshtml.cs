using Booking.Web.Bookings;
using Booking.Web.Data;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages;

public class IndexModel(BookingService bookings, IOptions<BookingOptions> options) : PageModel
{
    public List<Slot> Slots { get; private set; } = [];

    public DateTime Local(Slot slot) => ShopTime.Of(slot, options.Value);

    public async Task OnGetAsync() => Slots = await bookings.OpenSlotsAsync();
}
