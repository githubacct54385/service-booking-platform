using System.Net;
using Booking.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Booking.Tests;

/// <summary>One business must never see or change another's data.</summary>
public class IsolationTests(Postgres postgres)
{
    private static readonly string[] Tables = ["Services", "Staff", "Slots", "Appointments", "AppointmentEvents", "ShopSettings"];

    /// <summary>A connection as the app makes them: the restricted role, told which business it is for.</summary>
    private static async Task<NpgsqlConnection> AsAppAsync(BookingApp app, int? business, bool admin = false)
    {
        var database = (AppDatabase)app.Services.GetService(typeof(AppDatabase))!;
        var connection = new NpgsqlConnection(database.Restricted);
        await connection.OpenAsync();
        await RunAsync(connection,
            $"SELECT set_config('app.business_id', '{business}', false), set_config('app.admin', '{(admin ? "on" : "")}', false)");
        return connection;
    }

    private static async Task<int> RunAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<(BookingApp App, int Mine, int Theirs, int TheirSlot, int TheirAppointment)> TwoBusinessesAsync(
        Postgres postgres)
    {
        var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var form = await owner.Client.FillAsync("Owner/Payments", ("username", "sample-barber"), ("code", Totp.Code(owner.Key)));
        await owner.Client.PostAsync("Owner/Payments?handler=Save", form);
        await app.BookedAsync();
        var mine = await app.QueryAsync(db => db.Businesses.Where(b => b.Slug == BookingApp.Shop).Select(b => b.Id).SingleAsync());
        var other = await app.OtherBusinessAsync(await app.SignedInAdminAsync());
        await app.QueryAsync(db =>
        {
            db.ShopSettings.Add(new ShopSettings { BusinessId = other.BusinessId, VenmoUsername = "other-cuts" });
            return db.SaveChangesAsync();
        });
        return (app, mine, other.BusinessId, other.SlotId, other.AppointmentId);
    }

