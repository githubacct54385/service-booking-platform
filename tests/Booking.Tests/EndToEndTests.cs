using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Booking.Tests;

public class EndToEndTests(Postgres postgres)
{
    internal static int FreePort()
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

        await page.GotoAsync(app.PublicUrl + "b/your-shop");
        var first = page.Locator(".times label").First;
        var slot = await first.Locator("input").GetAttributeAsync("value");
        await first.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Continue ·") }).ClickAsync();
        await page.GetByLabel("Name").FillAsync("Sam");
        await page.GetByLabel("Email").FillAsync("sam@example.com");
        await page.GetByRole(AriaRole.Button, new() { Name = "Hold this time" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Check your email" })).ToBeVisibleAsync();

        await page.GotoAsync(app.Email.Sent.Single().Link);
        await page.GetByRole(AriaRole.Button, new() { Name = "Confirm appointment" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "You're booked" })).ToBeVisibleAsync();

        await page.GotoAsync(app.PublicUrl + "b/your-shop");
        await Assertions.Expect(page.Locator($"input[name=slot][value='{slot}']")).ToHaveCountAsync(0);
    }

    /// <summary>A running site on a real port, with a browser pointed at it.</summary>
    private sealed class Site(BookingApp app, IPlaywright playwright, IBrowser browser, IPage page) : IAsyncDisposable
    {
        public BookingApp App => app;
        public IPage Page => page;

        public Task GoAsync(string path) => page.GotoAsync(app.PublicUrl + path);
        public Task ClickAsync(string button) => page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).First.ClickAsync();
        public Task SeesAsync(string text) => Assertions.Expect(page.GetByText(text).First).ToBeVisibleAsync();

