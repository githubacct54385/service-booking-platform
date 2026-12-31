using System.Net;
using System.Text.RegularExpressions;

namespace Booking.Tests;

public record Admin(BookingApp App, HttpClient Client, string Key)
{
    /// <summary>Posts to an admin page's handler the way its form would.</summary>
    public async Task<string> PostAsync(string url, string? handler, params (string, string)[] fields)
    {
        var form = await Client.FillAsync(url, fields);
        return await Client.PostAsync(handler is null ? url : $"{url}?handler={handler}", form).PageAsync();
    }

    public string Code => Totp.Code(Key);

    /// <summary>Adds a business and returns its id and the invite link shown to the admin.</summary>
    public async Task<(int Id, string Invite)> AddBusinessAsync(string name, string ownerEmail)
    {
        var page = await PostAsync("Admin/Add", null,
            ("Name", name), ("Slug", ""), ("TimeZone", "America/New_York"), ("Email", ownerEmail));
        var id = await App.QueryAsync(db => Task.FromResult(db.Businesses.Single(b => b.Name == name).Id));
        return (id, AdminSupport.InviteIn(page));
    }
}

/// <summary>An owner who came in through an invite.</summary>
public record InvitedOwner(HttpClient Client, string Email, string Password, string Key);

public static class AdminSupport
{
    public static string InviteIn(string page)
    {
        var link = Regex.Match(page, "<code id=\"invite\">([^<]+)</code>").Groups[1].Value;
        Assert.StartsWith("https://localhost/invite/", link);
        return link;
    }

    /// <summary>The admin named in settings, signed in with two-factor.</summary>
    public static async Task<Admin> SignedInAdminAsync(this BookingApp app)
    {
        var client = app.Browser();
        await client.SubmitAsync("Account/SignIn", ("Email", BookingApp.AdminEmail), ("Password", app.AdminPassword));
        var setup = await client.GetStringAsync("Account/Setup");
        var key = Regex.Match(setup, "<code id=\"key\">([A-Z2-7]+)</code>").Groups[1].Value;
        await client.SubmitAsync("Account/Setup", ("Code", Totp.Code(key)));
        return new Admin(app, client, key);
    }

    public static async Task<InvitedOwner> AcceptInviteAsync(this BookingApp app, string link, string email)
    {
        var client = app.Browser();
        var password = $"Bb2!{Guid.NewGuid():N}";
        var setup = await client.SubmitAsync(link, ("Password", password), ("Again", password)).PageAsync();
        var key = Regex.Match(setup, "<code id=\"key\">([A-Z2-7]+)</code>").Groups[1].Value;
        Assert.NotEmpty(key);
        var done = await client.SubmitAsync("Account/Setup", ("Code", Totp.Code(key))).PageAsync();
        Assert.Contains("Save your recovery codes", done);
        return new InvitedOwner(client, email, password, key);
    }

    /// <summary>A second business with an owner, a service and a booked, confirmed appointment.</summary>
    public static async Task<(int BusinessId, InvitedOwner Owner, int SlotId, int AppointmentId, string Token)> OtherBusinessAsync(
        this BookingApp app, Admin admin, string customer = "other.customer@example.com")
    {
        var (business, invite) = await admin.AddBusinessAsync("Other Cuts", "other.owner@example.com");
        var owner = await app.AcceptInviteAsync(invite, "other.owner@example.com");
        async Task PostAsync(string url, string handler, params (string, string)[] fields)
        {
            var form = await owner.Client.FillAsync(url, fields);
            (await owner.Client.PostAsync($"{url}?handler={handler}", form)).EnsureSuccessStatusCode();
        }

        await PostAsync("Owner/Schedule", "AddService", ("name", "Secret shave"), ("minutes", "30"), ("price", "99"));
        var service = await app.QueryAsync(db => Task.FromResult(db.Services.Single(s => s.BusinessId == business).Id));
        var staff = await app.QueryAsync(db => Task.FromResult(db.Staff.Single(s => s.BusinessId == business).Id));
        await PostAsync("Owner/Schedule", "AddSlot", ("serviceId", $"{service}"), ("staffId", $"{staff}"),
            ("startsAt", $"{app.Clock.GetUtcNow().AddDays(5):yyyy-MM-dd}T10:00"));
        var slot = await app.QueryAsync(db => Task.FromResult(db.Slots.Single(s => s.BusinessId == business).Id));
        var visitor = app.Browser();
        await visitor.SubmitAsync($"b/other-cuts/Bookings/New/{slot}", ("Input.Name", "Private Person"), ("Input.Email", customer));
        var mail = app.Email.Sent.Last();
        await visitor.SubmitAsync(mail.Link);
        var appointment = await app.QueryAsync(db => Task.FromResult(db.Appointments.Single(a => a.BusinessId == business).Id));
        return (business, owner, slot, appointment, mail.Token);
    }
}
