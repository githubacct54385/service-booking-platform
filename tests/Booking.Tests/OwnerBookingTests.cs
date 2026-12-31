using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Booking.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

public class OwnerBookingTests(Postgres postgres)
{
    private const string Url = "Owner/Book";

    private static DateTime Local(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTimeBySystemTimeZoneId(at, "America/Los_Angeles").DateTime;

    private static Task<Slot> SlotAsync(BookingApp app, int id) =>
        app.QueryAsync(db => db.Slots.AsNoTracking().SingleAsync(s => s.Id == id));

    /// <summary>An open sample time a few days out. Sample times are half an hour, on the hour.</summary>
    private static Task<Slot> OpenSlotAsync(BookingApp app) => app.QueryAsync(db => db.Slots.AsNoTracking()
        .Where(s => s.StartsAt > app.Clock.GetUtcNow().AddDays(3)).OrderBy(s => s.StartsAt).FirstAsync());

    /// <summary>The form as it shows for this service, person and day.</summary>
    private static string FormFor(Slot slot) =>
        $"{Url}?service={slot.ServiceId}&barber={slot.StaffId}&day={Local(slot.StartsAt):yyyy-MM-dd}";

    private static Task<FormUrlEncodedContent> FillAsync(
        Owner owner, Slot slot, string time, string email = "jordan@example.com", string name = "Jordan Lee",
        string startsAt = "") =>
        owner.Client.FillAsync(FormFor(slot),
            ("Input.Time", time), ("Input.Email", email), ("Input.Name", name), ("Input.StartsAt", startsAt));

    private static async Task<string> BookAsync(
        Owner owner, Slot slot, string time, string email = "jordan@example.com", string name = "Jordan Lee",
        string startsAt = "") =>
        await owner.Client.PostAsync(FormFor(slot), await FillAsync(owner, slot, time, email, name, startsAt)).PageAsync();

    private static Task<List<Appointment>> AppointmentsAsync(BookingApp app) =>
        app.QueryAsync(db => db.Appointments.AsNoTracking().Include(a => a.Slot).OrderBy(a => a.Id).ToListAsync());

    [Fact]
    public async Task The_owner_books_an_open_time_and_the_customer_can_manage_it()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var slot = await OpenSlotAsync(app);

        var page = await BookAsync(owner, slot, $"{slot.Id}", "Jordan@Example.com");

        Assert.Contains("<h1>Booked</h1>", page);
        var made = Assert.Single(await AppointmentsAsync(app));
        Assert.Equal((AppointmentStatus.Confirmed, slot.Id, "jordan@example.com", "Jordan Lee"),
            (made.Status, made.SlotId, made.CustomerEmail, made.CustomerName));
        Assert.NotNull(made.Price);
        Assert.Equal(["Owner: Booked"], await app.HistoryAsync(made.Id));
        var mail = Assert.Single(app.Email.Sent);
        Assert.Equal("jordan@example.com", mail.To);
        Assert.DoesNotContain("Jordan Lee", mail.Body);
        Assert.Contains("Cancel appointment", await app.Browser().GetStringAsync(mail.Link));
        Assert.DoesNotContain(BookingApp.Offer(slot.Id), await app.HomeForAsync(slot.Id));
    }

    [Fact]
    public async Task Without_a_name_the_email_stands_in()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var slot = await OpenSlotAsync(app);

        await BookAsync(owner, slot, $"{slot.Id}", name: "");

