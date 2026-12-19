using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using NeighborParking.Api.Common;
using NeighborParking.Api.Data;
using NeighborParking.Api.Domain;
using NeighborParking.Api.Features.Shared;
using NeighborParking.Api.Infrastructure;
using NeighborParking.Api.Realtime;
using NeighborParking.Api.Security;

namespace NeighborParking.Api.Features.Auth;

public sealed record RegisterRequest(string? FullName, string? Email, string? Password, string? Phone, string? VehicleName, string? LicensePlate, string? VehicleType = null);
public sealed record LoginRequest(string? Email, string? Password);
public sealed record UpdateProfileRequest(string? FullName, string? Phone, string? VehicleName, string? LicensePlate, string? VehicleType = null);
public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword, bool SignOutOtherSessions = true);

/// <summary>The signed-in user's own profile. Never contains the password hash or session data.</summary>
public sealed record MeDto(Guid Id, string FullName, string Email, string Phone, string VehicleName, string LicensePlate, DateTime CreatedAt, VehicleType VehicleType)
{
    public static MeDto From(User u) => new(u.Id, u.FullName, u.Email, u.Phone, u.VehicleName, u.LicensePlate, u.CreatedAt, u.VehicleType);
}

public sealed record SessionDto(Guid Id, DateTime CreatedAt, DateTime LastSeenAt, DateTime ExpiresAt, string? UserAgent, string? IpAddress, bool Current);

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Authentication");

        auth.MapGet("/csrf", () => Results.NoContent()).AllowAnonymous()
            .WithSummary("Ensures the CSRF cookie is present (it is issued on any request).");

        auth.MapGet("/session", GetSession).AllowAnonymous()
            .WithSummary("Returns the signed-in user, or null when anonymous (200 either way; used at app start).");

        auth.MapPost("/register", Register).AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Auth);
        auth.MapPost("/login", Login).AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Auth);
        auth.MapPost("/refresh", Refresh).RequireRateLimiting(RateLimitPolicies.Auth)
            .WithSummary("Rotates the session token (refresh-token rotation).");
        auth.MapPost("/logout", Logout).AllowAnonymous();

        var me = api.MapGroup("/me").WithTags("Profile");
        me.MapGet("", GetMe);
        me.MapPatch("", UpdateMe);
        me.MapPost("/password", ChangePassword).RequireRateLimiting(RateLimitPolicies.Auth);
        me.MapGet("/sessions", ListSessions);
        me.MapDelete("/sessions/{sessionId:guid}", RevokeSession);
        me.MapPost("/sessions/revoke-others", RevokeOtherSessions);
    }

    private static async Task<IResult> Register(RegisterRequest body, HttpContext http, AppDbContext db, PasswordHasher hasher, SessionService sessions, CancellationToken ct)
    {
        var fullName = Normalize.Text(body.FullName);
        var email = Normalize.Email(body.Email);
        var phone = Normalize.Phone(body.Phone);
        var vehicle = Normalize.Text(body.VehicleName);
        var plate = Normalize.Plate(body.LicensePlate);
        var password = body.Password ?? "";

        var v = new FieldValidator()
            .Length(fullName, "fullName", "Full name", 2, 120)
            .Check(Normalize.IsValidEmail(email), "email", "Enter a valid email address.")
            .Check(Normalize.IsValidPhone(phone), "phone", "Enter a valid phone number (6–15 digits, optional +).")
            .Length(vehicle, "vehicleName", "Vehicle name", 2, 80)
            .Check(Normalize.IsValidPlate(plate), "licensePlate", "Enter a valid license plate (2–20 letters, digits, spaces or dashes).")
            .Check(TryVehicleType(body.VehicleType, VehicleType.Car, out var vehicleType), "vehicleType", "Choose a vehicle type from the list.");
        ValidatePassword(v, "password", password, email);
        v.ThrowIfInvalid();

        if (await db.Users.AnyAsync(u => u.NormalizedEmail == email, ct))
        {
            throw AppException.Conflict(ErrorCodes.EmailExists, "An account with this email already exists. Try signing in instead.");
        }

        var user = new User
        {
            Id = Guid.CreateVersion7(),
            FullName = fullName!,
            Email = email,
            NormalizedEmail = email,
            PasswordHash = hasher.Hash(password),
            Phone = phone,
            VehicleName = vehicle!,
            VehicleType = vehicleType,
            LicensePlate = plate,
        };
        db.Users.Add(user);
        db.Audit(null, user.Id, AuditActions.UserRegistered, targetUserId: user.Id);
        await db.SaveChangesAsync(ct);

        await sessions.StartAsync(http, user.Id, ct);
        return Results.Created("/api/v1/me", new { user = MeDto.From(user) });
    }

    private static async Task<IResult> Login(LoginRequest body, HttpContext http, AppDbContext db, PasswordHasher hasher, SessionService sessions,
        RealtimePublisher realtime, CancellationToken ct)
    {
        var email = Normalize.Email(body.Email);
        var password = body.Password ?? "";
        if (email.Length == 0 || password.Length == 0 || password.Length > PasswordHasher.MaxLength)
        {
            throw AppException.Unauthorized(ErrorCodes.InvalidCredentials, "Email or password is incorrect.");
        }

        var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == email, ct);
        // Always run a full hash verification so response time does not reveal whether the account exists.
        var ok = hasher.Verify(password, user?.PasswordHash);
        if (user is null || !ok)
        {
            throw AppException.Unauthorized(ErrorCodes.InvalidCredentials, "Email or password is incorrect.");
        }

        // Signing in again from the same browser replaces its previous session.
        var previous = await http.AuthenticateAsync(AuthConstants.Scheme);
        if (previous.Succeeded)
        {
            var previousId = previous.Principal.SessionId();
            await sessions.RevokeAsync(previousId, ct);
            await realtime.PublishAsync(new DisconnectSessions([previousId]));
        }

        await sessions.StartAsync(http, user.Id, ct);
        return Results.Ok(new { user = MeDto.From(user) });
    }

    private static async Task<IResult> Refresh(HttpContext http, AppDbContext db, SessionService sessions, CancellationToken ct)
    {
        var session = await sessions.RotateAsync(http, http.User.SessionId(), ct);
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == session.UserId, ct);
        return Results.Ok(new { user = MeDto.From(user), expiresAt = session.ExpiresAt });
    }

    private static async Task<IResult> Logout(HttpContext http, SessionService sessions, RealtimePublisher realtime, CancellationToken ct)
    {
        var result = await http.AuthenticateAsync(AuthConstants.Scheme);
        if (result.Succeeded)
        {
            var sessionId = result.Principal.SessionId();
            await sessions.RevokeAsync(sessionId, ct);
            await realtime.PublishAsync(new DisconnectSessions([sessionId]));
        }
        sessions.ClearCookie(http);
        return Results.NoContent();
    }

    private static async Task<IResult> GetSession(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        if (http.User.Identity?.IsAuthenticated != true) return Results.Ok(new { user = (MeDto?)null });
        var userId = http.User.UserId();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        return Results.Ok(new { user = user is null ? null : MeDto.From(user) });
    }

    private static async Task<IResult> GetMe(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var userId = http.User.UserId();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw AppException.Unauthorized(ErrorCodes.AuthenticationRequired, "Please sign in.");
        return Results.Ok(new { user = MeDto.From(user) });
    }

    private static async Task<IResult> UpdateMe(UpdateProfileRequest body, HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var fullName = Normalize.Text(body.FullName);
        var phone = Normalize.Phone(body.Phone);
        var vehicle = Normalize.Text(body.VehicleName);
        var plate = Normalize.Plate(body.LicensePlate);
        new FieldValidator()
            .Length(fullName, "fullName", "Full name", 2, 120)
            .Check(Normalize.IsValidPhone(phone), "phone", "Enter a valid phone number (6–15 digits, optional +).")
            .Length(vehicle, "vehicleName", "Vehicle name", 2, 80)
            .Check(Normalize.IsValidPlate(plate), "licensePlate", "Enter a valid license plate (2–20 letters, digits, spaces or dashes).")
            .Check(body.VehicleType is null || EnumText<VehicleType>.TryParse(body.VehicleType, out _), "vehicleType", "Choose a vehicle type from the list.")
            .ThrowIfInvalid();

        var userId = http.User.UserId();
        var user = await db.Users.SingleAsync(u => u.Id == userId, ct);
        if (body.VehicleType is not null && EnumText<VehicleType>.TryParse(body.VehicleType, out var vehicleType)) user.VehicleType = vehicleType;
        user.FullName = fullName!;
        user.Phone = phone;
        user.VehicleName = vehicle!;
        user.LicensePlate = plate;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { user = MeDto.From(user) });
    }

    /// <summary>Missing means the default; an unknown value is a validation error.</summary>
    private static bool TryVehicleType(string? text, VehicleType fallback, out VehicleType value)
    {
        if (string.IsNullOrWhiteSpace(text)) { value = fallback; return true; }
        return EnumText<VehicleType>.TryParse(text, out value);
    }

    private static async Task<IResult> ChangePassword(ChangePasswordRequest body, HttpContext http, AppDbContext db, PasswordHasher hasher,
        SessionService sessions, RealtimePublisher realtime, CancellationToken ct)
    {
        var userId = http.User.UserId();
        var user = await db.Users.SingleAsync(u => u.Id == userId, ct);
        if (!hasher.Verify(body.CurrentPassword ?? "", user.PasswordHash))
        {
            throw AppException.Validation(new Dictionary<string, string[]> { ["currentPassword"] = ["Your current password is incorrect."] });
        }
        var v = new FieldValidator();
        ValidatePassword(v, "newPassword", body.NewPassword ?? "", user.NormalizedEmail);
        v.Check(body.NewPassword != body.CurrentPassword, "newPassword", "Choose a password different from your current one.");
        v.ThrowIfInvalid();

        user.PasswordHash = hasher.Hash(body.NewPassword!);
        db.Audit(null, userId, AuditActions.PasswordChanged, targetUserId: userId);
        await db.SaveChangesAsync(ct);

        if (body.SignOutOtherSessions)
        {
            var revoked = await sessions.RevokeAllAsync(userId, http.User.SessionId(), ct);
            if (revoked.Count > 0) await realtime.PublishAsync(new DisconnectSessions(revoked));
        }
        return Results.NoContent();
    }

    private static async Task<IResult> ListSessions(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var userId = http.User.UserId();
        var current = http.User.SessionId();
        var now = DateTime.UtcNow;
        var items = await db.Sessions.AsNoTracking()
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastSeenAt)
            .Select(s => new SessionDto(s.Id, s.CreatedAt, s.LastSeenAt, s.ExpiresAt, s.UserAgent, s.IpAddress, s.Id == current))
            .ToListAsync(ct);
        return Results.Ok(new { sessions = items });
    }

    private static async Task<IResult> RevokeSession(Guid sessionId, HttpContext http, AppDbContext db, SessionService sessions, RealtimePublisher realtime, CancellationToken ct)
    {
        var userId = http.User.UserId();
        if (!await db.Sessions.AnyAsync(s => s.Id == sessionId && s.UserId == userId, ct))
        {
            throw AppException.NotFound(ErrorCodes.NotFound, "Session not found.");
        }
        await sessions.RevokeAsync(sessionId, ct);
        await realtime.PublishAsync(new DisconnectSessions([sessionId]));
        if (sessionId == http.User.SessionId()) sessions.ClearCookie(http);
        return Results.NoContent();
    }

    private static async Task<IResult> RevokeOtherSessions(HttpContext http, SessionService sessions, RealtimePublisher realtime, CancellationToken ct)
    {
        var revoked = await sessions.RevokeAllAsync(http.User.UserId(), http.User.SessionId(), ct);
        if (revoked.Count > 0) await realtime.PublishAsync(new DisconnectSessions(revoked));
        return Results.Ok(new { revoked = revoked.Count });
    }

    /// <summary>
    /// Password policy: 8–128 characters, at least one letter and one digit, not the email address.
    /// Length beats complexity; the upper bound prevents hashing denial-of-service.
    /// </summary>
    internal static void ValidatePassword(FieldValidator v, string field, string password, string email)
    {
        v.Check(password.Length >= PasswordHasher.MinLength, field, $"Use at least {PasswordHasher.MinLength} characters.")
         .Check(password.Length <= PasswordHasher.MaxLength, field, $"Use at most {PasswordHasher.MaxLength} characters.")
         .Check(password.Any(char.IsLetter) && password.Any(char.IsDigit), field, "Include at least one letter and one number.")
         .Check(!string.Equals(password, email, StringComparison.OrdinalIgnoreCase), field, "Your password cannot be your email address.");
    }
}
