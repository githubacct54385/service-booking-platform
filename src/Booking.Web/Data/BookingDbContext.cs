using Microsoft.EntityFrameworkCore;

namespace Booking.Web.Data;

public class BookingDbContext(DbContextOptions<BookingDbContext> options) : DbContext(options)
{
    public const string OneActiveAppointmentPerSlot = "IX_Appointments_SlotId_Active";

    public DbSet<Service> Services => Set<Service>();
    public DbSet<Slot> Slots => Set<Slot>();
    public DbSet<Appointment> Appointments => Set<Appointment>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Service>().Property(s => s.Name).HasMaxLength(100);

        model.Entity<Appointment>(a =>
        {
            a.Property(x => x.CustomerName).HasMaxLength(100);
            a.Property(x => x.CustomerEmail).HasMaxLength(254);
            a.Property(x => x.TokenHash).HasMaxLength(64);
            a.HasIndex(x => x.TokenHash).IsUnique();
            // The database, not application code, is what prevents double booking.
            a.HasIndex(x => x.SlotId)
                .IsUnique()
                .HasDatabaseName(OneActiveAppointmentPerSlot)
                .HasFilter($"\"Status\" IN ({(int)AppointmentStatus.Pending}, {(int)AppointmentStatus.Confirmed})");
        });
    }
}
