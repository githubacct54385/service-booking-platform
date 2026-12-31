using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Booking.Web.Data;

public class BookingDbContext(DbContextOptions<BookingDbContext> options, Tenant? tenant = null)
    : IdentityUserContext<Login>(options), IDataProtectionKeyContext
{
    public const string OneActiveAppointmentPerSlot = "IX_Appointments_SlotId_Active";

    /// <summary>Null outside a request. Then the connection says nothing about a business.</summary>
    public Tenant? Tenant => tenant;

    public DbSet<Business> Businesses => Set<Business>();
    public DbSet<Invite> Invites => Set<Invite>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<Service> Services => Set<Service>();
    public DbSet<Staff> Staff => Set<Staff>();
    public DbSet<Slot> Slots => Set<Slot>();
    public DbSet<Appointment> Appointments => Set<Appointment>();

    public DbSet<AppointmentEvent> AppointmentEvents => Set<AppointmentEvent>();

    public DbSet<ShopSettings> ShopSettings => Set<ShopSettings>();

    /// <summary>Keys that protect sign-in cookies and forms, so they survive a restart on any host.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Stamp();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Stamp();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    // New rows belong to the business being served. The policies refuse any other.
    private void Stamp()
    {
        if (tenant?.Id is not { } id)
        {
            return;
        }

        foreach (var entry in ChangeTracker.Entries<IBusinessOwned>())
        {
            if (entry.State == EntityState.Added && entry.Entity.BusinessId == 0)
            {
                entry.Entity.BusinessId = id;
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<Business>(b =>
        {
            b.Property(x => x.Name).HasMaxLength(Business.MaxNameLength);
            b.Property(x => x.Slug).HasMaxLength(Business.MaxSlugLength);
            b.Property(x => x.TimeZone).HasMaxLength(64);
            b.HasIndex(x => x.Slug).IsUnique();
        });
        model.Entity<Login>(a =>
        {
            a.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId);
            // A business has one owner at a time. Removed ones are kept.
            a.HasIndex(x => x.BusinessId).IsUnique().HasFilter("\"RemovedAt\" IS NULL");
        });
        model.Entity<Invite>(i =>
        {
            i.Property(x => x.Email).HasMaxLength(254);
            i.Property(x => x.TokenHash).HasMaxLength(64);
            i.HasIndex(x => x.TokenHash).IsUnique();
            i.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId);
        });
        model.Entity<AuditEntry>(a =>
        {
            a.Property(x => x.Who).HasMaxLength(254);
            a.Property(x => x.Action).HasMaxLength(200);
            a.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId);
        });

        model.Entity<AppointmentEvent>().Property(e => e.Action).HasMaxLength(200);
        model.Entity<Staff>().Property(s => s.Name).HasMaxLength(Data.Staff.MaxNameLength);
        model.Entity<Service>().Property(s => s.Name).HasMaxLength(100);
        model.Entity<Service>().Property(s => s.Price).HasPrecision(8, 2);
        model.Entity<ShopSettings>().Property(s => s.VenmoUsername).HasMaxLength(30);
        model.Entity<ShopSettings>().HasIndex(s => s.BusinessId).IsUnique();

        // Every link between two rows includes the business, so one business can't point at another's.
        // The database checks foreign keys without applying row-level security, so this has to.
        model.Entity<Service>().HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId);
        model.Entity<Staff>().HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId);
        model.Entity<ShopSettings>().HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId);
        model.Entity<Slot>(s =>
        {
            s.HasOne(x => x.Service).WithMany().HasForeignKey(x => new { x.BusinessId, x.ServiceId })
                .HasPrincipalKey(x => new { x.BusinessId, x.Id });
            s.HasOne(x => x.Staff).WithMany().HasForeignKey(x => new { x.BusinessId, x.StaffId })
                .HasPrincipalKey(x => new { x.BusinessId, x.Id });
        });
        model.Entity<AppointmentEvent>().HasOne<Appointment>().WithMany()
            .HasForeignKey(e => new { e.BusinessId, e.AppointmentId })
            .HasPrincipalKey(a => new { a.BusinessId, a.Id });

        model.Entity<Appointment>(a =>
        {
            a.HasOne(x => x.Slot).WithMany(s => s.Appointments).HasForeignKey(x => new { x.BusinessId, x.SlotId })
                .HasPrincipalKey(s => new { s.BusinessId, s.Id });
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
