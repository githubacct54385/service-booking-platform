using Booking.Web.Bookings;
using Booking.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages;

public class IndexModel(BookingService bookings, IOptions<BookingOptions> options) : PageModel
{
    public record ServiceChoice(Service Service, DateTime Next);

    public List<ServiceChoice> Services { get; private set; } = [];
    public Service? Selected { get; private set; }
    public DayPicker? Days { get; private set; }
    public List<Slot> Times { get; private set; } = [];
    public BookingOptions Options => options.Value;

    /// <param name="slot">The time picked in the form, which is sent on to the details page.</param>
    public async Task<IActionResult> OnGetAsync(int? service, DateOnly? day, int? slot)
    {
        if (slot is not null)
        {
            return RedirectToPage("/Bookings/New", new { slotId = slot });
        }

        var open = await bookings.OpenSlotsAsync();
        Services = [.. open.GroupBy(s => s.ServiceId)
            .Select(g => new ServiceChoice(g.First().Service, ShopTime.Of(g.First(), options.Value)))
            .OrderBy(c => c.Service.Id)];
        Selected = (Services.FirstOrDefault(c => c.Service.Id == service) ?? Services.FirstOrDefault())?.Service;
        var mine = open.Where(s => s.ServiceId == Selected?.Id).ToList();
        Days = DayPicker.For(mine.Select(s => ShopTime.Day(s, options.Value)), day);
        Times = [.. mine.Where(s => ShopTime.Day(s, options.Value) == Days.Selected)];
        return Page();
    }
}
