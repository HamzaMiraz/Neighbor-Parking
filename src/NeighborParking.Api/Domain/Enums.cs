namespace NeighborParking.Api.Domain;

// Enum values are serialized (JSON and database) as SCREAMING_SNAKE_CASE text,
// e.g. MembershipRole.Owner => "OWNER", CellType.EntryGate => "ENTRY_GATE".

public enum MembershipRole { Owner, Admin, Member }

public enum MembershipStatus { Pending, Approved, Rejected, Banned, Left, Removed }

public enum CommunityStatus { Active, Archived }

public enum CellType { Empty, Parking, Road, EntryGate, ExitGate, Wall, Pillar, NoParking }

public enum SlotStatus { Available, Occupied }

public enum CheckInType { Self, AdminForce }

public enum CheckoutType { Self, AdminForce, MemberRemoval, CommunityArchived }

public static class RoleRules
{
    public static bool IsAdmin(this MembershipRole role) => role is MembershipRole.Owner or MembershipRole.Admin;

    public static int Rank(this MembershipRole role) => role switch
    {
        MembershipRole.Owner => 3,
        MembershipRole.Admin => 2,
        _ => 1,
    };
}
