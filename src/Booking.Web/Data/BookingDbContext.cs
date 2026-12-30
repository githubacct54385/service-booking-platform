using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Booking.Web.Data;

public class BookingDbContext(DbContextOptions<BookingDbContext> options) : IdentityUserContext<IdentityUser>(options), IDataProtectionKeyContext
{
    public const string OneActiveAppointmentPerSlot = "IX_Appointments_SlotId_Active";

    public DbSet<Service> Services => Set<Service>();
    public DbSet<Staff> Staff => Set<Staff>();
    public DbSet<Slot> Slots => Set<Slot>();
    public DbSet<Appointment> Appointments => Set<Appointment>();

    public DbSet<AppointmentEvent> AppointmentEvents => Set<AppointmentEvent>();

    public DbSet<ShopSettings> ShopSettings => Set<ShopSettings>();

    /// <summary>Keys that protect sign-in cookies and forms, so they survive a restart on any host.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<AppointmentEvent>().Property(e => e.Action).HasMaxLength(200);
        model.Entity<AppointmentEvent>().HasOne<Appointment>().WithMany().HasForeignKey(e => e.AppointmentId);
        model.Entity<Staff>().Property(s => s.Name).HasMaxLength(Data.Staff.MaxNameLength);
        model.Entity<Service>().Property(s => s.Name).HasMaxLength(100);
        model.Entity<Service>().Property(s => s.Price).HasPrecision(8, 2);
        model.Entity<ShopSettings>().Property(s => s.VenmoUsername).HasMaxLength(30);

        model.Entity<Appointment>(a =>
        {
            a.Property(x => x.CustomerName).HasMaxLength(100);
            a.Property(x => x.CustomerEmail).HasMaxLength(254);
            a.Property(x => x.TokenHash).HasMaxLength(64);
            a.Property(x => x.PaymentCode).HasMaxLength(6);
            a.Property(x => x.Price).HasPrecision(8, 2);
            a.Property(x => x.PaidAmount).HasPrecision(8, 2);
            a.HasIndex(x => x.TokenHash).IsUnique();
            // The database, not application code, is what prevents double booking.
            a.HasIndex(x => x.SlotId)
                .IsUnique()
                .HasDatabaseName(OneActiveAppointmentPerSlot)
                .HasFilter($"\"Status\" IN ({(int)AppointmentStatus.Pending}, {(int)AppointmentStatus.Confirmed})");
        });
    }
}
