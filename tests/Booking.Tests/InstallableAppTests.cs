using System.Text.Json;
using Microsoft.Playwright;

namespace Booking.Tests;

public class InstallableAppTests(Postgres postgres)
{
    [Fact]
    public async Task The_manifest_describes_an_installable_app_and_its_icons_exist()
    {
        using var app = new BookingApp(postgres);
        var client = app.Browser();

        using var manifest = JsonDocument.Parse(await client.GetStringAsync("b/your-shop/manifest.webmanifest"));

        var root = manifest.RootElement;
        Assert.Equal("Your Shop", root.GetProperty("name").GetString());
        Assert.Equal("/b/your-shop", root.GetProperty("start_url").GetString());
        Assert.Equal("standalone", root.GetProperty("display").GetString());
        foreach (var icon in root.GetProperty("icons").EnumerateArray())
        {
            (await client.GetAsync(icon.GetProperty("src").GetString())).EnsureSuccessStatusCode();
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("b/your-shop")]
    [InlineData("invite/unknown")]
    [InlineData("Account/SignIn")]
    [InlineData("b/your-shop/Bookings/Confirm/unknown")]
    public async Task Pages_have_nothing_inline_that_the_security_policy_would_block(string url)
    {
        using var app = new BookingApp(postgres);

        var page = await app.Browser().GetStringAsync(url);

        Assert.DoesNotContain(" style=", page);
        Assert.DoesNotContain("<style", page);
        Assert.DoesNotContain("<script>", page);
    }

    [Fact]
    public async Task Offline_shows_a_notice_and_no_page_with_personal_details_is_stored()
    {
        var port = EndToEndTests.FreePort();
        using var app = new BookingApp(postgres, port: port);
        app.UseKestrel(port);
        app.StartServer();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new() { ExecutablePath = Environment.GetEnvironmentVariable("E2E_BROWSER_PATH") });
        var context = await browser.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync(app.PublicUrl + "b/your-shop");
        // Fails here, rather than waiting for ever, if the worker never installs.
        await page.WaitForFunctionAsync("() => navigator.serviceWorker.controller !== null");
        await page.ReloadAsync();
        await page.GotoAsync(app.PublicUrl + "b/your-shop/Bookings/Manage/some-secret-token");

        var stored = await page.EvaluateAsync<string[]>(
            "async () => (await Promise.all((await caches.keys()).map(async k => (await (await caches.open(k)).keys()).map(r => new URL(r.url).pathname)))).flat()");
        await context.SetOfflineAsync(true);
        await page.GotoAsync(app.PublicUrl + "b/your-shop");

        Assert.All(stored, path => Assert.Matches(@"^/(offline\.html|css/|fonts/|icons/)", path));
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "You're offline" })).ToBeVisibleAsync();
    }
}
