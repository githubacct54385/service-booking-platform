using System.Net;
using Booking.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

public class AdminTests(Postgres postgres)
{
    private static Task<Login> OwnerOfAsync(BookingApp app, string email) =>
        app.QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == email));

    private static Task<bool> PausedAsync(BookingApp app, int id) =>
        app.QueryAsync(db => db.Businesses.Where(b => b.Id == id).Select(b => b.Paused).SingleAsync());

    [Theory]
    [InlineData("Admin")]
    [InlineData("Admin/Add")]
    [InlineData("Admin/Business/1")]
    [InlineData("Admin/Settings/1")]
    [InlineData("Admin/Remove/1")]
    public async Task Only_an_admin_with_two_factor_reaches_the_admin_pages(string url)
    {
        using var app = new BookingApp(postgres);
        var visitor = app.Browser();
        var passwordOnly = app.Browser();
        await passwordOnly.SubmitAsync("Account/SignIn", ("Email", BookingApp.AdminEmail), ("Password", app.AdminPassword));
        var owner = await app.SignedInOwnerAsync();

        foreach (var client in new[] { visitor, passwordOnly, owner.Client })
        {
            var response = await client.GetAsync(url);
            Assert.DoesNotContain("/Admin", response.RequestMessage!.RequestUri!.AbsolutePath);
        }
    }

    [Fact]
    public async Task An_admin_cannot_open_the_owner_pages()
    {
        using var app = new BookingApp(postgres);
        var admin = await app.SignedInAdminAsync();

        var response = await admin.Client.GetAsync("Owner");

        Assert.DoesNotContain("/Owner", response.RequestMessage!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task An_admin_adds_a_business_and_its_owner_joins_with_the_invite()
    {
        using var app = new BookingApp(postgres);
        var admin = await app.SignedInAdminAsync();

        var (_, invite) = await admin.AddBusinessAsync("Harbor Barbers", "New.Owner@example.com");
        Assert.Contains("Invite sent", await admin.Client.GetStringAsync("Admin"));
        var owner = await app.AcceptInviteAsync(invite, "new.owner@example.com");

        var page = await owner.Client.GetStringAsync("Owner");
        Assert.Contains("https://localhost/b/harbor-barbers", page);
        Assert.Contains("Harbor Barbers", await app.Browser().GetStringAsync("b/harbor-barbers"));
        // Once only, and the token itself was never stored.
        Assert.Contains("no longer works", await app.Browser().GetStringAsync(invite));
        var token = invite[(invite.LastIndexOf('/') + 1)..];
        Assert.False(await app.QueryAsync(db => db.Invites.AnyAsync(i => i.TokenHash == token)));
    }

    [Fact]
    public async Task An_invite_expires_and_a_newer_one_replaces_it()
    {
        using var app = new BookingApp(postgres);
        var admin = await app.SignedInAdminAsync();
        var (id, first) = await admin.AddBusinessAsync("Harbor Barbers", "new.owner@example.com");

        var second = AdminSupport.InviteIn(await admin.PostAsync($"Admin/Business/{id}", "Invite",
            ("email", "new.owner@example.com"), ("code", admin.Code)));
        Assert.Contains("no longer works", await app.Browser().GetStringAsync(first));
        Assert.Contains("Set up your account", await app.Browser().GetStringAsync(second));

        app.Clock.Advance(TimeSpan.FromDays(8));
        Assert.Contains("no longer works", await app.Browser().GetStringAsync(second));
    }

    [Theory]
    [InlineData("Shop", "your-shop", "x@example.com", "Another business has that booking address")]
    [InlineData("Shop", "Not A Slug!", "x@example.com", "booking address is")]
    [InlineData("Shop", "shop-two", BookingApp.OwnerEmail, "already used")]
    [InlineData("Shop", "shop-two", BookingApp.AdminEmail, "already used")]
    public async Task A_business_that_would_clash_is_not_added(string name, string slug, string email, string message)
    {
        using var app = new BookingApp(postgres);
        var admin = await app.SignedInAdminAsync();

        var page = await admin.PostAsync("Admin/Add", null,
            ("Name", name), ("Slug", slug), ("TimeZone", "America/New_York"), ("Email", email));

        Assert.Contains(message, page);
        Assert.Equal(1, await app.QueryAsync(db => db.Businesses.CountAsync()));
    }

    [Fact]
    public async Task The_settings_view_shows_the_setup_and_nothing_about_customers()
    {
        using var app = new BookingApp(postgres);
        var admin = await app.SignedInAdminAsync();
        var other = await app.OtherBusinessAsync(admin);

        var page = await admin.Client.GetStringAsync($"Admin/Settings/{other.BusinessId}");

        Assert.Contains("View only", page);
        Assert.Contains("Secret shave", page);
        Assert.Contains("$99", page);
        Assert.DoesNotContain("Private Person", page);
        Assert.DoesNotContain("other.customer@example.com", page);
        Assert.DoesNotContain("<form method=\"post\" action=\"/Admin", page);
    }

    [Fact]
    public async Task Removing_an_owner_signs_them_out_at_once_and_pauses_the_business()
    {
        using var app = new BookingApp(postgres);
        var admin = await app.SignedInAdminAsync();
        var other = await app.OtherBusinessAsync(admin);

        await admin.PostAsync($"Admin/Remove/{other.BusinessId}", null, ("code", admin.Code));

        var after = await other.Owner.Client.GetAsync("Owner");
        Assert.Equal("/Account/SignIn", after.RequestMessage!.RequestUri!.AbsolutePath);
        var again = await app.Browser().SubmitAsync("Account/SignIn",
            ("Email", other.Owner.Email), ("Password", other.Owner.Password)).PageAsync();
        Assert.Contains("Sign-in failed", again);
        Assert.Contains("Not taking bookings", await app.Browser().GetStringAsync("b/other-cuts"));
        // Nothing is lost, and the customer can still cancel but not move.
        Assert.Equal(AppointmentStatus.Confirmed, (await app.AppointmentAsync(other.AppointmentId)).Status);
        var manage = await app.Browser().GetStringAsync($"b/other-cuts/Bookings/Manage/{other.Token}");
        Assert.Contains("Cancel appointment", manage);
        Assert.DoesNotContain("Move to a new time", manage);
        var record = await admin.Client.GetStringAsync($"Admin/Business/{other.BusinessId}");
        Assert.Contains("Removed the owner other.owner@example.com", record);
        Assert.Contains(BookingApp.AdminEmail, record);
    }

    [Fact]
    public async Task A_removed_owner_can_be_restored_but_their_old_session_stays_ended()
    {
        using var app = new BookingApp(postgres);
        var admin = await app.SignedInAdminAsync();
        var other = await app.OtherBusinessAsync(admin);
        await admin.PostAsync($"Admin/Remove/{other.BusinessId}", null, ("code", admin.Code));

        await admin.PostAsync($"Admin/Business/{other.BusinessId}", "Restore", ("code", admin.Code));

        Assert.False(await PausedAsync(app, other.BusinessId));
        var old = await other.Owner.Client.GetAsync("Owner");
        Assert.Equal("/Account/SignIn", old.RequestMessage!.RequestUri!.AbsolutePath);
        var client = app.Browser();
        await client.SubmitAsync("Account/SignIn", ("Email", other.Owner.Email), ("Password", other.Owner.Password));
        var page = await client.SubmitAsync("Account/TwoFactor", ("Code", Totp.Code(other.Owner.Key))).PageAsync();
        Assert.Contains("id=\"appointments\"", page);
    }

    [Fact]
    public async Task A_removed_owner_can_be_replaced()
    {
        using var app = new BookingApp(postgres);
        var admin = await app.SignedInAdminAsync();
        var other = await app.OtherBusinessAsync(admin);
        await admin.PostAsync($"Admin/Remove/{other.BusinessId}", null, ("code", admin.Code));

        var invite = AdminSupport.InviteIn(await admin.PostAsync($"Admin/Business/{other.BusinessId}", "Invite",
            ("email", "successor@example.com"), ("code", admin.Code)));
        var successor = await app.AcceptInviteAsync(invite, "successor@example.com");

        Assert.False(await PausedAsync(app, other.BusinessId));
        Assert.Contains("Private Person", await successor.Client.GetStringAsync("Owner"));
        Assert.NotNull((await OwnerOfAsync(app, other.Owner.Email)).RemovedAt);
    }

    [Fact]
    public async Task A_new_invite_for_an_owner_replaces_their_password_and_two_factor_when_used()
    {
        using var app = new BookingApp(postgres);
        var admin = await app.SignedInAdminAsync();
        var other = await app.OtherBusinessAsync(admin);
        app.Email.Sent.Clear();

        // The address in the form is ignored: the link is for the owner there is.
        var invite = AdminSupport.InviteIn(await admin.PostAsync($"Admin/Business/{other.BusinessId}", "Invite",
            ("email", "someone.else@example.com"), ("code", admin.Code)));
        Assert.Equal(other.Owner.Email, Assert.Single(app.Email.Sent).To);
        await other.Owner.Client.GetAsync("Owner");
        var fresh = await app.AcceptInviteAsync(invite, other.Owner.Email);

        var old = await other.Owner.Client.GetAsync("Owner");
        Assert.Equal("/Account/SignIn", old.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.NotEqual(other.Owner.Key, fresh.Key);
        var withOld = await app.Browser().SubmitAsync("Account/SignIn",
            ("Email", other.Owner.Email), ("Password", other.Owner.Password)).PageAsync();
        Assert.Contains("Sign-in failed", withOld);
    }

    [Fact]
    public async Task A_pause_stays_until_an_admin_lifts_it()
    {
        using var app = new BookingApp(postgres);
        var admin = await app.SignedInAdminAsync();
        var other = await app.OtherBusinessAsync(admin);
        var business = $"Admin/Business/{other.BusinessId}";
        await admin.PostAsync($"Admin/Remove/{other.BusinessId}", null, ("code", admin.Code));

        // With the owner gone there is nobody to take bookings for, so it can't be resumed.
        await admin.PostAsync(business, "Pause", ("paused", "false"));
        Assert.True(await PausedAsync(app, other.BusinessId));

        // Once there is a new owner, resetting their sign-in leaves a later pause alone.
        var first = AdminSupport.InviteIn(await admin.PostAsync(business, "Invite",
            ("email", "successor@example.com"), ("code", admin.Code)));
        await app.AcceptInviteAsync(first, "successor@example.com");
        await admin.PostAsync(business, "Pause", ("paused", "true"));
        var reset = AdminSupport.InviteIn(await admin.PostAsync(business, "Invite", ("code", admin.Code)));
        await app.AcceptInviteAsync(reset, "successor@example.com");

        Assert.True(await PausedAsync(app, other.BusinessId));
    }

    [Theory]
    [InlineData("Remove")]
    [InlineData("Invite")]
    public async Task Touching_an_owners_access_needs_a_fresh_code(string what)
    {
        using var app = new BookingApp(postgres);
        var admin = await app.SignedInAdminAsync();
        var other = await app.OtherBusinessAsync(admin);
        var invites = await app.QueryAsync(db => db.Invites.CountAsync());

        var page = what == "Remove"
            ? await admin.PostAsync($"Admin/Remove/{other.BusinessId}", null, ("code", "000000x"))
            : await admin.PostAsync($"Admin/Business/{other.BusinessId}", "Invite", ("code", "000000x"));

        Assert.Contains("That code didn't work", page);
        Assert.Null((await OwnerOfAsync(app, other.Owner.Email)).RemovedAt);
        Assert.Equal(invites, await app.QueryAsync(db => db.Invites.CountAsync()));
    }

    [Fact]
    public async Task A_paused_business_takes_no_new_bookings()
    {
        using var app = new BookingApp(postgres);
        var admin = await app.SignedInAdminAsync();
        var slot = await app.FirstSlotIdAsync();
        var customer = app.Browser();
        var form = await customer.FillAsync($"b/your-shop/Bookings/New/{slot}", ("Input.Name", "Sam"), ("Input.Email", "sam@example.com"));
        var id = await app.QueryAsync(db => db.Businesses.Select(b => b.Id).SingleAsync());

        await admin.PostAsync($"Admin/Business/{id}", "Pause", ("paused", "true"));
        await customer.PostAsync($"b/your-shop/Bookings/New/{slot}", form);

        Assert.Empty(app.Email.Sent);
        Assert.Equal(0, await app.QueryAsync(db => db.Appointments.CountAsync()));

        await admin.PostAsync($"Admin/Business/{id}", "Pause", ("paused", "false"));
        await customer.BookAsync(slot, "sam@example.com");
        Assert.Single(app.Email.Sent);
    }

    [Fact]
    public async Task The_site_root_lists_no_businesses()
    {
        using var app = new BookingApp(postgres);

        var page = await app.Browser().GetStringAsync("");

        Assert.Contains("Use your booking link", page);
        Assert.DoesNotContain("Your Shop", page);
        Assert.DoesNotContain("/b/", page);
    }
}
