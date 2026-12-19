namespace NeighborParking.Api.Domain;

public sealed class User
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Phone { get; set; } = "";
    public string VehicleName { get; set; } = "";
    public VehicleType VehicleType { get; set; } = VehicleType.Car;
    public string LicensePlate { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class Session
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? UserAgent { get; set; }
    public string? IpAddress { get; set; }
}

public sealed class Community
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public string? Description { get; set; }
    public string? Address { get; set; }
    public Guid OwnerUserId { get; set; }
    public int GridRows { get; set; }
    public int GridCols { get; set; }

    /// <summary>Static (non-parking) cells as JSON: [{"row":0,"col":1,"type":"ROAD","label":null}, ...].</summary>
    public string LayoutJson { get; set; } = "[]";

    /// <summary>Incremented on every saved layout; used for optimistic concurrency between administrators.</summary>
    public int LayoutVersion { get; set; } = 1;

    /// <summary>Incremented on every committed map change (occupancy or layout); lets clients detect missed realtime events.</summary>
    public long MapVersion { get; set; } = 1;

    public CommunityStatus Status { get; set; } = CommunityStatus.Active;
    public JoinPolicy JoinPolicy { get; set; } = JoinPolicy.Approval;

    /// <summary>Sample data created for visitors to explore (see ShowcaseSeeder); shown with a "Sample" badge.</summary>
    public bool IsSample { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? ArchivedAt { get; set; }
}

public sealed class Membership
{
    public Guid Id { get; set; }
    public Guid CommunityId { get; set; }
    public Community Community { get; set; } = null!;
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public MembershipRole Role { get; set; } = MembershipRole.Member;
    public MembershipStatus Status { get; set; }
    public DateTime RequestedAt { get; set; }
    public DateTime? DecidedAt { get; set; }
    public Guid? DecidedByUserId { get; set; }
    public string? StatusReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class ParkingSlot
{
    public Guid Id { get; set; }
    public Guid CommunityId { get; set; }
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    public int Row { get; set; }
    public int Col { get; set; }
    public SlotStatus Status { get; set; } = SlotStatus.Available;
    public Guid? OccupiedByUserId { get; set; }
    public User? OccupiedBy { get; set; }
    public Guid? ActiveOccupancyId { get; set; }
    public DateTime? ArchivedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class Occupancy
{
    public Guid Id { get; set; }
    public Guid CommunityId { get; set; }
    public Guid ParkingSlotId { get; set; }
    public ParkingSlot Slot { get; set; } = null!;
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public string SlotNameSnapshot { get; set; } = "";
    public string VehicleNameSnapshot { get; set; } = "";
    public VehicleType VehicleTypeSnapshot { get; set; } = VehicleType.Car;
    public string LicensePlateSnapshot { get; set; } = "";
    public CheckInType CheckInType { get; set; }
    public DateTime CheckedInAt { get; set; }
    public Guid CheckedInByUserId { get; set; }
    public DateTime? CheckedOutAt { get; set; }
    public Guid? CheckedOutByUserId { get; set; }
    public CheckoutType? CheckoutType { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class AuditLog
{
    public Guid Id { get; set; }
    public Guid? CommunityId { get; set; }
    public Guid ActorUserId { get; set; }
    public string Action { get; set; } = "";
    public Guid? TargetUserId { get; set; }
    public Guid? TargetSlotId { get; set; }
    public Guid? TargetOccupancyId { get; set; }
    public string? MetadataJson { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>A static layout cell persisted inside <see cref="Community.LayoutJson"/>.</summary>
public sealed record StaticCell(int Row, int Col, CellType Type, string? Label);

public static class AuditActions
{
    public const string UserRegistered = "USER_REGISTERED";
    public const string PasswordChanged = "PASSWORD_CHANGED";
    public const string CommunityCreated = "COMMUNITY_CREATED";
    public const string CommunityUpdated = "COMMUNITY_UPDATED";
    public const string CommunityArchived = "COMMUNITY_ARCHIVED";
    public const string JoinRequested = "JOIN_REQUESTED";
    public const string JoinRequestCancelled = "JOIN_REQUEST_CANCELLED";
    public const string JoinApproved = "JOIN_APPROVED";
    public const string JoinedOpenCommunity = "JOINED_OPEN_COMMUNITY";
    public const string JoinRejected = "JOIN_REJECTED";
    public const string MemberLeft = "MEMBER_LEFT";
    public const string MemberRemoved = "MEMBER_REMOVED";
    public const string MemberBanned = "MEMBER_BANNED";
    public const string MemberUnbanned = "MEMBER_UNBANNED";
    public const string RoleChanged = "ROLE_CHANGED";
    public const string OwnershipTransferred = "OWNERSHIP_TRANSFERRED";
    public const string LayoutUpdated = "LAYOUT_UPDATED";
    public const string CheckIn = "CHECK_IN";
    public const string CheckOut = "CHECK_OUT";
    public const string ForceCheckIn = "FORCE_CHECK_IN";
    public const string ForceCheckOut = "FORCE_CHECK_OUT";
}
