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
        await client.SubmitAsync($"Bookings/Confirm/{mail.Token}");

        Assert.Equal([AppointmentStatus.Confirmed], await Statuses(app));
    }

    [Fact]
    public async Task Opening_the_link_alone_does_not_confirm()
    {
        using var app = new BookingApp(postgres);
        var client = app.Browser();
        await client.BookAsync(await app.FirstSlotIdAsync(), "sam@example.com");

        await client.GetStringAsync($"Bookings/Confirm/{app.Email.Sent.Single().Token}");

        Assert.Equal([AppointmentStatus.Pending], await Statuses(app));
    }

    [Fact]
    public async Task A_held_slot_cannot_be_booked_again()
    {
        using var app = new BookingApp(postgres);
        var slot = await app.FirstSlotIdAsync();
        await app.Browser().BookAsync(slot, "first@example.com");

        var page = await app.Browser().GetStringAsync($"Bookings/New/{slot}");

        Assert.Contains("no longer available", page);
        Assert.DoesNotContain($"href=\"/Bookings/New/{slot}\"", await app.Browser().GetStringAsync("/"));
    }

    [Fact]
    public async Task Only_one_of_many_simultaneous_bookings_wins()
    {
        using var app = new BookingApp(postgres);
        var slot = await app.FirstSlotIdAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(async i =>
        {
            await using var scope = app.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<BookingService>()
                .HoldAsync(slot, "Sam", $"person{i}@example.com");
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
        var confirmUrl = $"Bookings/Confirm/{token}";
        var formPage = await client.GetStringAsync(confirmUrl);
        Assert.Contains("<form", formPage);

        app.Clock.Advance(TimeSpan.FromMinutes(16));
        var page = await client.GetStringAsync(confirmUrl);
        await using (var scope = app.Services.CreateAsyncScope())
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
}
