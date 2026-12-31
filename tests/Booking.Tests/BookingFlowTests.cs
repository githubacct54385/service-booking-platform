using System.Net;
using Booking.Web.Bookings;
using Booking.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.Tests;

public class BookingFlowTests(Postgres postgres)
{
    private static Task<List<AppointmentStatus>> Statuses(BookingApp app) =>
        app.QueryAsync(db => db.Appointments.OrderBy(a => a.Id).Select(a => a.Status).ToListAsync());

    [Fact]
    public async Task Customer_books_and_confirms()
    {
        using var app = new BookingApp(postgres);
        var client = app.Browser();

        await client.BookAsync(await app.FirstSlotIdAsync(), "sam@example.com");
        var mail = Assert.Single(app.Email.Sent);
        Assert.Equal("sam@example.com", mail.To);
        await client.SubmitAsync($"b/your-shop/Bookings/Confirm/{mail.Token}");

        Assert.Equal([AppointmentStatus.Confirmed], await Statuses(app));
    }

    [Fact]
    public async Task Opening_the_link_alone_does_not_confirm()
    {
        using var app = new BookingApp(postgres);
        var client = app.Browser();
        await client.BookAsync(await app.FirstSlotIdAsync(), "sam@example.com");

        await client.GetStringAsync($"b/your-shop/Bookings/Confirm/{app.Email.Sent.Single().Token}");

        Assert.Equal([AppointmentStatus.Pending], await Statuses(app));
    }

    [Fact]
    public async Task A_held_slot_cannot_be_booked_again()
    {
        using var app = new BookingApp(postgres);
        var slot = await app.FirstSlotIdAsync();
        await app.Browser().BookAsync(slot, "first@example.com");

        var page = await app.Browser().GetStringAsync($"b/your-shop/Bookings/New/{slot}");

        Assert.Contains("no longer available", page);
        Assert.DoesNotContain(BookingApp.Offer(slot), await app.HomeForAsync(slot));
    }

    [Fact]
    public async Task Only_one_of_many_simultaneous_bookings_wins()
    {
        using var app = new BookingApp(postgres);
        var slot = await app.FirstSlotIdAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(async i =>
        {
            await using var scope = (await app.ScopeForAsync());
            return await scope.ServiceProvider.GetRequiredService<BookingService>()
                .HoldAsync(slot, "Sam", $"person{i}@example.com", Guid.NewGuid());
        }));

        Assert.Single(results, r => r == HoldResult.Held);
        Assert.Equal(9, results.Count(r => r == HoldResult.SlotUnavailable));
        Assert.Single(app.Email.Sent);
    }

    [Fact]
    public async Task An_expired_hold_cannot_be_confirmed_and_frees_the_slot()
    {
        using var app = new BookingApp(postgres);
        var client = app.Browser();
        var slot = await app.FirstSlotIdAsync();
        await client.BookAsync(slot, "slow@example.com");
        var token = app.Email.Sent.Single().Token;
        var confirmUrl = $"b/your-shop/Bookings/Confirm/{token}";
        var formPage = await client.GetStringAsync(confirmUrl);
        Assert.Contains("<form", formPage);

        app.Clock.Advance(TimeSpan.FromMinutes(16));
        var page = await client.GetStringAsync(confirmUrl);
        await using (var scope = (await app.ScopeForAsync()))
        {
            Assert.False(await scope.ServiceProvider.GetRequiredService<BookingService>().ConfirmAsync(token));
        }

        await client.BookAsync(slot, "quick@example.com");

        Assert.Contains("no longer works", page);
        Assert.Equal([AppointmentStatus.Expired, AppointmentStatus.Pending], await Statuses(app));
    }

    [Fact]
    public async Task One_email_address_cannot_hoard_slots()
    {
        using var app = new BookingApp(postgres);
        var slots = await app.QueryAsync(db => db.Slots.Select(s => s.Id).Take(3).ToListAsync());
        var client = app.Browser();
        await client.BookAsync(slots[0], "sam@example.com");
        await client.BookAsync(slots[1], "SAM@example.com");

        var response = await client.BookAsync(slots[2], "sam@example.com");

        Assert.Contains("already holding", await response.Content.ReadAsStringAsync());
        Assert.Equal(2, app.Email.Sent.Count);
    }

    [Fact]
    public async Task Repeated_attempts_from_one_address_are_blocked()
    {
        using var app = new BookingApp(postgres, attemptsPerTenMinutes: 3);
        var client = app.Browser();
        var slot = await app.FirstSlotIdAsync();
        var statuses = new List<HttpStatusCode>();

        for (var i = 0; i < 4; i++)
        {
            statuses.Add((await client.BookAsync(slot, $"p{i}@example.com")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, statuses.Take(3));
    }

    [Fact]
    public async Task A_failed_email_does_not_leave_the_slot_held()
    {
        using var app = new BookingApp(postgres);
        var slot = await app.FirstSlotIdAsync();
        app.Email.Fail = true;

        var response = await app.Browser().BookAsync(slot, "sam@example.com");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Empty(await Statuses(app));
    }

    private static (string, string)[] Details(string email) => [("Input.Name", "Sam"), ("Input.Email", email)];

    [Fact]
    public async Task Sending_the_same_form_again_succeeds_without_a_second_email()
    {
        using var app = new BookingApp(postgres);
        var client = app.Browser();
        var url = $"b/your-shop/Bookings/New/{await app.FirstSlotIdAsync()}";
        var form = await client.FillAsync(url, Details("sam@example.com"));

        await client.PostAsync(url, form);
        var again = await client.PostAsync(url, form);

        Assert.Contains("Check your email", await again.Content.ReadAsStringAsync());
        Assert.Single(app.Email.Sent);
        Assert.Equal([AppointmentStatus.Pending], await Statuses(app));
    }

    [Fact]
    public async Task Copies_of_one_submission_arriving_together_all_succeed()
    {
        using var app = new BookingApp(postgres);
        var slot = await app.FirstSlotIdAsync();
        var submission = Guid.NewGuid();

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            await using var scope = (await app.ScopeForAsync());
            return await scope.ServiceProvider.GetRequiredService<BookingService>()
                .HoldAsync(slot, "Sam", "sam@example.com", submission);
        }));

        Assert.All(results, r => Assert.Equal(HoldResult.Held, r));
        Assert.Single(app.Email.Sent);
    }

    [Theory]
    [InlineData("sam@example.com", false)] // a new form for the same email: must not reveal who holds the slot
    [InlineData("other@example.com", true)] // the same form id with different details
    public async Task Only_an_exact_repeat_is_treated_as_one(string email, bool reuseForm)
    {
        using var app = new BookingApp(postgres);
        var client = app.Browser();
        var url = $"b/your-shop/Bookings/New/{await app.FirstSlotIdAsync()}";
        var first = await client.FillAsync(url, Details("sam@example.com"));
        var values = System.Web.HttpUtility.ParseQueryString(await first.ReadAsStringAsync());
        // Prepared before the slot is taken, since the form disappears afterwards.
        var fresh = await client.FillAsync(url, Details(email));
        values["Input.Email"] = email;
        var second = reuseForm
            ? new FormUrlEncodedContent(values.AllKeys.ToDictionary(k => k!, k => values[k]!))
            : fresh;
        await client.PostAsync(url, first);

        var response = await client.PostAsync(url, second);

        Assert.Contains("no longer available", await response.Content.ReadAsStringAsync());
        Assert.Single(app.Email.Sent);
    }
}
