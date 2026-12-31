using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Booking.Web.Data;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

/// <summary>Computes the six-digit code an authenticator app would show (RFC 6238).</summary>
public static class Totp
{
    public static string Code(string base32Key)
    {
        var bits = string.Concat(base32Key.ToUpperInvariant()
            .Select(c => Convert.ToString("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(c), 2).PadLeft(5, '0')));
        var key = Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
        var counter = BitConverter.GetBytes(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        Array.Reverse(counter);
        var hash = HMACSHA1.HashData(key, counter);
        var offset = hash[^1] & 0xf;
        var number = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (number % 1_000_000).ToString("D6");
    }
}

public record Owner(HttpClient Client, string Key, IReadOnlyList<string> RecoveryCodes);

public static class OwnerSupport
{
    public static Task<HttpResponseMessage> SignInAsync(this HttpClient client, string password) =>
        client.SubmitAsync("Account/SignIn", ("Email", BookingApp.OwnerEmail), ("Password", password));

    /// <summary>First sign-in: password, then turning two-factor on.</summary>
    public static async Task<Owner> SignedInOwnerAsync(this BookingApp app)
    {
        var client = app.Browser();
        await client.SignInAsync(app.OwnerPassword);
        var setup = await client.GetStringAsync("Account/Setup");
        var key = Regex.Match(setup, "<code id=\"key\">([A-Z2-7]+)</code>").Groups[1].Value;
        var done = await (await client.SubmitAsync("Account/Setup", ("Code", Totp.Code(key)))).Content.ReadAsStringAsync();
        var codes = Regex.Matches(done, "<code class=\"recovery\">([^<]+)</code>").Select(m => m.Groups[1].Value).ToList();
        return new Owner(client, key, codes);
    }

    /// <summary>Signs in again without a cookie jar and returns the session cookie as a browser would send it.</summary>
    public static async Task<string> SessionCookieAsync(this BookingApp app, Owner owner)
    {
        var jar = new CookieContainer();
        var client = app.CreateDefaultClient(new Uri("https://localhost/"), new RedirectHandler(), new CookieContainerHandler(jar));
        await client.SignInAsync(app.OwnerPassword);
        await client.SubmitAsync("Account/TwoFactor", ("Code", owner.RecoveryCodes[0]));
        return jar.GetCookieHeader(new Uri("https://localhost/"));
    }

    public static async Task<string> PageAsync(this Task<HttpResponseMessage> response) =>
        WebUtility.HtmlDecode(await (await response).Content.ReadAsStringAsync());

    /// <summary>Books and confirms the earliest open slot that is at least the given number of days away.</summary>
    public static async Task<(int SlotId, string Token, int AppointmentId)> BookedAsync(
        this BookingApp app, int daysAway = 3, string email = "sam@example.com")
    {
        var after = app.Clock.GetUtcNow().AddDays(daysAway);
        var slot = await app.QueryAsync(db => db.Slots
            .Where(s => s.StartsAt > after && !s.Appointments.Any())
            .OrderBy(s => s.StartsAt).Select(s => s.Id).FirstAsync());
        var client = app.Browser();
        await client.BookAsync(slot, email);
        var token = app.Email.Sent.Last().Token;
        await client.SubmitAsync($"b/your-shop/Bookings/Confirm/{token}");
        var id = await app.QueryAsync(db => db.Appointments.Where(a => a.SlotId == slot).Select(a => a.Id).SingleAsync());
        return (slot, token, id);
    }

    public static Task<Appointment> AppointmentAsync(this BookingApp app, int id) =>
        app.QueryAsync(db => db.Appointments.AsNoTracking().SingleAsync(a => a.Id == id));

    public static Task<List<string>> HistoryAsync(this BookingApp app, int id) =>
        app.QueryAsync(async db => (await db.AppointmentEvents
            .Where(e => e.AppointmentId == id).OrderBy(e => e.Id).ToListAsync())
            .Select(e => $"{e.Actor}: {e.Action}").ToList());

    /// <summary>Another open slot for the same service as the given one.</summary>
    public static Task<int> OtherSlotAsync(this BookingApp app, int slotId) =>
        app.QueryAsync(async db =>
        {
            var current = await db.Slots.SingleAsync(s => s.Id == slotId);
            return await db.Slots
                .Where(s => s.ServiceId == current.ServiceId && s.StartsAt > current.StartsAt && !s.Appointments.Any())
                .OrderBy(s => s.StartsAt).Select(s => s.Id).FirstAsync();
        });
}
