using Booking.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

public class StaffTests(Postgres postgres)
{
    private static async Task<string> PostAsync(
        HttpClient client, string url, string handler, params (string, string)[] fields)
    {
        var form = await client.FillAsync(url, fields);
        return await client.PostAsync($"{url}{(url.Contains('?') ? '&' : '?')}handler={handler}", form).PageAsync();
    }

    private static Task<int> StaffIdAsync(BookingApp app, string name) =>
        app.QueryAsync(db => db.Staff.Where(s => s.Name == name && !s.Removed).Select(s => s.Id).SingleAsync());

    /// <summary>Adds a second barber and returns both ids.</summary>
    private static async Task<(int First, int Second)> TeamAsync(BookingApp app, Owner owner)
    {
        var first = await StaffIdAsync(app, "Barber");
        await PostAsync(owner.Client, "Owner/Staff", "Add", ("name", "Marcus"));
        return (first, await StaffIdAsync(app, "Marcus"));
    }

    /// <summary>Gives the second barber a time matching one the first already has.</summary>
    private static async Task<int> TwinSlotAsync(BookingApp app, Owner owner, int slotId, int staffId)
    {
        var slot = await app.QueryAsync(db => db.Slots.SingleAsync(s => s.Id == slotId));
        var local = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(slot.StartsAt, "America/Los_Angeles");
        var page = await PostAsync(owner.Client, "Owner/Schedule", "AddSlot",
            ("serviceId", $"{slot.ServiceId}"), ("staffId", $"{staffId}"), ("startsAt", $"{local:yyyy-MM-ddTHH:mm}"));
        Assert.Contains("Time added.", page);
        return await app.QueryAsync(db => db.Slots.Where(s => s.StaffId == staffId).Select(s => s.Id).OrderBy(i => i).LastAsync());
    }

    private static Task<string> HomeAsync(BookingApp app, int slotId, int barber) => app.QueryAsync(async db =>
    {
        var slot = await db.Slots.SingleAsync(s => s.Id == slotId);
        var day = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(slot.StartsAt, "America/Los_Angeles");
        return await app.Browser().GetStringAsync($"b/your-shop?service={slot.ServiceId}&day={day:yyyy-MM-dd}&barber={barber}");
    });

    [Fact]
    public async Task With_one_barber_there_is_nothing_to_choose()
    {
        using var app = new BookingApp(postgres);

        Assert.DoesNotContain("Choose a barber", await app.Browser().GetStringAsync(BookingApp.Home));
    }

    [Fact]
    public async Task Two_barbers_can_be_booked_at_the_same_time()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (first, second) = await TeamAsync(app, owner);
        var (slot, _, _) = await app.BookedAsync();

        var twin = await TwinSlotAsync(app, owner, slot, second);

        Assert.DoesNotContain(BookingApp.Offer(slot), await HomeAsync(app, slot, first));
        Assert.Contains(BookingApp.Offer(twin), await HomeAsync(app, slot, second));
        await app.Browser().BookAsync(twin, "lee@example.com");
        await app.Browser().SubmitAsync($"b/your-shop/Bookings/Confirm/{app.Email.Sent.Last().Token}");
        Assert.Contains("with Marcus", app.Email.Sent.Last().Body);
    }

    [Fact]
    public async Task Anyone_offers_each_time_once()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (_, second) = await TeamAsync(app, owner);
        var slot = await app.FirstSlotIdAsync();
        var twin = await TwinSlotAsync(app, owner, slot, second);

        var page = await HomeAsync(app, slot, 0);

        Assert.Single(new[] { slot, twin }, id => page.Contains(BookingApp.Offer(id)));
    }

    [Fact]
    public async Task A_barber_with_bookings_coming_cannot_be_removed()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (first, _) = await TeamAsync(app, owner);
        var (_, _, id) = await app.BookedAsync();

        var page = await PostAsync(owner.Client, "Owner/Staff", "Remove", ("id", $"{first}"));

        Assert.Contains("still have bookings", page);
        Assert.False(await app.QueryAsync(db => db.Staff.Where(s => s.Id == first).Select(s => s.Removed).SingleAsync()));
        Assert.Equal(AppointmentStatus.Confirmed, (await app.AppointmentAsync(id)).Status);
    }

    [Fact]
    public async Task Removing_a_barber_withdraws_their_times_even_from_an_open_form()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (_, second) = await TeamAsync(app, owner);
        var twin = await TwinSlotAsync(app, owner, await app.FirstSlotIdAsync(), second);
        var customer = app.Browser();
        var form = await customer.FillAsync($"b/your-shop/Bookings/New/{twin}", ("Input.Name", "Sam"), ("Input.Email", "sam@example.com"));

        var removed = await PostAsync(owner.Client, "Owner/Staff", "Remove", ("id", $"{second}"));
        var page = await customer.PostAsync($"b/your-shop/Bookings/New/{twin}", form).PageAsync();

        Assert.Contains("Barber removed", removed);
        Assert.Contains("no longer available", page);
        Assert.Empty(app.Email.Sent);
    }

    [Fact]
    public async Task The_last_barber_cannot_be_removed()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var only = await StaffIdAsync(app, "Barber");
        await PostAsync(owner.Client, "Owner/Staff", "Add", ("name", "Marcus"));
        var other = await StaffIdAsync(app, "Marcus");
        var form = await owner.Client.FillAsync("Owner/Staff", ("id", $"{only}"));
        await PostAsync(owner.Client, "Owner/Staff", "Remove", ("id", $"{other}"));

        // Sample times have no bookings, so only the "last one" rule stands in the way.
        var page = await owner.Client.PostAsync("Owner/Staff?handler=Remove", form).PageAsync();

        Assert.Contains("at least one barber", page);
    }

    [Theory]
    [InlineData("")]
    [InlineData("anyone")]
    [InlineData("Barber")]
    [InlineData("A name that is much too long to fit on any button at all")]
    public async Task Unusable_names_are_refused(string name)
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();

        await PostAsync(owner.Client, "Owner/Staff", "Add", ("name", name));

        Assert.Equal(1, await app.QueryAsync(db => db.Staff.CountAsync()));
    }

    [Fact]
    public async Task A_customer_can_move_to_another_barber()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (_, second) = await TeamAsync(app, owner);
        var (slot, token, id) = await app.BookedAsync();
        var twin = await TwinSlotAsync(app, owner, slot, second);

        await PostAsync(app.Browser(), $"b/your-shop/Bookings/Manage/{token}", "Move", ("slotId", $"{twin}"));

        Assert.Equal(twin, (await app.AppointmentAsync(id)).SlotId);
        Assert.EndsWith("now with Marcus", (await app.HistoryAsync(id)).Last());
    }

    [Fact]
    public async Task A_visitor_cannot_see_or_change_staff()
    {
        using var app = new BookingApp(postgres);
        var visitor = app.Browser();
        var form = await visitor.FillAsync("Account/SignIn", ("name", "Mallory"));

        var response = await visitor.PostAsync("Owner/Staff?handler=Add", form);

        Assert.Equal("/Account/SignIn", response.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Equal(1, await app.QueryAsync(db => db.Staff.CountAsync()));
    }
}
