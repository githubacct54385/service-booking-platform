using Booking.Web.Admin;
using Booking.Web.Bookings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Booking.Web.Pages.Admin;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AddModel(AdminService admin, IOptions<BookingOptions> options) : PageModel
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Slug { get; set; }

    [BindProperty]
    public string? TimeZone { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    public string? Message { get; private set; }
    /// <summary>Set once the business exists. Never stored, so it is shown this once.</summary>
    public string? Link { get; private set; }

    public IEnumerable<(string Id, string Name)> Zones => new (string Id, string Name)[]
    {
        ("America/Los_Angeles", "Pacific (Los Angeles)"),
        ("America/Denver", "Mountain (Denver)"),
        ("America/Phoenix", "Arizona (Phoenix)"),
        ("America/Chicago", "Central (Chicago)"),
        ("America/New_York", "Eastern (New York)"),
        ("America/Anchorage", "Alaska (Anchorage)"),
        ("Pacific/Honolulu", "Hawaii (Honolulu)"),
        (options.Value.TimeZone, options.Value.TimeZone),
    }.DistinctBy(z => z.Id);

    public void OnGet() => TimeZone = options.Value.TimeZone;

    public async Task OnPostAsync()
    {
        var (result, _, link) = await admin.CreateAsync(Name, Slug, TimeZone, Email, User.Identity!.Name!);
        Link = link;
        Message = result switch
        {
            CreateResult.Done => null,
            CreateResult.BadName => $"Give the business a name of up to {Data.Business.MaxNameLength} characters.",
            CreateResult.BadAddress => "The booking address is 2 to 40 lower case letters and digits, with single dashes between.",
            CreateResult.AddressTaken => "Another business has that booking address.",
            CreateResult.BadTimeZone => "Pick a time zone.",
            _ => "Enter an email address that isn't already used by another account.",
        };
    }
}
