namespace NeighborParking.Api.Common;

/// <summary>
/// A typed, client-safe application error. It is mapped to an RFC 7807 problem response
/// carrying a stable machine-readable <see cref="Code"/>.
/// </summary>
public sealed class AppException : Exception
{
    public AppException(int status, string code, string message, IDictionary<string, string[]>? errors = null)
        : base(message)
    {
        Status = status;
        Code = code;
        Errors = errors;
    }

    public int Status { get; }
    public string Code { get; }
    public IDictionary<string, string[]>? Errors { get; }

    public static AppException BadRequest(string code, string message) => new(400, code, message);
    public static AppException Unauthorized(string code, string message) => new(401, code, message);
    public static AppException Forbidden(string code, string message) => new(403, code, message);
    public static AppException NotFound(string code, string message) => new(404, code, message);
    public static AppException Conflict(string code, string message) => new(409, code, message);

    public static AppException Validation(IDictionary<string, string[]> errors) =>
        new(422, ErrorCodes.ValidationFailed, "Some fields need attention.", errors);
}

public static class ErrorCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string InvalidJson = "INVALID_JSON";
    public const string AuthenticationRequired = "AUTHENTICATION_REQUIRED";
    public const string InvalidCredentials = "INVALID_CREDENTIALS";
    public const string SessionExpired = "SESSION_EXPIRED";
    public const string EmailExists = "EMAIL_EXISTS";
    public const string WrongPassword = "WRONG_PASSWORD";
    public const string CsrfInvalid = "CSRF_TOKEN_INVALID";
    public const string OriginDenied = "ORIGIN_DENIED";
    public const string RateLimited = "RATE_LIMITED";
    public const string CommunityNotFound = "COMMUNITY_NOT_FOUND";
    public const string AdminRequired = "ADMIN_REQUIRED";
    public const string OwnerRequired = "OWNER_REQUIRED";
    public const string MembershipRequired = "MEMBERSHIP_REQUIRED";
    public const string MembershipBanned = "MEMBERSHIP_BANNED";
    public const string RequestAlreadyPending = "REQUEST_ALREADY_PENDING";
    public const string AlreadyMember = "ALREADY_MEMBER";
    public const string RequestNotFound = "REQUEST_NOT_FOUND";
    public const string RequestAlreadyDecided = "REQUEST_ALREADY_DECIDED";
    public const string MemberNotFound = "MEMBER_NOT_FOUND";
    public const string CannotActOnSelf = "CANNOT_ACT_ON_SELF";
    public const string OwnerProtected = "OWNER_PROTECTED";
    public const string LastOwnerCannotLeave = "LAST_OWNER_CANNOT_LEAVE";
    public const string ActiveOccupancyExists = "ACTIVE_OCCUPANCY_EXISTS";
    public const string InvalidRole = "INVALID_ROLE";
    public const string SlotNotFound = "SLOT_NOT_FOUND";
    public const string SlotAlreadyOccupied = "SLOT_ALREADY_OCCUPIED";
    public const string SlotNotOccupied = "SLOT_NOT_OCCUPIED";
    public const string UserAlreadyParked = "USER_ALREADY_PARKED";
    public const string NotSlotOccupant = "NOT_SLOT_OCCUPANT";
    public const string LayoutVersionConflict = "LAYOUT_VERSION_CONFLICT";
    public const string OccupiedSlotImmutable = "OCCUPIED_SLOT_IMMUTABLE";
    public const string InvalidLayout = "INVALID_LAYOUT";
    public const string Conflict = "CONFLICT";
    public const string NotFound = "NOT_FOUND";
    public const string InternalError = "INTERNAL_ERROR";
}