        Assert.Equal("jordan@example.com", Assert.Single(await AppointmentsAsync(app)).CustomerName);
    }

    [Fact]
    public async Task Sending_the_form_twice_books_once_and_emails_once()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var slot = await OpenSlotAsync(app);
        var later = Local(slot.StartsAt).Date.AddHours(20);
        var listed = await FillAsync(owner, slot, $"{slot.Id}");
        var typed = await FillAsync(owner, slot, "other", "lee@example.com", startsAt: $"{later:HH:mm}");

        foreach (var form in new[] { listed, listed, typed, typed })
        {
            Assert.Contains("<h1>Booked</h1>", await owner.Client.PostAsync(FormFor(slot), form).PageAsync());
        }

        Assert.Equal(2, (await AppointmentsAsync(app)).Count);
        Assert.Equal(2, app.Email.Sent.Count);
    }

    [Fact]
    public async Task A_time_a_customer_is_holding_cannot_be_booked_over()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var slot = await OpenSlotAsync(app);
        await app.Browser().BookAsync(slot.Id, "first@example.com");

        var listed = await BookAsync(owner, slot, $"{slot.Id}");
        var typed = await BookAsync(owner, slot, "other", startsAt: $"{Local(slot.StartsAt).AddMinutes(15):HH:mm}");

        Assert.Contains("already taken", listed);
        Assert.Contains("already taken", typed);
        Assert.Equal("first@example.com", Assert.Single(await AppointmentsAsync(app)).CustomerEmail);
        Assert.Null((await SlotAsync(app, slot.Id)).RemovedAt);
    }

    [Fact]
    public async Task Another_time_warns_before_it_replaces_an_open_one()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var slot = await OpenSlotAsync(app);
        var start = $"{Local(slot.StartsAt).AddMinutes(15):HH:mm}";
        var form = await FillAsync(owner, slot, "other", startsAt: start);

        var warned = await (await owner.Client.PostAsync(FormFor(slot), form)).Content.ReadAsStringAsync();

        Assert.Contains("This replaces your open", warned);
        Assert.Contains($"{Local(slot.StartsAt).AddMinutes(15).ToString("h:mm tt", CultureInfo.InvariantCulture)}</button>", warned);
        Assert.Empty(await AppointmentsAsync(app));
        Assert.Null((await SlotAsync(app, slot.Id)).RemovedAt);

        // Pressing Book again sends the page's own hidden fields back.
        var hidden = Regex.Matches(warned, "<input[^>]*type=\"hidden\"[^>]*>")
            .Select(m => m.Value)
            // The sign-out form on the page repeats the anti-forgery field.
            .GroupBy(input => Regex.Match(input, "name=\"([^\"]+)\"").Groups[1].Value)
            .ToDictionary(g => g.Key, g => Regex.Match(g.Last(), "value=\"([^\"]*)\"").Groups[1].Value);
        hidden["Input.Time"] = "other";
        hidden["Input.StartsAt"] = start;
        hidden["Input.Email"] = "jordan@example.com";
        var page = await owner.Client.PostAsync(FormFor(slot), new FormUrlEncodedContent(hidden)).PageAsync();

        Assert.Contains("<h1>Booked</h1>", page);
        var made = Assert.Single(await AppointmentsAsync(app));
        Assert.Equal(slot.StartsAt.AddMinutes(15), made.Slot.StartsAt);
        Assert.NotNull((await SlotAsync(app, slot.Id)).RemovedAt);
    }

    [Fact]
    public async Task Another_time_in_a_gap_is_booked_straight_away()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var slot = await OpenSlotAsync(app);
        var evening = Local(slot.StartsAt).Date.AddHours(19).AddMinutes(15);

        var page = await BookAsync(owner, slot, "other", startsAt: $"{evening:HH:mm}");

        Assert.Contains("<h1>Booked</h1>", page);
        Assert.Equal(evening, Local(Assert.Single(await AppointmentsAsync(app)).Slot.StartsAt));
    }

    [Theory]
    [InlineData("", "", "Pick a time.")]
    [InlineData("other", "", "Enter the time it starts.")]
    [InlineData("999999", "", "already taken")]
    public async Task An_unusable_time_books_nothing(string time, string startsAt, string message)
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();

        var page = await BookAsync(owner, await OpenSlotAsync(app), time, startsAt: startsAt);

        Assert.Contains(message, page);
        Assert.Empty(await AppointmentsAsync(app));
        Assert.Empty(app.Email.Sent);
    }

    [Fact]
    public async Task A_past_time_books_nothing()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var slot = await OpenSlotAsync(app);
        var today = Local(app.Clock.GetUtcNow()).Date;
        var url = $"{Url}?service={slot.ServiceId}&barber={slot.StaffId}&day={today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        var form = await owner.Client.FillAsync(url,
            ("Input.Time", "other"), ("Input.StartsAt", "00:00"), ("Input.Email", "jordan@example.com"));

        var page = await owner.Client.PostAsync(url, form).PageAsync();

        Assert.Contains("in the past", page);
        Assert.Empty(await AppointmentsAsync(app));
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("")]
    public async Task A_bad_address_books_nothing(string email)
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var slot = await OpenSlotAsync(app);

        await BookAsync(owner, slot, $"{slot.Id}", email);

        Assert.Empty(await AppointmentsAsync(app));
    }

    [Fact]
    public async Task A_visitor_cannot_book_as_the_owner()
    {
        using var app = new BookingApp(postgres);
        var visitor = app.Browser();
        var slot = await app.FirstSlotIdAsync();
        var form = await visitor.FillAsync("Account/SignIn",
            ("Input.Time", $"{slot}"), ("Input.Email", "mallory@example.com"));

        var response = await visitor.PostAsync(Url, form);

        Assert.Equal("/Account/SignIn", response.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Empty(await AppointmentsAsync(app));
        Assert.Empty(app.Email.Sent);
    }

    [Fact]
    public async Task A_post_without_the_anti_forgery_token_books_nothing()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var slot = await app.FirstSlotIdAsync();

        var response = await owner.Client.PostAsync(Url, new FormUrlEncodedContent(
            new Dictionary<string, string> { ["Input.Time"] = $"{slot}", ["Input.Email"] = "a@example.com" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(app.Email.Sent);
    }

    [Fact]
    public async Task An_owner_cannot_book_another_businesss_times()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var other = await app.OtherBusinessAsync(await app.SignedInAdminAsync());
        var theirs = await SlotAsync(app, other.SlotId);
        var mine = await OpenSlotAsync(app);
        var sent = app.Email.Sent.Count;

        var listed = await BookAsync(owner, mine, $"{theirs.Id}");
        // Their service and barber in the address fall back to this owner's own.
        var form = await FillAsync(owner, mine, "other", startsAt: "20:00");
        var url = $"{Url}?service={theirs.ServiceId}&barber={theirs.StaffId}&day={Local(mine.StartsAt):yyyy-MM-dd}";
        await owner.Client.PostAsync(url, form);

        Assert.Contains("already taken", listed);
        var appointments = await AppointmentsAsync(app);
        Assert.Single(appointments, a => a.BusinessId == other.BusinessId);
        Assert.All(appointments.Where(a => a.CustomerEmail == "jordan@example.com"),
            a => Assert.Equal((mine.BusinessId, mine.BusinessId), (a.BusinessId, a.Slot.BusinessId)));
        Assert.Equal(sent + 1, app.Email.Sent.Count);
    }

    [Fact]
    public async Task A_demo_offers_the_customers_link_on_screen()
    {
        using var app = new BookingApp(postgres, demo: true);
        var owner = await app.SignedInOwnerAsync();
        var slot = await OpenSlotAsync(app);

        var page = await BookAsync(owner, slot, $"{slot.Id}");

        Assert.Contains("An email would be sent to jordan@example.com", page);
        Assert.Contains("Open the demo link", page);
    }
}
