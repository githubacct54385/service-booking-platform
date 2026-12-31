using Booking.Web.Admin;
using Booking.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Booking.Web.Pages.Admin;

/// <summary>Only shows. There is nothing here to post to.</summary>
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class SettingsModel(AdminService admin) : PageModel
{
    public Business Business { get; private set; } = null!;
    public SetupView View { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (await admin.FindAsync(id) is not { } business)
        {
            return NotFound();
        }

        Business = business;
        View = await admin.SetupAsync(business);
        return Page();
    }
}
