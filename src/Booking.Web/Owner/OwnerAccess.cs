using System.Security.Claims;
using Booking.Web.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Booking.Web.Owner;

/// <summary>
/// Owners and admins. There is no public registration: owners come in through an invite an admin
/// makes, and admins (and the first business's owner) from configuration.
/// </summary>
public static class OwnerAccess
{
    public const string Policy = "Owner";
    public const string AdminPolicy = "Admin";
    public const string BusinessClaim = "business";
    public const string AdminClaim = "admin";

    public static bool IsSignedIn(ClaimsPrincipal user) => user.HasClaim("amr", "mfa");

    public static int? BusinessOf(ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(BusinessClaim), out var id) ? id : null;

    public static void AddOwnerAccess(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.AddIdentityCore<Login>(o =>
            {
                o.Password.RequiredLength = 12;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                o.User.RequireUniqueEmail = true;
            })
            .AddEntityFrameworkStores<BookingDbContext>()
            .AddSignInManager<AccountSignInManager>()
            .AddClaimsPrincipalFactory<AccountClaims>()
            .AddDefaultTokenProviders();

        services.AddAuthorizationBuilder()
            .AddPolicy(Policy, p => p.RequireClaim("amr", "mfa").RequireClaim(BusinessClaim))
            .AddPolicy(AdminPolicy, p => p.RequireClaim("amr", "mfa").RequireClaim(AdminClaim));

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

    /// <summary>
    /// Checks the account behind a session on every request to a signed-in page, so removing an
    /// owner or resetting them takes effect at once and not at the next periodic check.
    /// </summary>
    public static void UseSessionCheck(this WebApplication app) =>
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            if (context.User.Identity?.IsAuthenticated == true &&
                (path.StartsWithSegments("/Owner") || path.StartsWithSegments("/Admin") || path.StartsWithSegments("/Account")))
            {
                var users = context.RequestServices.GetRequiredService<UserManager<Login>>();
                var account = await users.GetUserAsync(context.User);
                if (account is null || account.RemovedAt is not null ||
                    context.User.FindFirstValue(users.Options.ClaimsIdentity.SecurityStampClaimType) != account.SecurityStamp)
                {
                    await context.SignOutAsync(IdentityConstants.ApplicationScheme);
                    context.User = new ClaimsPrincipal(new ClaimsIdentity());
                }
            }

            await next(context);
        });

    /// <summary>
    /// Creates the accounts named in configuration, on start. Owner: the first business's, if nobody
    /// owns anything yet. Admin: one for that address, if there is no account with it.
    /// </summary>
    public static async Task CreateAccountsAsync(IServiceProvider services, BookingDbContext db, ILogger logger)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        var options = services.GetRequiredService<IOptions<IdentityOptions>>();

        async Task CreateAsync(string section, bool admin, int? business)
        {
            var email = configuration[$"{section}:Email"]?.Trim();
            var password = configuration[$"{section}:Password"];
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
            {
                return;
            }

            // Built on the owner's connection, which startup uses for everything.
            using var users = new UserManager<Login>(
                new Microsoft.AspNetCore.Identity.EntityFrameworkCore.UserOnlyStore<Login, BookingDbContext>(db),
                options, new PasswordHasher<Login>(), [new UserValidator<Login>()], [new PasswordValidator<Login>()],
                new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(), services,
                services.GetRequiredService<ILogger<UserManager<Login>>>());
            if (await users.FindByEmailAsync(email) is { } existing)
            {
                if (existing.IsAdmin != admin)
                {
                    logger.LogError("No {Section} account was made: that address already has another account.", section);
                }

                return;
            }

            var result = await users.CreateAsync(
                new Login { UserName = email, Email = email, IsAdmin = admin, BusinessId = business }, password);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not create the {section.ToLowerInvariant()}: " +
                    string.Join(" ", result.Errors.Select(e => e.Description)));
            }
        }

        if (!await db.Users.AnyAsync(u => !u.IsAdmin))
        {
            var first = await db.Businesses.OrderBy(b => b.Id).Select(b => b.Id).FirstAsync();
            await CreateAsync("Owner", admin: false, first);
        }

        await CreateAsync("Admin", admin: true, business: null);
    }
}

/// <summary>A removed account can't sign in.</summary>
public class AccountSignInManager(
    UserManager<Login> users,
    IHttpContextAccessor context,
    IUserClaimsPrincipalFactory<Login> claims,
    IOptions<IdentityOptions> options,
    ILogger<SignInManager<Login>> logger,
    IAuthenticationSchemeProvider schemes,
    IUserConfirmation<Login> confirmation)
    : SignInManager<Login>(users, context, claims, options, logger, schemes, confirmation)
{
    public override async Task<bool> CanSignInAsync(Login user) =>
        user.RemovedAt is null && await base.CanSignInAsync(user);
}

/// <summary>Records in the session which business an owner runs, or that this is an admin.</summary>
public class AccountClaims(UserManager<Login> users, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<Login>(users, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(Login user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        if (user.IsAdmin)
        {
            identity.AddClaim(new Claim(OwnerAccess.AdminClaim, "yes"));
        }
        else if (user.BusinessId is { } business)
        {
            identity.AddClaim(new Claim(OwnerAccess.BusinessClaim,
                business.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        return identity;
    }
}
