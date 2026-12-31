using Microsoft.AspNetCore.Identity;

namespace Booking.Web.Data;

/// <summary>A row that belongs to one business. The database only shows it to that business.</summary>
public interface IBusinessOwned
{
    int BusinessId { get; set; }
}

/// <summary>A business using the site. Its pages live under /b/{Slug}.</summary>
public class Business
{
    public const int MaxNameLength = 30;
    public const int MaxSlugLength = 40;

    public int Id { get; set; }
    public required string Slug { get; set; }
    public required string Name { get; set; }
    public required string TimeZone { get; set; }
    /// <summary>A paused business takes no new bookings.</summary>
    public bool Paused { get; set; }
}

/// <summary>Someone who can sign in: a business's owner, or an admin who belongs to no business.</summary>
public class Login : IdentityUser
{
    public int? BusinessId { get; set; }
    public bool IsAdmin { get; set; }
    /// <summary>Set when an admin removes an owner. A removed account can't be used.</summary>
    public DateTimeOffset? RemovedAt { get; set; }
}

/// <summary>A one-time link that lets an owner set their password.</summary>
public class Invite
{
    public int Id { get; set; }
    public int BusinessId { get; set; }
    public required string Email { get; set; }
    /// <summary>SHA-256 of the token in the link. The token itself is never stored.</summary>
    public required string TokenHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

/// <summary>What an admin did to a business. The app can add to this but not change it.</summary>
public class AuditEntry
{
    public int Id { get; set; }
    public int BusinessId { get; set; }
    public DateTimeOffset At { get; set; }
    public required string Who { get; set; }
    public required string Action { get; set; }
}

public class Service : IBusinessOwned
{
    public int Id { get; set; }
    public int BusinessId { get; set; }
    public required string Name { get; set; }
    public int DurationMinutes { get; set; }
    /// <summary>Retired services keep their history but can no longer be booked.</summary>
    public bool Retired { get; set; }
    /// <summary>In dollars. Null means the shop has not set one.</summary>
    public decimal? Price { get; set; }
}

/// <summary>Someone who takes appointments. They don't sign in: the owner manages their times.</summary>
public class Staff : IBusinessOwned
{
    public const int MaxNameLength = 40;

    public int Id { get; set; }
    public int BusinessId { get; set; }
    public required string Name { get; set; }
    /// <summary>Removed people are kept so past appointments still say who did them.</summary>
    public bool Removed { get; set; }
}

public class Slot : IBusinessOwned
{
    public int Id { get; set; }
    public int BusinessId { get; set; }
    public int StaffId { get; set; }
    public Staff Staff { get; set; } = null!;
    public int ServiceId { get; set; }
    public Service Service { get; set; } = null!;
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    /// <summary>Removed times are kept so past appointments still make sense.</summary>
    public DateTimeOffset? RemovedAt { get; set; }
    public List<Appointment> Appointments { get; set; } = [];
}

public enum AppointmentStatus
{
    Pending = 0,
    Confirmed = 1,
    Expired = 2,
    Cancelled = 3,
}

public class Appointment : IBusinessOwned
{
    public int Id { get; set; }
    public int BusinessId { get; set; }
    public int SlotId { get; set; }
    public Slot Slot { get; set; } = null!;
    public required string CustomerName { get; set; }
    public required string CustomerEmail { get; set; }
    /// <summary>SHA-256 of the emailed token. The token itself is never stored.</summary>
    public required string TokenHash { get; set; }
    /// <summary>Random id from the booking form, so a repeated submit is recognised.</summary>
    public Guid SubmissionId { get; set; }
    public AppointmentStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset HoldExpiresAt { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }

    /// <summary>The price when it was booked, so a later price change doesn't move the goalposts.</summary>
    public decimal? Price { get; set; }
    /// <summary>The note the customer puts on their payment, so the owner can match it.</summary>
    public string PaymentCode { get; set; } = Payments.Money.NewCode();
    /// <summary>Set only by the owner, who checks for the money themselves.</summary>
    public DateTimeOffset? PaidAt { get; set; }
    public decimal? PaidAmount { get; set; }
    public DateTimeOffset? RefundedAt { get; set; }

    /// <summary>Set by the owner once the time has started. Null means not marked.</summary>
    public bool? Attended { get; set; }
}

/// <summary>Settings the owner changes in the app. There is at most one row for each business.</summary>
public class ShopSettings : IBusinessOwned
{
    public int Id { get; set; }
    public int BusinessId { get; set; }
    public string? VenmoUsername { get; set; }
}

public enum Actor
{
    Customer,
    Owner,
}

/// <summary>Who changed an appointment and when.</summary>
public class AppointmentEvent : IBusinessOwned
{
    public int Id { get; set; }
    public int BusinessId { get; set; }
    public int AppointmentId { get; set; }
    public DateTimeOffset At { get; set; }
    public Actor Actor { get; set; }
    public required string Action { get; set; }
}
