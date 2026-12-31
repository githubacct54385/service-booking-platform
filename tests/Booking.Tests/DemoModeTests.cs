using System.Text.RegularExpressions;
using Booking.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

public class DemoModeTests(Postgres postgres)
{
    [Fact]
    public async Task Without_an_email_service_the_link_is_offered_on_screen_and_works()
    {
        using var app = new BookingApp(postgres, demo: true);
        var client = app.Browser();

        var page = await client.BookAsync(await app.FirstSlotIdAsync(), "sam@example.com").PageAsync();

        Assert.Contains("An email would be sent to sam@example.com", page);
        var link = Regex.Match(page, "href=\"(https://localhost/b/your-shop/Bookings/Confirm/[^\"]+)\"").Groups[1].Value;
        var booked = await client.SubmitAsync(link).PageAsync();
        Assert.Contains("You're booked", booked);
        Assert.Contains("Cancel or reschedule", booked);
        Assert.Equal(AppointmentStatus.Confirmed,
            await app.QueryAsync(db => db.Appointments.Select(a => a.Status).SingleAsync()));
    }

    [Fact]
    public async Task With_an_email_service_the_link_is_never_shown_on_screen()
    {
        using var app = new BookingApp(postgres);

        var page = await app.Browser().BookAsync(await app.FirstSlotIdAsync(), "sam@example.com").PageAsync();

        Assert.Contains("Check your email", page);
        Assert.DoesNotContain("b/your-shop/Bookings/Confirm/", page);
        Assert.DoesNotContain(app.Email.Sent.Single().Token, page);
    }
}
