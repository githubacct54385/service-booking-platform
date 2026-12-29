using Booking.Web.Bookings;
using Booking.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Owner;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ScheduleModel(ScheduleService schedule, IOptions<BookingOptions> options) : PageModel
{
    public BookingOptions Options => options.Value;
    public List<Service> Services { get; private set; } = [];
    public List<Slot> Slots { get; private set; } = [];
    public string? Message { get; private set; }

    public Task OnGetAsync() => LoadAsync();

    public async Task OnPostAddServiceAsync(string? name, int minutes)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100 || minutes is < 5 or > 480)
        {
            Message = "Give the service a name and a length from 5 to 480 minutes.";
        }
        else
        {
            await schedule.AddServiceAsync(name, minutes);
            Message = "Service added.";
        }

        await LoadAsync();
    }

    public async Task OnPostRetireAsync(int id)
    {
        await schedule.RetireServiceAsync(id);
        Message = "Service retired. Existing appointments are unaffected.";
        await LoadAsync();
    }

    public async Task OnPostAddSlotAsync(int serviceId, DateTime startsAt)
    {
        Message = Explain(
            ModelState.IsValid ? await schedule.AddSlotAsync(serviceId, startsAt) : ScheduleResult.Invalid,
            "Time added.");
        await LoadAsync();
    }

    public async Task OnPostRemoveSlotAsync(int id)
    {
        Message = Explain(await schedule.RemoveSlotAsync(id), "Time removed.");
        await LoadAsync();
    }

    private static string Explain(ScheduleResult result, string done) => result switch
    {
        ScheduleResult.Done => done,
        ScheduleResult.InThePast => "That time is in the past.",
        ScheduleResult.Overlaps => "That overlaps another time.",
        ScheduleResult.Booked => "Someone has booked that time. Move or cancel the appointment first.",
        _ => "That isn't a valid time.",
    };

    private async Task LoadAsync()
    {
        Services = await schedule.ServicesAsync();
        Slots = await schedule.UpcomingSlotsAsync();
    }
}