        public async ValueTask DisposeAsync()
        {
            await browser.DisposeAsync();
            playwright.Dispose();
            app.Dispose();
        }
    }

    private async Task<Site> StartAsync()
    {
        var port = FreePort();
        var app = new BookingApp(postgres, port: port);
        app.UseKestrel(port);
        app.StartServer();
        var playwright = await Playwright.CreateAsync();
        var browser = await playwright.Chromium.LaunchAsync(
            new() { ExecutablePath = Environment.GetEnvironmentVariable("E2E_BROWSER_PATH") });
        return new Site(app, playwright, browser, await browser.NewPageAsync());
    }

    /// <summary>Books and confirms through the browser, then opens the emailed manage link.</summary>
    private static async Task OpenNewBookingAsync(Site site)
    {
        await site.GoAsync("b/your-shop");
        // The furthest day, so the appointment is outside the notice period.
        await site.Page.Locator(".days a").Last.ClickAsync();
        await site.Page.Locator(".times label").First.ClickAsync();
        await site.Page.Locator(".pick button").ClickAsync();
        await site.Page.GetByLabel("Name").FillAsync("Sam");
        await site.Page.GetByLabel("Email").FillAsync("sam@example.com");
        await site.ClickAsync("Hold this time");
        await site.SeesAsync("Check your email");
        await site.Page.GotoAsync(site.App.Email.Sent.Last().Link);
        await site.ClickAsync("Confirm appointment");
        await site.SeesAsync("You're booked");
        await site.Page.GotoAsync(site.App.Email.Sent.Last().Link);
    }

    [Fact]
    public async Task Customer_reschedules_then_cancels_in_a_real_browser()
    {
        await using var site = await StartAsync();
        await OpenNewBookingAsync(site);

        // Stay on a far day, so the appointment is still outside the notice period afterwards.
        await site.Page.Locator(".days a").Last.ClickAsync();
        await site.Page.Locator(".times label").First.ClickAsync();
        await site.Page.Locator(".pick button").ClickAsync();
        await site.SeesAsync("Your appointment has moved.");

        // Cancelling asks first.
        await site.ClickAsync("Cancel appointment");
        await site.ClickAsync("Yes, cancel it");
        await site.SeesAsync("Appointment cancelled");
    }

    [Fact]
    public async Task Customer_pays_by_venmo_and_the_owner_marks_it_in_a_real_browser()
    {
        await using var site = await StartAsync();
        var page = site.Page;

        await site.GoAsync("Owner");
        await page.GetByLabel("Email").FillAsync(BookingApp.OwnerEmail);
        await page.GetByLabel("Password").FillAsync(site.App.OwnerPassword);
        await site.ClickAsync("Sign in");
        var key = await page.Locator("#key").InnerTextAsync();
        await page.GetByLabel("Code").FillAsync(Totp.Code(key));
        await site.ClickAsync("Turn on two-factor");
        await page.GetByRole(AriaRole.Link, new() { Name = "Continue" }).ClickAsync();
        await page.GetByLabel("Venmo business username").FillAsync("@sample-barber");
        await page.GetByLabel("Code from your authenticator app").FillAsync(Totp.Code(key));
        await site.ClickAsync("Save username");
        await site.SeesAsync("Customers pay");

        await OpenNewBookingAsync(site);
        var link = page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"^Pay \$\d+ with Venmo$") });
        Assert.StartsWith("https://venmo.com/u/sample-barber?txn=pay&amount=", await link.GetAttributeAsync("href"));
        var manage = page.Url;

        await site.GoAsync("Owner");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex("Haircut|Beard trim") }).ClickAsync();
        await site.ClickAsync("Mark paid");
        await site.SeesAsync("✓ Paid");

        await page.GotoAsync(manage);
        await site.SeesAsync("The shop marked your payment as received.");
        await Assertions.Expect(link).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Owner_sets_up_two_factor_and_manages_the_shop_in_a_real_browser()
    {
        await using var site = await StartAsync();
        await OpenNewBookingAsync(site);
        var page = site.Page;

        await site.GoAsync("Owner");
        await page.GetByLabel("Email").FillAsync(BookingApp.OwnerEmail);
        await page.GetByLabel("Password").FillAsync(site.App.OwnerPassword);
        await site.ClickAsync("Sign in");
        var key = await page.Locator("#key").InnerTextAsync();
        await page.GetByLabel("Code").FillAsync(Totp.Code(key));
        await site.ClickAsync("Turn on two-factor");
        await site.SeesAsync("Save your recovery codes");
        await page.GetByRole(AriaRole.Link, new() { Name = "Continue" }).ClickAsync();
        await site.SeesAsync("Take payments with Venmo?");
        await page.GetByRole(AriaRole.Link, new() { Name = "Skip for now" }).ClickAsync();

        await page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex("Haircut|Beard trim") }).ClickAsync();
        await site.ClickAsync("Cancel appointment");
        await site.SeesAsync("The customer has been emailed");

        await page.GetByRole(AriaRole.Link, new() { Name = "Services", Exact = true }).ClickAsync();
        await page.GetByLabel("New service").FillAsync("Kids cut");
        await site.ClickAsync("Add service");
        await site.SeesAsync("Service added.");
        await page.GetByRole(AriaRole.Link, new() { Name = "Times", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "+ Add a time" }).ClickAsync();
        await page.GetByLabel("Service", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Kids cut" });
        await page.GetByLabel("Starts (shop time)").FillAsync($"{DateTime.UtcNow.AddDays(60):yyyy-MM-dd}T10:00");
        await site.ClickAsync("Add time");
        await site.SeesAsync("Time added.");

        await site.ClickAsync("Sign out");
        await site.SeesAsync("Sign in");
    }

    [Fact]
    public async Task Owner_adds_a_barber_and_customers_choose_one_in_a_real_browser()
    {
        await using var site = await StartAsync();
        var page = site.Page;

        await site.GoAsync("Owner");
        await page.GetByLabel("Email").FillAsync(BookingApp.OwnerEmail);
        await page.GetByLabel("Password").FillAsync(site.App.OwnerPassword);
        await site.ClickAsync("Sign in");
        var key = await page.Locator("#key").InnerTextAsync();
        await page.GetByLabel("Code").FillAsync(Totp.Code(key));
        await site.ClickAsync("Turn on two-factor");
        await page.GetByRole(AriaRole.Link, new() { Name = "Continue" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Skip for now" }).ClickAsync();

        await page.GetByRole(AriaRole.Link, new() { Name = "Staff", Exact = true }).ClickAsync();
        await page.GetByLabel("Barber’s name").FillAsync("Marcus");
        await site.ClickAsync("Add barber");
        await site.SeesAsync("Barber added.");
        await page.GetByRole(AriaRole.Link, new() { Name = "Times", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "+ Add a time" }).ClickAsync();
        await page.GetByLabel("Barber", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Marcus" });
        await page.GetByLabel("Starts (shop time)").FillAsync($"{DateTime.UtcNow.AddDays(60):yyyy-MM-dd}T10:00");
        await site.ClickAsync("Add time");
        await site.SeesAsync("Time added.");

        await site.GoAsync("b/your-shop");
        // Services are listed by name when adding a time, so his is the beard trim.
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex("^Beard trim") }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Marcus", Exact = true }).ClickAsync();
        await page.Locator(".times label").First.ClickAsync();
        await page.Locator(".pick button").ClickAsync();
        await site.SeesAsync("with Marcus");
    }

    [Fact]
    public async Task Owner_books_a_customer_in_a_real_browser()
    {
        await using var site = await StartAsync();
        var page = site.Page;

        await site.GoAsync("Owner");
        await page.GetByLabel("Email").FillAsync(BookingApp.OwnerEmail);
        await page.GetByLabel("Password").FillAsync(site.App.OwnerPassword);
        await site.ClickAsync("Sign in");
        var key = await page.Locator("#key").InnerTextAsync();
        await page.GetByLabel("Code").FillAsync(Totp.Code(key));
        await site.ClickAsync("Turn on two-factor");
        await page.GetByRole(AriaRole.Link, new() { Name = "Continue" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Skip for now" }).ClickAsync();

        // From a free time in the list, which arrives already picked.
        await page.GetByRole(AriaRole.Link, new() { Name = "Book", Exact = true }).First.ClickAsync();
        await Assertions.Expect(page.Locator(".times input:checked")).ToHaveCountAsync(1);
        await Assertions.Expect(page.GetByLabel("Starts at")).ToBeHiddenAsync();
        await page.GetByLabel("Customer email").FillAsync("jordan@example.com");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Book ·") }).ClickAsync();
        await site.SeesAsync("We emailed jordan@example.com");

        // A time that isn't listed, on a later day.
        await page.GetByRole(AriaRole.Link, new() { Name = "Back to bookings" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "+ New booking" }).ClickAsync();
        await page.Locator(".days a").Nth(5).ClickAsync();
        await page.GetByRole(AriaRole.Radio, new() { Name = "Other time" }).CheckAsync();
        await page.GetByLabel("Starts at").FillAsync("19:15");
        await Assertions.Expect(page.Locator("[data-label]")).ToContainTextAsync("7:15 PM");
        await page.GetByLabel("Customer email").FillAsync("lee@example.com");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Book ·") }).ClickAsync();
        await site.SeesAsync("7:15 PM");
        await site.SeesAsync("We emailed lee@example.com");
    }
}
