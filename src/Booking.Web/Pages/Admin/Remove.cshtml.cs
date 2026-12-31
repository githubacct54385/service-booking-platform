using Booking.Web.Admin;
using Booking.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Booking.Web.Pages.Admin;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class RemoveModel(AdminService admin, UserManager<Login> users) : PageModel
{
    public BusinessSummary Summary { get; private set; } = null!;
    public string? Message { get; private set; }

    public Task<IActionResult> OnGetAsync(int id) => LoadAsync(id);

    public async Task<IActionResult> OnPostAsync(int id, string? code)
    {
        if (!await users.ConfirmCodeAsync((await users.GetUserAsync(User))!, code))
        {
            Message = FreshCode.Failed;
            return await LoadAsync(id);
        }

        await admin.RemoveOwnerAsync(id, User.Identity!.Name!);
        return RedirectToPage("Business", new { id });
    }

    private async Task<IActionResult> LoadAsync(int id)
    {
        if (await admin.FindAsync(id) is not { } business)
        {
            return NotFound();
        }

        Summary = await admin.SummaryAsync(business);
        return Summary.Status is BusinessStatus.Active or BusinessStatus.Paused
            ? Page()
            : RedirectToPage("Business", new { id });
    }
}
