using Booking.Web.Data;

namespace Booking.Web.Pages;

/// <summary>The row of names used to narrow a list of times to one person.</summary>
/// <param name="Selected">A staff id, or 0 for all of them.</param>
public record StaffPicker(IReadOnlyList<Staff> Staff, int Selected, string All)
{
    public static StaffPicker For(IReadOnlyList<Staff> staff, int? wanted, string all) =>
        new(staff, staff.Any(s => s.Id == wanted) ? wanted!.Value : 0, all);
}
