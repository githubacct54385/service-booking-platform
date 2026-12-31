using Booking.Web.Admin;
using Booking.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Booking.Web.Pages.Admin;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class BusinessModel(AdminService admin, UserManager<Login> users) : PageModel
{
    public BusinessSummary Summary { get; private set; } = null!;
    public List<AuditEntry> History { get; private set; } = [];
    public string? Message { get; private set; }
    public string? Link { get; private set; }

    public Task<IActionResult> OnGetAsync(int id) => LoadAsync(id);

    public async Task<IActionResult> OnPostInviteAsync(int id, string? code, string? email)
    {
        if (await admin.FindAsync(id) is not { } business)
        {
            return NotFound();
        }

        if (await ConfirmedAsync(code))
        {
            Link = await admin.InviteAsync(business, email, User.Identity!.Name!);
            Message = Link is null ? "Enter an email address that isn't already used by another account." : null;
        }

        return await LoadAsync(id);
    }

    public async Task<IActionResult> OnPostRestoreAsync(int id, string? code)
    {
        if (await ConfirmedAsync(code))
        {
            Message = await admin.RestoreOwnerAsync(id, User.Identity!.Name!)
                ? "Owner restored. The business is taking bookings again."
                : "There is nobody to restore.";
        }

        return await LoadAsync(id);
    }

    public async Task<IActionResult> OnPostPauseAsync(int id, bool paused)
    {
        await admin.SetPausedAsync(id, paused, User.Identity!.Name!);
        return await LoadAsync(id);
    }

    private async Task<bool> ConfirmedAsync(string? code)
    {
        var ok = await users.ConfirmCodeAsync((await users.GetUserAsync(User))!, code);
        Message = ok ? null : FreshCode.Failed;
        return ok;
    }

    private async Task<IActionResult> LoadAsync(int id)
    {
        if (await admin.FindAsync(id) is not { } business)
        {
            return NotFound();
        }

        Summary = await admin.SummaryAsync(business);
        History = await admin.HistoryAsync(id);
        return Page();
    }
}
