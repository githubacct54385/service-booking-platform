using System.Net;

namespace Booking.Tests;

public class OwnerSignInTests(Postgres postgres)
{
    private const string Dashboard = "id=\"appointments\"";

    private static async Task AssertSignedOut(HttpClient client)
    {
        var response = await client.GetAsync("Owner");
        Assert.DoesNotContain(Dashboard, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("Owner/Payments")]
    [InlineData("Owner")]
    [InlineData("Owner/Schedule")]
    [InlineData("Owner/Appointment/1")]
    [InlineData("Account/Setup")]
    public async Task A_signed_out_visitor_is_sent_to_sign_in(string url)
    {
        using var app = new BookingApp(postgres);

        var response = await app.Browser().GetAsync(url);

        Assert.Equal("/Account/SignIn", response.RequestMessage!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task A_password_alone_does_not_open_the_dashboard()
    {
        using var app = new BookingApp(postgres);
        var client = app.Browser();
        await client.SignInAsync(app.OwnerPassword);

        var response = await client.GetAsync("Owner");

        Assert.Equal("/Account/Setup", response.RequestMessage!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task After_setup_sign_in_needs_the_password_and_a_code()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var client = app.Browser();

        var afterPassword = await client.SignInAsync(app.OwnerPassword);
        Assert.Equal("/Account/TwoFactor", afterPassword.RequestMessage!.RequestUri!.AbsolutePath);
        await AssertSignedOut(client);

        var page = await client.SubmitAsync("Account/TwoFactor", ("Code", Totp.Code(owner.Key))).PageAsync();
        Assert.Contains(Dashboard, page);
    }

    [Fact]
    public async Task A_recovery_code_works_once()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        Assert.Equal(10, owner.RecoveryCodes.Count);

        async Task<string> UseAsync()
        {
            var client = app.Browser();
            await client.SignInAsync(app.OwnerPassword);
            return await client.SubmitAsync("Account/TwoFactor", ("Code", owner.RecoveryCodes[0])).PageAsync();
        }

        Assert.Contains(Dashboard, await UseAsync());
        Assert.Contains("That code didn't work", await UseAsync());
    }

    [Fact]
    public async Task A_wrong_code_is_refused()
    {
        using var app = new BookingApp(postgres);
        await app.SignedInOwnerAsync();
        var client = app.Browser();
        await client.SignInAsync(app.OwnerPassword);

        var page = await client.SubmitAsync("Account/TwoFactor", ("Code", "000000x")).PageAsync();

        Assert.Contains("That code didn't work", page);
        await AssertSignedOut(client);
    }

    [Fact]
    public async Task Repeated_wrong_passwords_lock_the_account()
    {
        using var app = new BookingApp(postgres);
        var client = app.Browser();
        for (var i = 0; i < 5; i++)
        {
            await client.SignInAsync("wrong-password");
        }

        var page = await client.SignInAsync(app.OwnerPassword).PageAsync();

        Assert.Contains("Sign-in failed", page);
        await AssertSignedOut(client);
    }

    [Fact]
    public async Task Sign_in_attempts_are_rate_limited()
    {
        using var app = new BookingApp(postgres, attemptsPerTenMinutes: 3);
        var client = app.Browser();
        HttpResponseMessage response = null!;
        for (var i = 0; i < 4; i++)
        {
            response = await client.SignInAsync("wrong-password");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task The_session_survives_its_periodic_security_check()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();

        app.Clock.Advance(TimeSpan.FromHours(1));

        Assert.Contains(Dashboard, await owner.Client.GetStringAsync("Owner"));
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var form = await owner.Client.FillAsync("Owner");

        await owner.Client.PostAsync("Account/SignOut", form);

        await AssertSignedOut(owner.Client);
    }
}
