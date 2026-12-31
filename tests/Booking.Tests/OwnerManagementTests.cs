using Booking.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

public class OwnerManagementTests(Postgres postgres)
{
    private static async Task<string> PostAsync(
        HttpClient client, string url, string handler, params (string, string)[] fields)
    {
        var form = await client.FillAsync(url, fields);
        return await client.PostAsync($"{url}?handler={handler}", form).PageAsync();
    }

    private static Task<int> SlotCount(BookingApp app) =>
        app.QueryAsync(db => db.Slots.CountAsync(s => s.RemovedAt == null));

    private static async Task<string> OnlyStaffAsync(BookingApp app) =>
        $"{await app.QueryAsync(db => db.Staff.Select(s => s.Id).SingleAsync())}";

    /// <summary>A shop time far enough ahead that no sample data is there.</summary>
    private static string Free(string time) => $"{DateTime.UtcNow.AddDays(60):yyyy-MM-dd}T{time}";

    [Fact]
    public async Task Owner_adds_a_service_and_a_time_that_customers_can_book()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();

        await PostAsync(owner.Client, "Owner/Schedule", "AddService", ("name", "Hot towel shave"), ("minutes", "45"));
        var service = await app.QueryAsync(db => db.Services.Where(s => s.Name == "Hot towel shave").Select(s => s.Id).SingleAsync());
        var page = await PostAsync(owner.Client, "Owner/Schedule", "AddSlot", ("serviceId", $"{service}"), ("staffId", await OnlyStaffAsync(app)), ("startsAt", Free("10:00")));

        Assert.Contains("Time added.", page);
        Assert.Contains("Hot towel shave", await app.Browser().GetStringAsync(BookingApp.Home));
        Assert.Contains("Hot towel shave", await owner.Client.GetStringAsync("Owner/Schedule?view=services"));
    }

    [Fact]
    public async Task Overlapping_times_are_refused()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var service = await app.QueryAsync(db => db.Services.Select(s => s.Id).FirstAsync());
        await PostAsync(owner.Client, "Owner/Schedule", "AddSlot", ("serviceId", $"{service}"), ("staffId", await OnlyStaffAsync(app)), ("startsAt", Free("10:00")));
        var before = await SlotCount(app);

        var page = await PostAsync(owner.Client, "Owner/Schedule", "AddSlot", ("serviceId", $"{service}"), ("staffId", await OnlyStaffAsync(app)), ("startsAt", Free("10:15")));

        Assert.Contains("overlaps", page);
        Assert.Equal(before, await SlotCount(app));
    }

    [Fact]
    public async Task A_booked_time_cannot_be_removed_but_an_open_one_can()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (booked, _, id) = await app.BookedAsync();
        var open = await app.OtherSlotAsync(booked);

        var refused = await PostAsync(owner.Client, "Owner/Schedule", "RemoveSlot", ("id", $"{booked}"));
        var removed = await PostAsync(owner.Client, "Owner/Schedule", "RemoveSlot", ("id", $"{open}"));

        Assert.Contains("Someone has booked", refused);
        Assert.Contains("Time removed.", removed);
        Assert.DoesNotContain(BookingApp.Offer(open), await app.HomeForAsync(open));
        Assert.Equal(AppointmentStatus.Confirmed, (await app.AppointmentAsync(id)).Status);
        Assert.Contains("no longer available", await app.Browser().GetStringAsync($"b/your-shop/Bookings/New/{open}"));
    }

    [Fact]
    public async Task Owner_cancels_an_appointment_and_the_customer_is_told()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (_, _, id) = await app.BookedAsync();

        var page = await PostAsync(owner.Client, $"Owner/Appointment/{id}", "Cancel");

        Assert.Contains("The customer has been emailed", page);
        Assert.Contains("Owner, Cancelled", page);
        Assert.Equal("Your appointment is cancelled", app.Email.Sent.Last().Subject);
        Assert.Equal(AppointmentStatus.Cancelled, (await app.AppointmentAsync(id)).Status);
    }

    [Fact]
    public async Task Owner_moves_an_appointment_and_the_customer_gets_a_new_link()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (slot, oldToken, id) = await app.BookedAsync();
        var target = await app.OtherSlotAsync(slot);

        await PostAsync(owner.Client, $"Owner/Appointment/{id}", "Move", ("slotId", $"{target}"));

        Assert.Equal(target, (await app.AppointmentAsync(id)).SlotId);
        Assert.StartsWith("Owner: Moved from", (await app.HistoryAsync(id)).Last());
        var mail = app.Email.Sent.Last();
        Assert.Equal("Your appointment has moved", mail.Subject);
        Assert.Contains("Your appointment", await app.Browser().GetStringAsync($"b/your-shop/Bookings/Manage/{mail.Token}"));
        Assert.Contains("no longer works", await app.Browser().GetStringAsync($"b/your-shop/Bookings/Manage/{oldToken}"));
    }

    [Fact]
    public async Task Owner_is_warned_when_the_customer_could_not_be_emailed()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (_, _, id) = await app.BookedAsync();
        app.Email.Fail = true;

        var page = await PostAsync(owner.Client, $"Owner/Appointment/{id}", "Cancel");

        Assert.Contains("The email failed", page);
        Assert.Equal(AppointmentStatus.Cancelled, (await app.AppointmentAsync(id)).Status);
    }

    [Fact]
    public async Task A_visitor_cannot_post_owner_actions()
    {
        using var app = new BookingApp(postgres);
        var (_, _, id) = await app.BookedAsync();
        var visitor = app.Browser();
        var form = await visitor.FillAsync("Account/SignIn");

        var response = await visitor.PostAsync($"Owner/Appointment/{id}?handler=Cancel", form);

        Assert.Equal("/Account/SignIn", response.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Equal(AppointmentStatus.Confirmed, (await app.AppointmentAsync(id)).Status);
    }

    [Theory]
    [InlineData("RemoveSlot")]
    [InlineData("Retire")]
    public async Task A_form_opened_before_a_time_was_withdrawn_cannot_book_it(string handler)
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var slot = await app.FirstSlotIdAsync();
        var service = await app.QueryAsync(db => db.Slots.Where(s => s.Id == slot).Select(s => s.ServiceId).SingleAsync());
        var customer = app.Browser();
        var form = await customer.FillAsync($"b/your-shop/Bookings/New/{slot}", ("Input.Name", "Sam"), ("Input.Email", "sam@example.com"));
        await PostAsync(owner.Client, "Owner/Schedule", handler, ("id", $"{(handler == "Retire" ? service : slot)}"));

        var page = await customer.PostAsync($"b/your-shop/Bookings/New/{slot}", form).PageAsync();

        Assert.Contains("no longer available", page);
        Assert.Empty(app.Email.Sent);
    }
}
