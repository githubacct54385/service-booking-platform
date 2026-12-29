namespace Booking.Web.Data;

public class Service
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public int DurationMinutes { get; set; }
}

public class Slot
{
    public int Id { get; set; }
    public int ServiceId { get; set; }
    public Service Service { get; set; } = null!;
    public DateTimeOffset StartsAt { get; set; }
    public List<Appointment> Appointments { get; set; } = [];
}

public enum AppointmentStatus
{
    Pending = 0,
    Confirmed = 1,
    Expired = 2,
    Cancelled = 3,
}

public class Appointment
{
    public int Id { get; set; }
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
}
