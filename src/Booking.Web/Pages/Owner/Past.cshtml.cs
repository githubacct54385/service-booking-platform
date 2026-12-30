using Booking.Web.Bookings;
using Booking.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Owner;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class PastModel(
    AppointmentService service, StaffService staff, IOptions<BookingOptions> options, TimeProvider clock) : PageModel
{
    public const int PageSize = 30;

    public BookingOptions Options => options.Value;
    public List<Appointment> Appointments { get; private set; } = [];
    public bool ShowNames { get; private set; }
    public bool More { get; private set; }
    public int UnmarkedCount { get; private set; }
    public DateOnly Today => DateOnly.FromDateTime(ShopTime.Of(clock.GetUtcNow(), options.Value));

    /// <summary>"all", "unmarked" or "noshows".</summary>
    [BindProperty(SupportsGet = true)]
    public string? Filter { get; set; }

    [BindProperty(SupportsGet = true)]
    public int Show { get; set; }

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostMarkAsync(int id, bool attended)
    {
        await service.MarkAttendanceAsync(id, attended);
        return RedirectToPage(new { filter = Filter, show = Show > PageSize ? (int?)Show : null });
    }

    private async Task LoadAsync()
    {
        Show = Math.Clamp(Show, PageSize, 10_000);
        var past = service.Past();
        UnmarkedCount = await AppointmentService.Unmarked(past).CountAsync();
        var wanted = Filter switch
        {
            "unmarked" => AppointmentService.Unmarked(past),
            "noshows" => AppointmentService.NoShows(past),
            _ => past,
        };
        // One extra row shows whether there is anything older.
        var found = await wanted.OrderByDescending(a => a.Slot.StartsAt).ThenByDescending(a => a.Id)
            .Take(Show + 1).ToListAsync();
        More = found.Count > Show;
        Appointments = [.. found.Take(Show)];
        ShowNames = await staff.ShowNamesAsync();
    }
}
