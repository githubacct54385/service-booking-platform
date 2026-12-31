using System.Net;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

public class SecurityTests(Postgres postgres)
{
    [Fact]
    public async Task A_post_without_the_anti_forgery_token_is_rejected()
    {
        using var app = new BookingApp(postgres);
        var slot = await app.FirstSlotIdAsync();

        var response = await app.Browser().PostAsync($"b/your-shop/Bookings/New/{slot}", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["Input.Name"] = "Sam", ["Input.Email"] = "sam@example.com" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(app.Email.Sent);
    }

    [Fact]
    public async Task The_link_token_is_stored_only_as_a_hash()
    {
        using var app = new BookingApp(postgres);
        await app.Browser().BookAsync(await app.FirstSlotIdAsync(), "sam@example.com");
        var token = app.Email.Sent.Single().Token;

        var stored = await app.QueryAsync(db => db.Appointments.Select(a => a.TokenHash).SingleAsync());

        Assert.Equal(43, token.Length);
        Assert.NotEqual(token, stored);
    }

    [Fact]
    public async Task A_guessed_link_reveals_nothing()
    {
        using var app = new BookingApp(postgres);
        await app.Browser().BookAsync(await app.FirstSlotIdAsync(), "sam@example.com");

        var page = await app.Browser().GetStringAsync("b/your-shop/Bookings/Confirm/not-a-real-token");

        Assert.Contains("no longer works", page);
        Assert.DoesNotContain("Haircut", page);
    }

    [Fact]
    public async Task The_customer_name_is_never_emailed()
    {
        using var app = new BookingApp(postgres);
        await app.Browser().BookAsync(await app.FirstSlotIdAsync(), "victim@example.com", "Visit http://evil.example");

        Assert.DoesNotContain("evil", app.Email.Sent.Single().Body);
    }

    [Fact]
    public async Task Requests_for_another_host_name_are_refused()
    {
        using var app = new BookingApp(postgres);
        var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Host = "evil.example";

        var response = await app.Browser().SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Pages_send_the_security_headers()
    {
        using var app = new BookingApp(postgres);

        var response = await app.Browser().GetAsync("/");

        Assert.Contains("default-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
    }
}
