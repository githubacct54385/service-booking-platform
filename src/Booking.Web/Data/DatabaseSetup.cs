using System.Text.RegularExpressions;
using Booking.Web.Bookings;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Booking.Web.Data;

/// <summary>Run at startup, connected as the owner of the tables.</summary>
public static partial class DatabaseSetup
{
    /// <summary>Creates or updates the restricted role that requests are served as.</summary>
    public static async Task PrepareRoleAsync(AppDatabase database)
    {
        if (!RoleName().IsMatch(database.Role))
        {
            throw new InvalidOperationException("Database__AppRole must be lower case letters, digits and underscores.");
        }

        await using var connection = new NpgsqlConnection(database.Owner);
        await connection.OpenAsync();

        async Task RunAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }

        // Neither part is typed by anyone: the name is checked above and the password is made of hex.
        var role = $"\"{database.Role}\"";
        try
        {
            await RunAsync($"CREATE ROLE {role} LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS PASSWORD '{database.Password}'");
        }
        catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.DuplicateObject or PostgresErrorCodes.UniqueViolation)
        {
            // It exists. Change the password only if it no longer works, which is when the owner's changed.
            if (!await CanSignInAsync(database))
            {
                await RunAsync($"ALTER ROLE {role} LOGIN PASSWORD '{database.Password}'");
            }
        }

        await RunAsync($"""
            GRANT USAGE ON SCHEMA public TO {role};
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO {role};
            GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO {role};
            REVOKE ALL ON "__EFMigrationsHistory" FROM {role};
            REVOKE UPDATE, DELETE ON "AuditEntries" FROM {role};
            """);

        // Better not to start than to serve with the policies switched off.
        await using var check = new NpgsqlCommand(
            "SELECT rolsuper OR rolbypassrls OR pg_has_role(rolname, current_user, 'MEMBER') FROM pg_roles WHERE rolname = @role",
            connection);
        check.Parameters.AddWithValue("role", database.Role);
        if (await check.ExecuteScalarAsync() is not false)
        {
            throw new InvalidOperationException(
                $"The database role {database.Role} could get round row-level security. Use a role of its own.");
        }
    }

    private static async Task<bool> CanSignInAsync(AppDatabase database)
    {
        try
        {
            await using var connection = new NpgsqlConnection(
                new NpgsqlConnectionStringBuilder(database.Restricted) { Pooling = false }.ConnectionString);
            await connection.OpenAsync();
            return true;
        }
        // Hosts don't all report a wrong password the same way, and setting it again does no harm.
        catch (PostgresException)
        {
            return false;
        }
    }

    /// <summary>
    /// The migration makes a first business to hold what was there before, but can't read settings.
    /// This gives it the shop's name and time zone the first time.
    /// </summary>
    public static async Task NameFirstBusinessAsync(BookingDbContext db, BookingOptions options)
    {
        var unnamed = await db.Businesses.SingleOrDefaultAsync(b => b.Name == "");
        if (unnamed is null)
        {
            return;
        }

        unnamed.Name = options.ShopName;
        unnamed.TimeZone = options.TimeZone;
        unnamed.Slug = Slugs.From(options.ShopName) is { Length: >= 2 } slug ? slug : "shop";
        await db.SaveChangesAsync();
    }

    [GeneratedRegex("^[a-z_][a-z0-9_]{0,62}$")]
    private static partial Regex RoleName();
}