    [Fact]
    public async Task The_app_sets_itself_up_as_a_database_owner_that_is_not_a_superuser()
    {
        // As on a hosted database: the app's account owns its database and may make roles, no more.
        var server = new NpgsqlConnectionStringBuilder(postgres.NewDatabase());
        var id = Guid.NewGuid().ToString("N");
        var (name, secret) = ($"hosted_{id}", $"Aa1!{Guid.NewGuid():N}");
        var database = server.Database;
        await using (var setup = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server.ConnectionString) { Database = "postgres" }.ConnectionString))
        {
            await setup.OpenAsync();
            await RunAsync(setup, $"CREATE ROLE {name} LOGIN CREATEROLE PASSWORD '{secret}'");
            await RunAsync(setup, $"CREATE DATABASE {database} OWNER {name}");
        }

        server.Username = name;
        server.Password = secret;
        var role = new Dictionary<string, string> { ["Database:AppRole"] = $"app_{id}" };
        using (var app = new BookingApp(postgres, database: server.ConnectionString, settings: role))
        {
            Assert.Contains("Your Shop", await app.Browser().GetStringAsync(BookingApp.Home));
        }

        // The owner's password changes, and the app's role follows on the next start.
        server.Password = $"Aa1!{Guid.NewGuid():N}";
        await using (var change = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server.ConnectionString) { Password = secret }.ConnectionString))
        {
            await change.OpenAsync();
            await RunAsync(change, $"ALTER ROLE {name} PASSWORD '{server.Password}'");
        }

        using var again = new BookingApp(postgres, database: server.ConnectionString, settings: role);
        Assert.Contains("Your Shop", await again.Browser().GetStringAsync(BookingApp.Home));
    }

    [Fact]
    public void A_pooled_database_address_is_refused()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Booking"] = "Host=ep-sample-123-pooler.example.invalid;Database=booking;Username=owner",
        }).Build();

        Assert.Throws<InvalidOperationException>(() => new AppDatabase(configuration));
    }

    [Fact]
    public async Task The_database_shows_a_connection_only_its_own_business()
    {
        var (app, mine, theirs, _, _) = await TwoBusinessesAsync(postgres);
        using var _ = app;
        await using var connection = await AsAppAsync(app, mine);
        await using var nobody = await AsAppAsync(app, null);

        foreach (var table in Tables)
        {
            Assert.True(await CountAsync(connection, $"SELECT count(*) FROM \"{table}\"") > 0, table);
            Assert.Equal(0, await CountAsync(connection, $"SELECT count(*) FROM \"{table}\" WHERE \"BusinessId\" = {theirs}"));
            Assert.Equal(0, await CountAsync(nobody, $"SELECT count(*) FROM \"{table}\""));
        }
    }

    [Fact]
    public async Task The_database_refuses_to_change_or_delete_another_businesses_rows()
    {
        var (app, mine, theirs, _, _) = await TwoBusinessesAsync(postgres);
        using var _ = app;
        await using var connection = await AsAppAsync(app, mine);

        foreach (var table in Tables)
        {
            Assert.Equal(0, await RunAsync(connection, $"UPDATE \"{table}\" SET \"BusinessId\" = \"BusinessId\" WHERE \"BusinessId\" = {theirs}"));
            Assert.Equal(0, await RunAsync(connection, $"DELETE FROM \"{table}\" WHERE \"BusinessId\" = {theirs}"));
            // Nor can a row be given away.
            var moved = await Assert.ThrowsAsync<PostgresException>(() =>
                RunAsync(connection, $"UPDATE \"{table}\" SET \"BusinessId\" = {theirs}"));
            Assert.Contains(moved.SqlState, new[] { PostgresErrorCodes.InsufficientPrivilege, PostgresErrorCodes.UniqueViolation, PostgresErrorCodes.ForeignKeyViolation });
        }

        var added = await Assert.ThrowsAsync<PostgresException>(() =>
            RunAsync(connection, $"INSERT INTO \"Staff\" (\"BusinessId\", \"Name\", \"Removed\") VALUES ({theirs}, 'Mallory', false)"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, added.SqlState);
    }

    [Fact]
    public async Task A_row_cannot_point_at_another_businesses_row()
    {
        var (app, mine, _, theirSlot, theirAppointment) = await TwoBusinessesAsync(postgres);
        using var _ = app;
        await using var connection = await AsAppAsync(app, mine);

        foreach (var sql in new[]
        {
            $"INSERT INTO \"Appointments\" (\"BusinessId\", \"SlotId\", \"CustomerName\", \"CustomerEmail\", \"TokenHash\", \"SubmissionId\", \"Status\", \"CreatedAt\", \"HoldExpiresAt\", \"PaymentCode\") VALUES ({mine}, {theirSlot}, 'x', 'x@example.com', 'x', gen_random_uuid(), 2, now(), now(), 'x')",
            $"INSERT INTO \"AppointmentEvents\" (\"BusinessId\", \"AppointmentId\", \"At\", \"Actor\", \"Action\") VALUES ({mine}, {theirAppointment}, now(), 1, 'x')",
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(connection, sql));
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, refused.SqlState);
        }
    }

    [Fact]
    public async Task An_admin_connection_reads_the_setup_but_no_appointments_and_changes_nothing()
    {
        var (app, _, theirs, _, _) = await TwoBusinessesAsync(postgres);
        using var _ = app;
        await using var admin = await AsAppAsync(app, theirs, admin: true);

        Assert.Equal(1, await CountAsync(admin, "SELECT count(*) FROM \"Services\""));
        Assert.Equal(0, await CountAsync(admin, "SELECT count(*) FROM \"Appointments\""));
        Assert.Equal(0, await CountAsync(admin, "SELECT count(*) FROM \"AppointmentEvents\""));
        Assert.Equal(0, await RunAsync(admin, "UPDATE \"Services\" SET \"Name\" = 'changed'"));
        Assert.Equal(0, await RunAsync(admin, "DELETE FROM \"Staff\""));
    }

    [Fact]
    public async Task The_record_of_admin_actions_cannot_be_rewritten()
    {
        using var app = new BookingApp(postgres);
        _ = app.Services;
        await using var connection = await AsAppAsync(app, null);

        foreach (var sql in new[] { "UPDATE \"AuditEntries\" SET \"Who\" = 'x'", "DELETE FROM \"AuditEntries\"" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(connection, sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }
    }

    [Fact]
    public async Task An_owner_cannot_reach_another_businesses_appointment_by_its_number()
    {
        var (app, _, theirs, theirSlot, theirAppointment) = await TwoBusinessesAsync(postgres);
        using var _ = app;
        var client = app.Browser();
        await client.SignInAsync(app.OwnerPassword);
        var key = await app.QueryAsync(db => db.UserTokens
            .Where(t => t.Name == "AuthenticatorKey" && db.Users.Any(u => u.Id == t.UserId && u.Email == BookingApp.OwnerEmail))
            .Select(t => t.Value!).SingleAsync());
        await client.SubmitAsync("Account/TwoFactor", ("Code", Totp.Code(key)));

        var seen = await client.GetAsync($"Owner/Appointment/{theirAppointment}");
        var form = await client.FillAsync("Owner/Staff");
        await client.PostAsync($"Owner/Appointment/{theirAppointment}?handler=Cancel", form);
        await client.PostAsync($"Owner/Schedule?handler=RemoveSlot&id={theirSlot}", form);

        Assert.Equal(HttpStatusCode.NotFound, seen.StatusCode);
        Assert.Equal(AppointmentStatus.Confirmed, (await app.AppointmentAsync(theirAppointment)).Status);
        Assert.Null(await app.QueryAsync(db => db.Slots.Where(s => s.Id == theirSlot).Select(s => s.RemovedAt).SingleAsync()));
        foreach (var url in new[] { "Owner", "Owner/Past", "Owner/Schedule", "Owner/Schedule?view=services", "Owner/Staff", "Owner/Payments" })
        {
            var page = await client.GetStringAsync(url);
            Assert.DoesNotContain("Private Person", page);
            Assert.DoesNotContain("Secret shave", page);
            Assert.DoesNotContain("other-cuts", page);
        }
    }

    [Fact]
    public async Task A_customer_link_and_time_work_only_at_their_own_business()
    {
        using var app = new BookingApp(postgres);
        var (slot, token, _) = await app.BookedAsync();
        var other = await app.OtherBusinessAsync(await app.SignedInAdminAsync());
        var visitor = app.Browser();

        Assert.Contains("no longer works", await visitor.GetStringAsync($"b/other-cuts/Bookings/Manage/{token}"));
        Assert.Contains("no longer works", await visitor.GetStringAsync($"b/{BookingApp.Shop}/Bookings/Manage/{other.Token}"));
        Assert.Contains("no longer available", await visitor.GetStringAsync($"b/other-cuts/Bookings/New/{slot}"));
        Assert.DoesNotContain("Secret shave", await visitor.GetStringAsync(BookingApp.Home));
        Assert.Contains("Secret shave", await visitor.GetStringAsync($"b/other-cuts/Bookings/Manage/{other.Token}"));
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("b/no-such-shop")).StatusCode);
    }
}
