using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NeighborParking.Api.Common;
using NeighborParking.Api.Domain;

namespace NeighborParking.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Community> Communities => Set<Community>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<ParkingSlot> ParkingSlots => Set<ParkingSlot>();
    public DbSet<Occupancy> Occupancies => Set<Occupancy>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<MembershipRole>().HaveConversion<EnumTextConverter<MembershipRole>>().HaveMaxLength(16);
        builder.Properties<MembershipStatus>().HaveConversion<EnumTextConverter<MembershipStatus>>().HaveMaxLength(16);
        builder.Properties<CommunityStatus>().HaveConversion<EnumTextConverter<CommunityStatus>>().HaveMaxLength(16);
        builder.Properties<SlotStatus>().HaveConversion<EnumTextConverter<SlotStatus>>().HaveMaxLength(16);
        builder.Properties<CheckInType>().HaveConversion<EnumTextConverter<CheckInType>>().HaveMaxLength(24);
        builder.Properties<CheckoutType>().HaveConversion<EnumTextConverter<CheckoutType>>().HaveMaxLength(24);
        builder.Properties<VehicleType>().HaveConversion<EnumTextConverter<VehicleType>>().HaveMaxLength(16);
        builder.Properties<JoinPolicy>().HaveConversion<EnumTextConverter<JoinPolicy>>().HaveMaxLength(16);
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>(e =>
        {
            e.ToTable("users", t => t.HasCheckConstraint("ck_users_vehicle_type", InList("vehicle_type", EnumText<VehicleType>.AllText)));
            e.Property(x => x.FullName).HasMaxLength(120);
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.NormalizedEmail).HasMaxLength(254);
            e.Property(x => x.PasswordHash).HasMaxLength(255);
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.VehicleName).HasMaxLength(80);
            e.Property(x => x.LicensePlate).HasMaxLength(20);
            e.HasIndex(x => x.NormalizedEmail).IsUnique();
        });

        model.Entity<Session>(e =>
        {
            e.ToTable("sessions");
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.UserAgent).HasMaxLength(256);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => x.ExpiresAt);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<Community>(e =>
        {
            e.ToTable("communities", t =>
            {
                t.HasCheckConstraint("ck_communities_grid_rows", "grid_rows BETWEEN 1 AND 50");
                t.HasCheckConstraint("ck_communities_grid_cols", "grid_cols BETWEEN 1 AND 50");
                t.HasCheckConstraint("ck_communities_layout_version", "layout_version >= 1");
                t.HasCheckConstraint("ck_communities_status", InList("status", EnumText<CommunityStatus>.AllText));
                t.HasCheckConstraint("ck_communities_join_policy", InList("join_policy", EnumText<JoinPolicy>.AllText));
            });
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Code).HasMaxLength(12);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Address).HasMaxLength(200);
            e.Property(x => x.LayoutJson).HasColumnType("jsonb");
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.Name);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<Membership>(e =>
        {
            e.ToTable("community_memberships", t =>
            {
                t.HasCheckConstraint("ck_memberships_role", InList("role", EnumText<MembershipRole>.AllText));
                t.HasCheckConstraint("ck_memberships_status", InList("status", EnumText<MembershipStatus>.AllText));
            });
            e.Property(x => x.StatusReason).HasMaxLength(300);
            e.HasIndex(x => new { x.CommunityId, x.UserId }).IsUnique();
            e.HasIndex(x => new { x.CommunityId, x.Status });
            e.HasIndex(x => new { x.UserId, x.Status });
            // Exactly one approved owner per community is enforced by the database itself.
            e.HasIndex(x => x.CommunityId).IsUnique()
                .HasFilter("role = 'OWNER' AND status = 'APPROVED'")
                .HasDatabaseName("ux_memberships_one_owner");
            e.HasOne(x => x.Community).WithMany().HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.DecidedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<ParkingSlot>(e =>
        {
            e.ToTable("parking_slots", t =>
            {
                t.HasCheckConstraint("ck_slots_row", "row_idx >= 0 AND row_idx < 50");
                t.HasCheckConstraint("ck_slots_col", "col_idx >= 0 AND col_idx < 50");
                t.HasCheckConstraint("ck_slots_status", InList("status", EnumText<SlotStatus>.AllText));
                // Occupant fields are populated exactly when the slot is occupied.
                t.HasCheckConstraint("ck_slots_occupancy_consistent",
                    "(status = 'AVAILABLE' AND occupied_by_user_id IS NULL AND active_occupancy_id IS NULL) OR " +
                    "(status = 'OCCUPIED' AND occupied_by_user_id IS NOT NULL AND active_occupancy_id IS NOT NULL)");
                t.HasCheckConstraint("ck_slots_archived_available", "archived_at IS NULL OR status = 'AVAILABLE'");
            });
            e.Property(x => x.Name).HasMaxLength(40);
            e.Property(x => x.NormalizedName).HasMaxLength(40);
            e.Property(x => x.Row).HasColumnName("row_idx");
            e.Property(x => x.Col).HasColumnName("col_idx");
            e.HasIndex(x => new { x.CommunityId, x.NormalizedName }).IsUnique()
                .HasFilter("archived_at IS NULL").HasDatabaseName("ux_slots_active_name");
            e.HasIndex(x => new { x.CommunityId, x.Row, x.Col }).IsUnique()
                .HasFilter("archived_at IS NULL").HasDatabaseName("ux_slots_active_position");
            e.HasIndex(x => x.OccupiedByUserId);
            e.HasOne<Community>().WithMany().HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.OccupiedBy).WithMany().HasForeignKey(x => x.OccupiedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Occupancy>().WithMany().HasForeignKey(x => x.ActiveOccupancyId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<Occupancy>(e =>
        {
            e.ToTable("occupancies", t =>
            {
                t.HasCheckConstraint("ck_occupancies_check_in_type", InList("check_in_type", EnumText<CheckInType>.AllText));
                t.HasCheckConstraint("ck_occupancies_vehicle_type", InList("vehicle_type_snapshot", EnumText<VehicleType>.AllText));
                t.HasCheckConstraint("ck_occupancies_checkout_type",
                    "checkout_type IS NULL OR " + InList("checkout_type", EnumText<CheckoutType>.AllText));
                t.HasCheckConstraint("ck_occupancies_checkout_fields",
                    "(checked_out_at IS NULL AND checked_out_by_user_id IS NULL AND checkout_type IS NULL) OR " +
                    "(checked_out_at IS NOT NULL AND checked_out_by_user_id IS NOT NULL AND checkout_type IS NOT NULL)");
            });
            e.Property(x => x.SlotNameSnapshot).HasMaxLength(40);
            e.Property(x => x.VehicleNameSnapshot).HasMaxLength(80);
            e.Property(x => x.LicensePlateSnapshot).HasMaxLength(20);
            // At most one active occupancy per slot, and per user within a community.
            e.HasIndex(x => x.ParkingSlotId).IsUnique()
                .HasFilter("checked_out_at IS NULL").HasDatabaseName("ux_occupancies_active_slot");
            e.HasIndex(x => new { x.CommunityId, x.UserId }).IsUnique()
                .HasFilter("checked_out_at IS NULL").HasDatabaseName("ux_occupancies_active_user");
            e.HasIndex(x => new { x.CommunityId, x.CheckedInAt }).IsDescending(false, true);
            e.HasIndex(x => new { x.UserId, x.CheckedInAt }).IsDescending(false, true);
            e.HasOne<Community>().WithMany().HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Slot).WithMany().HasForeignKey(x => x.ParkingSlotId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CheckedInByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CheckedOutByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<AuditLog>(e =>
        {
            e.ToTable("audit_logs");
            e.Property(x => x.Action).HasMaxLength(48);
            e.Property(x => x.MetadataJson).HasColumnType("jsonb");
            e.HasIndex(x => new { x.CommunityId, x.CreatedAt }).IsDescending(false, true);
            e.HasIndex(x => new { x.ActorUserId, x.CreatedAt }).IsDescending(false, true);
            e.HasOne<Community>().WithMany().HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTimes();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampTimes();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>Sets CreatedAt/UpdatedAt in UTC for every tracked entity that has them.</summary>
    private void StampTimes()
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State == EntityState.Added)
            {
                SetIfPresent(entry, "CreatedAt", now, onlyIfDefault: true);
                SetIfPresent(entry, "UpdatedAt", now, onlyIfDefault: false);
            }
            else if (entry.State == EntityState.Modified)
            {
                SetIfPresent(entry, "UpdatedAt", now, onlyIfDefault: false);
            }
        }
    }

    private static void SetIfPresent(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, string name, DateTime value, bool onlyIfDefault)
    {
        var property = entry.Metadata.FindProperty(name);
        if (property is null || property.ClrType != typeof(DateTime)) return;
        var current = entry.Property(name);
        if (onlyIfDefault && current.CurrentValue is DateTime existing && existing != default) return;
        current.CurrentValue = value;
    }

    private static string InList(string column, IEnumerable<string> values) =>
        $"{column} IN ({string.Join(", ", values.Select(v => $"'{v}'"))})";
}

public sealed class EnumTextConverter<T>() : ValueConverter<T, string>(ToProvider, FromProvider) where T : struct, Enum
{
    private static readonly Expression<Func<T, string>> ToProvider = v => EnumText<T>.ToText(v);
    private static readonly Expression<Func<string, T>> FromProvider = s => EnumText<T>.Parse(s);
}
