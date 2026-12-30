using Booking.Web.Bookings;
using Booking.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Booking.Web.Pages.Owner;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class StaffModel(StaffService staff) : PageModel
{
    public IReadOnlyList<Staff> Barbers { get; private set; } = [];
    public Dictionary<int, int> Upcoming { get; private set; } = [];
    public string? Message { get; private set; }

    public Task OnGetAsync() => LoadAsync();

    public async Task OnPostAddAsync(string? name)
    {
        Message = Explain(await staff.AddAsync(name), "Barber added. Add their times under Times.");
        await LoadAsync();
    }

    public async Task OnPostRenameAsync(int id, string? name)
    {
        Message = Explain(await staff.RenameAsync(id, name), "Name saved.");
        await LoadAsync();
    }

    public async Task OnPostRemoveAsync(int id)
    {
        Message = Explain(await staff.RemoveAsync(id), "Barber removed, along with their open times.");
        await LoadAsync();
    }

    private static string Explain(StaffResult result, string done) => result switch
    {
        StaffResult.Done => done,
        StaffResult.NameTaken => "Someone already has that name.",
        StaffResult.Booked => "They still have bookings coming. Move or cancel those first.",
        StaffResult.LastOne => "You need at least one barber.",
        _ => $"Use a name of up to {Data.Staff.MaxNameLength} letters, other than “Anyone” or “Everyone”.",
    };

    private async Task LoadAsync()
    {
        Barbers = await staff.CurrentAsync();
        Upcoming = await staff.UpcomingCountsAsync();
    }
}
