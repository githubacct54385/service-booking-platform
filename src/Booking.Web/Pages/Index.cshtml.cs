using Booking.Web.Bookings;
using Booking.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages;

public class IndexModel(BookingService bookings, StaffService staff, IOptions<BookingOptions> options) : PageModel
{
    public record ServiceChoice(Service Service, DateTime Next);

    public List<ServiceChoice> Services { get; private set; } = [];
    public Service? Selected { get; private set; }
    public DayPicker? Days { get; private set; }
    public List<Slot> Times { get; private set; } = [];
    /// <summary>Null when there is only one person, so nothing to choose.</summary>
    public StaffPicker? Barbers { get; private set; }
    public BookingOptions Options => options.Value;

    /// <param name="slot">The time picked in the form, which is sent on to the details page.</param>
    /// <param name="any">Set when the customer didn't choose who.</param>
    public async Task<IActionResult> OnGetAsync(int? service, int? barber, DateOnly? day, int? slot, bool any)
    {
        if (slot is not null)
        {
            return RedirectToPage("/Bookings/New", new { slotId = slot, any = any ? "true" : null });
        }

        var open = await bookings.OpenSlotsAsync();
        Services = [.. open.GroupBy(s => s.ServiceId)
            .Select(g => new ServiceChoice(g.First().Service, ShopTime.Of(g.First(), options.Value)))
            .OrderBy(c => c.Service.Id)];
        Selected = (Services.FirstOrDefault(c => c.Service.Id == service) ?? Services.FirstOrDefault())?.Service;
        var mine = open.Where(s => s.ServiceId == Selected?.Id).ToList();
        if (await staff.HasTeamAsync())
        {
            Barbers = StaffPicker.For(await staff.CurrentAsync(), barber, "Anyone");
            mine = Barbers.Selected == 0
                ? await bookings.OnePerTimeAsync(mine)
                : [.. mine.Where(s => s.StaffId == Barbers.Selected)];
        }

        Days = DayPicker.For(mine.Select(s => ShopTime.Day(s, options.Value)), day);
        Times = [.. mine.Where(s => ShopTime.Day(s, options.Value) == Days.Selected)];
        return Page();
    }
}
