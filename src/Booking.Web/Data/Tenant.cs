using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Booking.Web.Data;

/// <summary>Which business this request is about. The database is told, and shows nothing else.</summary>
public class Tenant
{
    public Business? Business { get; private set; }

    /// <summary>An admin may look at a business's setup, but not change it or see its bookings.</summary>
    public bool Admin { get; private set; }

    public int? Id => Business?.Id;

    /// <summary>The business, on pages that only exist for one.</summary>
    public Business Current => Business ?? throw new InvalidOperationException("This page has no business.");

    public void Use(Business business)
    {
        Business = business;
        Admin = false;
    }

    public void UseAsAdmin(Business business)
    {
        Business = business;
        Admin = true;
    }
}

/// <summary>Tells each database connection, as it opens, what the row-level security policies may show.</summary>
public class TenantInterceptor : DbConnectionInterceptor
{
    public static readonly TenantInterceptor Instance = new();

    public override async Task ConnectionOpenedAsync(
        DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var command = Command(connection, eventData);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = Command(connection, eventData);
        command.ExecuteNonQuery();
    }

    // Set on every open, including to "nothing", because pooled connections are reused.
    private static DbCommand Command(DbConnection connection, ConnectionEndEventData eventData)
    {
        var tenant = (eventData.Context as BookingDbContext)?.Tenant;
        var command = connection.CreateCommand();
        command.CommandText = "SELECT set_config('app.business_id', @business, false), set_config('app.admin', @admin, false)";
        Add(command, "business", tenant?.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "");
        Add(command, "admin", tenant?.Admin == true ? "on" : "");
        return command;
    }

    private static void Add(DbCommand command, string name, string value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
