using Booking.Web.Admin;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Booking.Web.Pages.Admin;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class IndexModel(AdminService admin) : PageModel
{
    public List<BusinessSummary> Businesses { get; private set; } = [];

    public async Task OnGetAsync() => Businesses = await admin.ListAsync();
}
