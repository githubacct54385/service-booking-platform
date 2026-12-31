using Booking.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

public class PaymentTests(Postgres postgres)
{
    private const string Username = "sample-barber";

    private static async Task<string> PostAsync(
        HttpClient client, string url, string handler, params (string, string)[] fields)
    {
        var form = await client.FillAsync(url, fields);
        var separator = url.Contains('?') ? '&' : '?';
        return await client.PostAsync($"{url}{separator}handler={handler}", form).PageAsync();
    }

    private static Task<string> SaveAsync(Owner owner, string username = Username, string? code = null) =>
        PostAsync(owner.Client, "Owner/Payments", "Save", ("username", username), ("code", code ?? Totp.Code(owner.Key)));

    private static Task<string> ManagePageAsync(BookingApp app, string token) =>
        Task.FromResult(app.Browser().GetAsync($"b/your-shop/Bookings/Manage/{token}")).Unwrap().PageAsync();

    private static Task<string?> SavedAsync(BookingApp app) =>
        app.QueryAsync(db => db.ShopSettings.Select(s => s.VenmoUsername).SingleOrDefaultAsync());

    [Fact]
    public async Task No_pay_button_until_the_owner_adds_a_username()
    {
        using var app = new BookingApp(postgres);
        var (_, token, _) = await app.BookedAsync();

        Assert.DoesNotContain("venmo.com", await ManagePageAsync(app, token));
    }

    [Fact]
    public async Task The_pay_link_carries_the_amount_and_code_and_nothing_about_the_customer()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        await SaveAsync(owner);
        var (_, token, id) = await app.BookedAsync(email: "private.person@example.com");
        var appointment = await app.AppointmentAsync(id);

        var page = await ManagePageAsync(app, token);

        Assert.Contains(
            $"href=\"https://venmo.com/u/{Username}?txn=pay&amount={appointment.Price:0.##}&note={appointment.PaymentCode}\"",
            page);
    }

    [Fact]
    public async Task Changing_the_username_needs_a_fresh_code_and_emails_the_owner()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();

        var refused = await SaveAsync(owner, "someone-else", "000000x");
        Assert.Contains("didn't work", refused);
        Assert.Null(await SavedAsync(app));
        Assert.Empty(app.Email.Sent);

        await SaveAsync(owner);
        Assert.Equal(Username, await SavedAsync(app));
        var mail = Assert.Single(app.Email.Sent);
        Assert.Equal(BookingApp.OwnerEmail, mail.To);
        Assert.Contains($"@{Username}", mail.Body);
    }

    [Fact]
    public async Task Guessing_the_code_locks_the_setting()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        for (var i = 0; i < 5; i++)
        {
            await SaveAsync(owner, code: "000000x");
        }

        await SaveAsync(owner);

        Assert.Null(await SavedAsync(app));
    }

    [Theory]
    [InlineData("a b c d e")]
    [InlineData("abcd")]
    [InlineData("name?txn=charge")]
    [InlineData("https://evil.example")]
    public async Task A_username_that_could_change_the_link_is_refused(string username)
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();

        await SaveAsync(owner, username);

        Assert.Null(await SavedAsync(app));
    }

    [Fact]
    public async Task Only_a_signed_in_owner_can_mark_a_booking_paid()
    {
        using var app = new BookingApp(postgres);
        var (_, _, id) = await app.BookedAsync();
        var visitor = app.Browser();
        var form = await visitor.FillAsync(BookingApp.Home);

        await visitor.PostAsync($"Owner/Appointment/{id}?handler=Paid", form);

        Assert.Null((await app.AppointmentAsync(id)).PaidAt);
    }

    [Fact]
    public async Task Paid_then_cancelled_stays_listed_until_the_refund_is_recorded()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        await SaveAsync(owner);
        var (_, token, id) = await app.BookedAsync();
        var url = $"Owner/Appointment/{id}";

        await PostAsync(owner.Client, url, "Paid");
        await PostAsync(owner.Client, url, "Paid");
        await PostAsync(owner.Client, url, "Cancel");

        Assert.Contains("send your refund", app.Email.Sent.Last().Body);
        Assert.Contains("Refunds due", await owner.Client.GetStringAsync("Owner"));
        Assert.Contains("will send your refund", await ManagePageAsync(app, token));

        await PostAsync(owner.Client, url, "Refunded");

        Assert.DoesNotContain("Refunds due", await owner.Client.GetStringAsync("Owner"));
        var history = await app.HistoryAsync(id);
        Assert.Single(history, h => h.StartsWith("Owner: Marked paid"));
        Assert.Contains("Owner: Marked refunded", history);
    }

    [Fact]
    public async Task A_new_price_does_not_change_existing_bookings()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (slot, _, id) = await app.BookedAsync();
        var service = await app.QueryAsync(db => db.Slots.Where(s => s.Id == slot).Select(s => s.ServiceId).SingleAsync());
        var before = (await app.AppointmentAsync(id)).Price;

        await PostAsync(owner.Client, "Owner/Schedule?view=services", "Price", ("id", $"{service}"), ("price", "42.50"));

        Assert.Equal(42.50m, await app.QueryAsync(db => db.Services.Where(s => s.Id == service).Select(s => s.Price).SingleAsync()));
        Assert.Equal(before, (await app.AppointmentAsync(id)).Price);
    }
}
