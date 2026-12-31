using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

public class HostingTests(Postgres postgres)
{
    private const string Header = "Fly-Client-IP";

    private static string NewCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return Convert.ToBase64String(certificate.Export(X509ContentType.Pkcs12));
    }

    [Fact]
    public async Task The_owner_stays_signed_in_across_a_restart_and_the_stored_keys_are_encrypted()
    {
        var settings = new Dictionary<string, string> { ["DataProtection:Certificate"] = NewCertificate() };
        using var first = new BookingApp(postgres, settings: settings);
        var owner = await first.SignedInOwnerAsync();
        var cookie = await first.SessionCookieAsync(owner);
        var keys = await first.QueryAsync(db => db.DataProtectionKeys.Select(k => k.Xml!).ToListAsync());

        using var second = new BookingApp(postgres, database: first.Database, settings: settings);
        var request = new HttpRequestMessage(HttpMethod.Get, "Owner");
        request.Headers.Add("Cookie", cookie);
        var after = await second.Browser().SendAsync(request);

        Assert.NotEmpty(keys);
        Assert.All(keys, xml => Assert.Contains("EncryptedData", xml));
        Assert.Contains("id=\"appointments\"", await after.Content.ReadAsStringAsync());
    }

    private static async Task<HttpStatusCode> BookFromAsync(
        HttpClient client, int slot, HttpContent form, string address)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"b/your-shop/Bookings/New/{slot}") { Content = form };
        request.Headers.Add(Header, address);
        return (await client.SendAsync(request)).StatusCode;
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)] // behind the proxy, each visitor has their own limit
    [InlineData(false, HttpStatusCode.TooManyRequests)] // otherwise a made-up header changes nothing
    public async Task The_rate_limit_believes_the_address_header_only_when_told_to(bool trusted, HttpStatusCode expected)
    {
        var settings = trusted
            ? new Dictionary<string, string> { ["Proxy:ClientIpHeader"] = Header }
            : [];
        using var app = new BookingApp(postgres, attemptsPerTenMinutes: 1, settings: settings);
        var client = app.Browser();
        var slot = await app.FirstSlotIdAsync();
        // Both forms are loaded first, because the form is gone once the time is taken.
        Task<FormUrlEncodedContent> FormAsync() =>
            client.FillAsync($"b/your-shop/Bookings/New/{slot}", ("Input.Name", "Sam"), ("Input.Email", "sam@example.com"));
        var (mine, theirs) = (await FormAsync(), await FormAsync());
        await BookFromAsync(client, slot, mine, "203.0.113.1");

        var second = await BookFromAsync(client, slot, theirs, "203.0.113.2");

        Assert.Equal(expected, second);
    }
}
