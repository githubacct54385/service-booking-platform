using Booking.Web.Bookings;
using Booking.Web.Data;
using Booking.Web.Payments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Owner;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ScheduleModel(
    ScheduleService schedule, AppointmentService appointments, StaffService staff,
    IOptions<BookingOptions> options) : PageModel
{
    public BookingOptions Options => options.Value;
    public List<Service> Services { get; private set; } = [];
    public List<Slot> Slots { get; private set; } = [];
    public IReadOnlyList<Staff> Barbers { get; private set; } = [];
    public bool ShowNames { get; private set; }
    public string? Message { get; private set; }

    /// <summary>Which screen to show: times, add or services.</summary>
    public string View { get; private set; } = "times";
    public DayPicker Days { get; private set; } = new([], null);
    public HashSet<int> Booked { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public DateOnly? Day { get; set; }

    public Task OnGetAsync(string? view) => LoadAsync(view is "add" or "services" ? view : "times");

    public async Task OnPostAddServiceAsync(string? name, int minutes, string? price)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100 || minutes is < 5 or > 480)
        {
            Message = "Give the service a name and a length from 5 to 480 minutes.";
        }
        else if (!Money.TryParsePrice(price, out var amount))
        {
            Message = Money.PriceRule;
        }
        else
        {
            await schedule.AddServiceAsync(name, minutes, amount);
            Message = "Service added.";
        }

        await LoadAsync("services");
    }

    public async Task OnPostPriceAsync(int id, string? price)
    {
        if (Money.TryParsePrice(price, out var amount))
        {
            await schedule.SetPriceAsync(id, amount);
            Message = "Price saved. Existing bookings keep their old price.";
        }
        else
        {
            Message = Money.PriceRule;
        }

        await LoadAsync("services");
    }

    public async Task OnPostRetireAsync(int id)
    {
        await schedule.RetireServiceAsync(id);
        Message = "Service retired. Existing appointments are unaffected.";
        await LoadAsync("services");
    }

    public async Task OnPostAddSlotAsync(int serviceId, int staffId, DateTime startsAt)
    {
        var added = ModelState.IsValid ? await schedule.AddSlotAsync(serviceId, staffId, startsAt) : ScheduleResult.Invalid;
        Message = Explain(added, "Time added.");
        if (added == ScheduleResult.Done)
        {
            Day = DateOnly.FromDateTime(startsAt);
        }

        await LoadAsync(added == ScheduleResult.Done ? "times" : "add");
    }

    public async Task OnPostRemoveSlotAsync(int id)
    {
        Message = Explain(await schedule.RemoveSlotAsync(id), "Time removed.");
        await LoadAsync("times");
    }

    private static string Explain(ScheduleResult result, string done) => result switch
    {
        ScheduleResult.Done => done,
        ScheduleResult.InThePast => "That time is in the past.",
        ScheduleResult.Overlaps => "That overlaps another of their times.",
        ScheduleResult.Booked => "Someone has booked that time. Move or cancel the appointment first.",
        _ => "That isn't a valid time.",
    };

    private async Task LoadAsync(string view)
    {
        View = view;
        Barbers = await staff.CurrentAsync();
        ShowNames = await staff.ShowNamesAsync();
        Services = await schedule.ServicesAsync();
        var upcoming = await schedule.UpcomingSlotsAsync();
        Days = DayPicker.For(upcoming.Select(s => ShopTime.Day(s, options.Value)), Day);
        Slots = [.. upcoming.Where(s => ShopTime.Day(s, options.Value) == Days.Selected)];
        Booked = [.. (await appointments.UpcomingAsync()).Select(a => a.SlotId)];
    }
}
