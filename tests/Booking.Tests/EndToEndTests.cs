using System.Net;
using System.Net.Sockets;
using Microsoft.Playwright;

namespace Booking.Tests;

public class EndToEndTests(Postgres postgres)
{
    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [Fact]
    public async Task Customer_books_a_time_in_a_real_browser()
    {
        var port = FreePort();
        using var app = new BookingApp(postgres, port: port);
        app.UseKestrel(port);
        app.StartServer();
        using var playwright = await Playwright.CreateAsync();
        // Optional override for machines that already have a browser installed.
        await using var browser = await playwright.Chromium.LaunchAsync(
            new() { ExecutablePath = Environment.GetEnvironmentVariable("E2E_BROWSER_PATH") });
        var page = await browser.NewPageAsync();

        await page.GotoAsync(app.PublicUrl);
        var first = page.Locator("ul.slots a").First;
        var href = await first.GetAttributeAsync("href");
        await first.ClickAsync();
        await page.GetByLabel("Name").FillAsync("Sam");
        await page.GetByLabel("Email").FillAsync("sam@example.com");
        await page.GetByRole(AriaRole.Button, new() { Name = "Hold this time" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Check your email" })).ToBeVisibleAsync();

        await page.GotoAsync(app.Email.Sent.Single().Link);
        await page.GetByRole(AriaRole.Button, new() { Name = "Confirm" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "You're booked" })).ToBeVisibleAsync();

        await page.GotoAsync(app.PublicUrl);
        await Assertions.Expect(page.Locator($"a[href='{href}']")).ToHaveCountAsync(0);
    }
}
