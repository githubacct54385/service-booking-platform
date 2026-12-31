using Booking.Web.Bookings;
using Booking.Web.Data;
using Booking.Web.Payments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Owner;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class IndexModel(
    AppointmentService service, ScheduleService schedule, PaymentService payments,
    StaffService staff,
    Tenant tenant, IOptions<BookingOptions> options) : PageModel
{
    public record Row(Slot Slot, Appointment? Appointment);

    public Business Business => tenant.Current;
    public string BookingLink => tenant.Current.Link(options.Value, "").ToString();
    public DayPicker Days { get; private set; } = new([], null);
    public List<Row> Rows { get; private set; } = [];
    public List<Appointment> RefundsDue { get; private set; } = [];
    public StaffPicker? Barbers { get; private set; }
    public bool ShowNames { get; private set; }
    public ILookup<string, DateTimeOffset> NoShows { get; private set; } = Array.Empty<string>().ToLookup(e => e, _ => default(DateTimeOffset));

    public async Task OnGetAsync(DateOnly? day, int? barber)
    {
        RefundsDue = await payments.RefundsDueAsync();
        var appointments = await service.UpcomingAsync();
        var bySlot = appointments.ToDictionary(a => a.SlotId);
        var rows = (await schedule.UpcomingSlotsAsync())
            .Select(slot => new Row(slot, bySlot.GetValueOrDefault(slot.Id)))
            .ToList();
        ShowNames = await staff.ShowNamesAsync();
        NoShows = await service.NoShowTimesAsync(appointments.Select(a => a.CustomerEmail));
        if (await staff.HasTeamAsync())
        {
            Barbers = StaffPicker.For(await staff.CurrentAsync(), barber, "Everyone");
            if (Barbers.Selected != 0)
            {
                rows = [.. rows.Where(r => r.Slot.StaffId == Barbers.Selected)];
                appointments = [.. appointments.Where(a => a.Slot.StaffId == Barbers.Selected)];
            }
        }

        DateOnly DayOf(Slot slot) => ShopTime.Day(slot, tenant.Current);
        var booked = appointments.Select(a => DayOf(a.Slot)).ToHashSet();
        // Opens on the first day that has someone coming, so a booking is never a tap away unseen.
        Days = DayPicker.For(rows.Select(r => DayOf(r.Slot)), day, booked.Count > 0 ? booked.Min() : null) with
        {
            Marked = booked,
        };
        Rows = [.. rows.Where(r => DayOf(r.Slot) == Days.Selected)];
    }
}
