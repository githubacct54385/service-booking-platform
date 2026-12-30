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
    IOptions<BookingOptions> options) : PageModel
{
    public record Row(Slot Slot, Appointment? Appointment);

    public BookingOptions Options => options.Value;
    public DayPicker Days { get; private set; } = new([], null);
    public List<Row> Rows { get; private set; } = [];
    public List<Appointment> RefundsDue { get; private set; } = [];

    public async Task OnGetAsync(DateOnly? day)
    {
        RefundsDue = await payments.RefundsDueAsync();
        var appointments = await service.UpcomingAsync();
        var bySlot = appointments.ToDictionary(a => a.SlotId);
        var rows = (await schedule.UpcomingSlotsAsync())
            .Select(slot => new Row(slot, bySlot.GetValueOrDefault(slot.Id)))
            .ToList();

        DateOnly DayOf(Slot slot) => ShopTime.Day(slot, options.Value);
        var booked = appointments.Select(a => DayOf(a.Slot)).ToHashSet();
        // Opens on the first day that has someone coming, so a booking is never a tap away unseen.
        Days = DayPicker.For(rows.Select(r => DayOf(r.Slot)), day, booked.Count > 0 ? booked.Min() : null) with
        {
            Marked = booked,
        };
        Rows = [.. rows.Where(r => DayOf(r.Slot) == Days.Selected)];
    }
}
