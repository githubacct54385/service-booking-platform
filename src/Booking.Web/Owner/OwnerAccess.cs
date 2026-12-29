using System.Security.Claims;
using Booking.Web.Data;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace Booking.Web.Owner;

/// <summary>The single owner account. There is no public registration.</summary>
public static class OwnerAccess
{
    public const string Policy = "Owner";

    public static bool IsOwner(ClaimsPrincipal user) => user.HasClaim("amr", "mfa");

    public static void AddOwnerAccess(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.AddIdentityCore<IdentityUser>(o =>
            {
                o.Password.RequiredLength = 12;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                o.User.RequireUniqueEmail = true;
            })
            .AddEntityFrameworkStores<BookingDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        services.AddAuthorizationBuilder().AddPolicy(Policy, p => p.RequireClaim("amr", "mfa"));

        // Only plain http on your own machine gets a cookie without the Secure flag.
        var local = configuration["Booking:PublicUrl"]?.StartsWith("http://localhost", StringComparison.Ordinal) == true;
        services.ConfigureApplicationCookie(o =>
        {
            o.LoginPath = "/Account/SignIn";
            o.AccessDeniedPath = "/Account/Setup";
            o.ExpireTimeSpan = TimeSpan.FromHours(8);
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = local ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        });

        services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, o =>
        {
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = local ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        });

        // The periodic re-check of the session must not forget that two-factor was passed.
        services.Configure<SecurityStampValidatorOptions>(o => o.OnRefreshingPrincipal = context =>
        {
            if (context.CurrentPrincipal?.FindFirst("amr") is { } method &&
                context.NewPrincipal?.Identity is ClaimsIdentity identity && !identity.HasClaim("amr", method.Value))
            {
                identity.AddClaim(method.Clone());
            }

            return Task.CompletedTask;
        });
    }

    /// <summary>Creates the owner from configuration on first start. Does nothing once an account exists.</summary>
    public static async Task CreateOwnerAsync(IServiceProvider services)
    {
        var users = services.GetRequiredService<UserManager<IdentityUser>>();
        var configuration = services.GetRequiredService<IConfiguration>();
        var email = configuration["Owner:Email"];
        var password = configuration["Owner:Password"];
        if (users.Users.Any() || string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            return;
        }

        var result = await users.CreateAsync(new IdentityUser { UserName = email, Email = email }, password);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                "Could not create the owner: " + string.Join(" ", result.Errors.Select(e => e.Description)));
        }
    }
}
