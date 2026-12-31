using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Booking.Tests;
using Booking.Web.Data;
using Booking.Web.Email;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Postgres))]

namespace Booking.Tests;

/// <summary>One real PostgreSQL server for the run. Each app gets its own database.</summary>
public sealed class Postgres : IAsyncLifetime
{
    // Every test has its own database, and so its own pool of connections, which stay open for a while.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine")
        .WithCommand("-c", "max_connections=500")
        .Build();

    public string NewDatabase() =>
        new Npgsql.NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = $"test_{Guid.NewGuid():N}",
        }.ConnectionString;

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

public record SentEmail(string To, string Subject, string Body)
{
    public string Link => Regex.Match(Body, @"https?://\S+").Value;
    public string Token => Link[(Link.LastIndexOf('/') + 1)..];
}

public class FakeEmailSender : IEmailSender
{
    public ConcurrentQueue<SentEmail> Sent { get; } = new();
    public bool Fail { get; set; }

    public Task SendAsync(string to, string subject, string body)
    {
        if (Fail)
        {
            throw new InvalidOperationException("Mail server is down");
        }

        Sent.Enqueue(new SentEmail(to, subject, body));
        return Task.CompletedTask;
    }
}

public class BookingApp(Postgres postgres, int attemptsPerTenMinutes = 1000, int? port = null, bool demo = false,
    string? database = null, Dictionary<string, string>? settings = null)
    : WebApplicationFactory<Program>
{
    public string Database { get; } = database ?? postgres.NewDatabase();

    // Made up for each run, so no password is written in the repository.
    public string OwnerPassword { get; } = $"Aa1!{Guid.NewGuid():N}";
    public const string OwnerEmail = "owner@example.com";
    public string AdminPassword { get; } = $"Aa1!{Guid.NewGuid():N}";
    public const string AdminEmail = "admin@example.com";

    public FakeEmailSender Email { get; } = new();
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);
    public string PublicUrl => port is null ? "https://localhost/" : $"http://localhost:{port}/";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // Serve the stylesheet and scripts as a published site would, so browser tests see the real thing.
        builder.UseStaticWebAssets();
        builder.UseSetting("ConnectionStrings:Booking", Database);
        foreach (var (key, value) in settings ?? [])
        {
            builder.UseSetting(key, value);
        }

        builder.UseSetting("Booking:PublicUrl", PublicUrl);
        builder.UseSetting("Booking:SeedSampleData", "true");
        builder.UseSetting("Booking:AttemptsPerTenMinutes", attemptsPerTenMinutes.ToString());
        // A demo is the site with no email service named, using its own stand-in sender.
        if (!demo)
        {
            builder.UseSetting("Smtp:Host", "unused.invalid");
            builder.UseSetting("Smtp:From", "shop@example.com");
        }

        builder.UseSetting("Owner:Email", OwnerEmail);
        builder.UseSetting("Owner:Password", OwnerPassword);
        builder.UseSetting("Admin:Email", AdminEmail);
        builder.UseSetting("Admin:Password", AdminPassword);
        builder.ConfigureTestServices(services =>
        {
            if (!demo)
            {
                services.AddSingleton<IEmailSender>(Email);
            }

            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost/"),
    });

    /// <summary>Looks at the database as the owner of its tables, which sees every business.</summary>
    public async Task<T> QueryAsync<T>(Func<BookingDbContext, Task<T>> query)
    {
        _ = Services; // Starts the app, which sets the database up.
        await using var db = new BookingDbContext(
            new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(Database).Options);
        return await query(db);
    }

    /// <summary>The first business, which is there from the start. Its name comes from settings.</summary>
    public const string Shop = "your-shop";
    public const string Home = "/b/" + Shop;

    /// <summary>Services as a request about that business would get them.</summary>
    public async Task<AsyncServiceScope> ScopeForAsync(string slug = Shop)
    {
        var scope = Services.CreateAsyncScope();
        var business = await scope.ServiceProvider.GetRequiredService<BookingDbContext>()
            .Businesses.AsNoTracking().SingleAsync(b => b.Slug == slug);
        scope.ServiceProvider.GetRequiredService<Tenant>().Use(business);
        return scope;
    }

    /// <summary>The home page showing the day and service a slot belongs to, which is where it would be offered.</summary>
    public async Task<string> HomeForAsync(int slotId)
    {
        var slot = await QueryAsync(db => db.Slots.SingleAsync(s => s.Id == slotId));
        var day = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(slot.StartsAt, "America/Los_Angeles");
        return await Browser().GetStringAsync($"{Home}?service={slot.ServiceId}&day={day:yyyy-MM-dd}");
    }

    /// <summary>How the home page offers a time.</summary>
    public static string Offer(int slotId) => $"name=\"slot\" value=\"{slotId}\"";

    public Task<int> FirstSlotIdAsync() =>
        QueryAsync(db => db.Slots.OrderBy(s => s.StartsAt).Select(s => s.Id).FirstAsync());
}

public static class Forms
{
    public static async Task<HttpResponseMessage> SubmitAsync(
        this HttpClient client, string url, params (string Name, string Value)[] fields) =>
        await client.PostAsync(url, await client.FillAsync(url, fields));

    /// <summary>Loads a form as a browser would, keeping its hidden fields, so it can be sent more than once.</summary>
    public static async Task<FormUrlEncodedContent> FillAsync(
        this HttpClient client, string url, params (string Name, string Value)[] fields)
    {
        var page = await client.GetStringAsync(url);
        var values = Regex.Matches(page, "<input[^>]*>")
            .Select(m => m.Value)
            .Where(input => input.Contains("type=\"hidden\""))
            // A page with several forms repeats the anti-forgery field; any copy will do.
            .GroupBy(input => Regex.Match(input, "name=\"([^\"]+)\"").Groups[1].Value)
            .ToDictionary(
                group => group.Key,
                group => Regex.Match(group.First(), "value=\"([^\"]*)\"").Groups[1].Value);
        foreach (var (name, value) in fields)
        {
            values[name] = value;
        }

        return new FormUrlEncodedContent(values);
    }

    public static Task<HttpResponseMessage> BookAsync(
        this HttpClient client, int slotId, string email, string name = "Sam") =>
        client.SubmitAsync($"b/your-shop/Bookings/New/{slotId}", ("Input.Name", name), ("Input.Email", email));
}
