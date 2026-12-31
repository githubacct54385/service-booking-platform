using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace Booking.Web.Data;

/// <summary>
/// The two ways into the database. The owner of the tables, named by ConnectionStrings:Booking, sets
/// them up at startup. Requests are served as a second, restricted role, which row-level security
/// applies to. Its password is worked out from the owner's, so there is no extra secret to keep.
/// </summary>
public class AppDatabase
{
    public AppDatabase(IConfiguration configuration)
    {
        Owner = configuration.GetConnectionString("Booking") ?? "";
        Role = configuration["Database:AppRole"] is { Length: > 0 } role ? role : "booking_app";

        var builder = new NpgsqlConnectionStringBuilder(Owner);
        // Each connection is told which business it is serving. A pooler that shares server connections
        // between clients, as Neon's "-pooler" addresses do, would let that carry over to someone else.
        if (builder.Host?.Contains("-pooler.", StringComparison.OrdinalIgnoreCase) == true)
        {
            throw new InvalidOperationException(
                "ConnectionStrings__Booking points at a connection pooler. Use the direct address (without -pooler).");
        }

        var ownerPassword = builder.Password ?? configuration["PGPASSWORD"] ?? Environment.GetEnvironmentVariable("PGPASSWORD") ?? "";
        // The fixed start satisfies hosts that insist on each kind of character.
        Password = "Aa1!" + Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(ownerPassword), Encoding.UTF8.GetBytes($"booking app role {Role}")));
        builder.Username = Role;
        builder.Password = Password;
        Restricted = builder.ConnectionString;
    }

    public string Owner { get; }
    public string Restricted { get; }
    public string Role { get; }
    public string Password { get; }
}
