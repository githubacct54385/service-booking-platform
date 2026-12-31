using System.Threading.RateLimiting;
using Booking.Web;
using Booking.Web.Admin;
using Booking.Web.Bookings;
using Booking.Web.Data;
using Booking.Web.Email;
using Booking.Web.Owner;
using Booking.Web.Payments;
using Booking.Web.Pwa;
using Booking.Web.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(k => k.AddServerHeader = false);
builder.Services.AddRazorPages(o =>
{
    // Everything under /Owner needs a session that passed two-factor sign-in.
    o.Conventions.AuthorizeFolder("/Owner", OwnerAccess.Policy);
    o.Conventions.AuthorizeFolder("/Admin", OwnerAccess.AdminPolicy);
    o.Conventions.AuthorizePage("/Account/Setup");
});
builder.Services.AddOwnerAccess(builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<BookingOptions>().BindConfiguration(BookingOptions.Section)
    .ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<SmtpOptions>().BindConfiguration(SmtpOptions.Section)
    .Validate(o => !o.Enabled || !string.IsNullOrWhiteSpace(o.From), "Set Smtp__From when Smtp__Host is set.")
    .ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddSingleton<AppDatabase>();
builder.Services.AddScoped<Tenant>();
// Requests use the restricted role, so the database itself keeps businesses apart.
builder.Services.AddDbContext<BookingDbContext>((services, o) =>
    o.UseNpgsql(services.GetRequiredService<AppDatabase>().Restricted).AddInterceptors(TenantInterceptor.Instance));
builder.Services.AddScoped<AdminService>();
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<OwnerBookingService>();
builder.Services.AddScoped<AppointmentService>();
builder.Services.AddScoped<ScheduleService>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<StaffService>();
builder.Services.AddScoped<DemoOutbox>();
builder.Services.AddScoped<SmtpEmailSender>();
builder.Services.AddScoped<DemoEmailSender>();
builder.Services.AddScoped<IEmailSender>(services =>
    services.GetRequiredService<IOptions<SmtpOptions>>().Value.Enabled
        ? services.GetRequiredService<SmtpEmailSender>()
        : services.GetRequiredService<DemoEmailSender>());

builder.Services.AddKeyStorage(builder.Configuration, builder.Environment.IsProduction());

builder.Services.AddRateLimiter(o => o.RejectionStatusCode = StatusCodes.Status429TooManyRequests);
builder.Services.AddOptions<Microsoft.AspNetCore.RateLimiting.RateLimiterOptions>()
    .Configure<IOptions<BookingOptions>>((limiter, booking) =>
        limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            // The signed-in owner works through many forms; everyone else is limited.
            if (!HttpMethods.IsPost(context.Request.Method) || OwnerAccess.IsSignedIn(context.User))
            {
                return RateLimitPartition.GetNoLimiter("unlimited");
            }

            var area = context.Request.Path.StartsWithSegments("/Account") || context.Request.Path.StartsWithSegments("/invite")
                ? "account" : "booking";
            return RateLimitPartition.GetFixedWindowLimiter(
                $"{area}:{context.Connection.RemoteIpAddress}",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = booking.Value.AttemptsPerTenMinutes,
                    Window = TimeSpan.FromMinutes(10),
                });
        }));

var app = builder.Build();

if (!app.Services.GetRequiredService<IOptions<SmtpOptions>>().Value.Enabled)
{
    app.Logger.LogWarning("No email service is set up (Smtp__Host). Running as a demo: nothing is emailed.");
}

// First, so everything after it sees the real visitor.
app.UseProxyHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseSecurityHeaders();
app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.UseSessionCheck();
app.UseRateLimiter();
app.UseTenant();
app.UseAuthorization();
app.MapStaticAssets();
app.MapWebManifest();
app.MapRazorPages().WithStaticAssets();

// Setting up the database is done as its owner, before any request is served.
await using (var scope = app.Services.CreateAsyncScope())
{
    var database = scope.ServiceProvider.GetRequiredService<AppDatabase>();
    await using var db = new BookingDbContext(
        new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(database.Owner).Options);
    await db.Database.MigrateAsync();
    await DatabaseSetup.PrepareRoleAsync(database);

    var options = scope.ServiceProvider.GetRequiredService<IOptions<BookingOptions>>().Value;
    await DatabaseSetup.NameFirstBusinessAsync(db, options);
    await OwnerAccess.CreateAccountsAsync(scope.ServiceProvider, db, app.Logger);
    if (options.SeedSampleData)
    {
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        await SampleData.SeedAsync(db, clock.GetUtcNow());
    }
}

app.Run();

public partial class Program;
