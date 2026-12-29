using System.Threading.RateLimiting;
using Booking.Web.Bookings;
using Booking.Web.Data;
using Booking.Web.Email;
using Booking.Web.Owner;
using Booking.Web.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(k => k.AddServerHeader = false);
builder.Services.AddRazorPages(o =>
{
    // Everything under /Owner needs a session that passed two-factor sign-in.
    o.Conventions.AuthorizeFolder("/Owner", OwnerAccess.Policy);
    o.Conventions.AuthorizePage("/Account/Setup");
});
builder.Services.AddOwnerAccess(builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<BookingOptions>().BindConfiguration(BookingOptions.Section)
    .ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<SmtpOptions>().BindConfiguration(SmtpOptions.Section)
    .ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddDbContext<BookingDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Booking")));
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<AppointmentService>();
builder.Services.AddScoped<ScheduleService>();
builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();

if (builder.Configuration["DataProtection:KeyPath"] is { Length: > 0 } keyPath)
{
    builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keyPath));
}

builder.Services.AddRateLimiter(o => o.RejectionStatusCode = StatusCodes.Status429TooManyRequests);
builder.Services.AddOptions<Microsoft.AspNetCore.RateLimiting.RateLimiterOptions>()
    .Configure<IOptions<BookingOptions>>((limiter, booking) =>
        limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            // The signed-in owner works through many forms; everyone else is limited.
            if (!HttpMethods.IsPost(context.Request.Method) || OwnerAccess.IsOwner(context.User))
            {
                return RateLimitPartition.GetNoLimiter("unlimited");
            }

            var area = context.Request.Path.StartsWithSegments("/Account") ? "account" : "booking";
            return RateLimitPartition.GetFixedWindowLimiter(
                $"{area}:{context.Connection.RemoteIpAddress}",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = booking.Value.AttemptsPerTenMinutes,
                    Window = TimeSpan.FromMinutes(10),
                });
        }));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseSecurityHeaders();
app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
    await db.Database.MigrateAsync();

    await OwnerAccess.CreateOwnerAsync(scope.ServiceProvider);

    var options = scope.ServiceProvider.GetRequiredService<IOptions<BookingOptions>>().Value;
    if (options.SeedSampleData)
    {
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        await SampleData.SeedAsync(db, TimeZoneInfo.FindSystemTimeZoneById(options.TimeZone), clock.GetUtcNow());
    }
}

app.Run();

public partial class Program;
