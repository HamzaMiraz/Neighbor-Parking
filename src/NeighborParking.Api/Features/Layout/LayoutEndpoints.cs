using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NeighborParking.Api.Common;
using NeighborParking.Api.Data;
using NeighborParking.Api.Domain;
using NeighborParking.Api.Features.Parking;
using NeighborParking.Api.Features.Shared;
using NeighborParking.Api.Realtime;
using NeighborParking.Api.Security;

namespace NeighborParking.Api.Features.Layout;

public sealed record LayoutCellInput(int Row, int Col, CellType Type, string? Label, Guid? SlotId);
public sealed record SaveLayoutRequest(int Rows, int Cols, int LayoutVersion, List<LayoutCellInput>? Cells);
public sealed record LayoutChangeSummary(int Added, int Removed, int Renamed, int Moved, int StaticCells);

public static class LayoutValidator
{
    public const int MaxDimension = 50;
    public const int MaxSlotNameLength = 40;
    public const int MaxStaticLabelLength = 24;

    /// <summary>Structural validation independent of database state. Returns normalized cells.</summary>
    public static List<LayoutCellInput> Validate(SaveLayoutRequest input)
    {
        var v = new FieldValidator()
            .Check(input.Rows is >= 1 and <= MaxDimension, "rows", $"Rows must be between 1 and {MaxDimension}.")
            .Check(input.Cols is >= 1 and <= MaxDimension, "cols", $"Columns must be between 1 and {MaxDimension}.");
        v.ThrowIfInvalid();

        var cells = input.Cells ?? [];
        if (cells.Count > input.Rows * input.Cols)
        {
            throw AppException.BadRequest(ErrorCodes.InvalidLayout, "The layout has more cells than the grid can hold.");
        }

        var positions = new HashSet<(int, int)>();
        var names = new Dictionary<string, (int Row, int Col)>(StringComparer.Ordinal);
        var slotIds = new HashSet<Guid>();
        var result = new List<LayoutCellInput>(cells.Count);

        foreach (var cell in cells)
        {
            var where = $"Cell at row {cell.Row + 1}, column {cell.Col + 1}";
            if (cell.Row < 0 || cell.Row >= input.Rows || cell.Col < 0 || cell.Col >= input.Cols)
                throw AppException.BadRequest(ErrorCodes.InvalidLayout, $"{where} is outside the grid.");
            if (!Enum.IsDefined(cell.Type))
                throw AppException.BadRequest(ErrorCodes.InvalidLayout, $"{where} has an unknown type.");
            if (cell.Type == CellType.Empty) continue;
            if (!positions.Add((cell.Row, cell.Col)))
                throw AppException.BadRequest(ErrorCodes.InvalidLayout, $"{where} is defined twice.");

            var label = Normalize.Text(cell.Label);
            if (cell.Type == CellType.Parking)
            {
                if (label is null)
                    throw AppException.Validation(Error("cells", $"{where}: every parking spot needs a name."));
                if (label.Length > MaxSlotNameLength)
                    throw AppException.Validation(Error("cells", $"{where}: spot names can be at most {MaxSlotNameLength} characters."));
                var key = Normalize.SlotKey(label);
                if (names.TryGetValue(key, out var other))
                    throw AppException.Validation(Error("cells", $"The spot name \"{label}\" is used twice (row {other.Row + 1}, column {other.Col + 1} and row {cell.Row + 1}, column {cell.Col + 1})."));
                names[key] = (cell.Row, cell.Col);
                if (cell.SlotId is { } id && !slotIds.Add(id))
                    throw AppException.BadRequest(ErrorCodes.InvalidLayout, "The same parking spot appears twice.");
                result.Add(cell with { Label = label });
            }
            else
            {
                if (label is { Length: > MaxStaticLabelLength })
                    throw AppException.Validation(Error("cells", $"{where}: labels can be at most {MaxStaticLabelLength} characters."));
                result.Add(cell with { Label = label, SlotId = null });
            }
        }
        return result;
    }

    private static Dictionary<string, string[]> Error(string field, string message) => new() { [field] = [message] };
}

public static class LayoutEndpoints
{
    public static void MapLayoutEndpoints(this IEndpointRouteBuilder api)
    {
        var c = api.MapGroup("/communities/{communityId:guid}/layout").WithTags("Layout");
        c.MapGet("", GetLayout);
        c.MapPut("", SaveLayout);
    }

    private static async Task<IResult> GetLayout(Guid communityId, HttpContext http, AppDbContext db, CommunityGate gate, CancellationToken ct)
    {
        var viewer = await gate.RequireAsync(communityId, http.User.UserId(), Requirement.Admin, ct);
        var map = await ParkingEndpoints.BuildMap(db, viewer, ct);
        return Results.Ok(new
        {
            rows = map.Rows,
            cols = map.Cols,
            layoutVersion = map.LayoutVersion,
            cells = map.Cells.Select(c => new { c.Row, c.Col, c.Type, c.Label, c.SlotId, c.Status }),
        });
    }

    /// <summary>
    /// Saves the whole layout atomically with optimistic version checking.
    /// Parking cells are matched to existing slots by slotId (moves/renames keep history) or by position.
    /// Occupied slots cannot be moved, renamed or removed. Name/position swaps are supported by first
    /// detaching every changed slot from the partial unique indexes, then writing final values.
    /// </summary>
    private static async Task<IResult> SaveLayout(Guid communityId, SaveLayoutRequest body, HttpContext http, AppDbContext db, CommunityGate gate,
        RealtimePublisher realtime, CancellationToken ct)
    {
        var cells = LayoutValidator.Validate(body);
        var actorId = http.User.UserId();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (community, _) = await gate.LockAndRequireAsync(communityId, actorId, Requirement.Admin, ct);
        if (community.LayoutVersion != body.LayoutVersion)
        {
            throw AppException.Conflict(ErrorCodes.LayoutVersionConflict,
                "Another administrator saved this layout while you were editing. Reload to see their changes.");
        }

        var existing = await db.ParkingSlots.Where(s => s.CommunityId == communityId && s.ArchivedAt == null).ToListAsync(ct);
        var byId = existing.ToDictionary(s => s.Id);
        var byPosition = existing.ToDictionary(s => (s.Row, s.Col));
        var matched = new Dictionary<Guid, LayoutCellInput>();
        var additions = new List<LayoutCellInput>();

        var parkingCells = cells.Where(c => c.Type == CellType.Parking).ToList();
        // First pass: explicit slot ids.
        foreach (var cell in parkingCells.Where(c => c.SlotId is not null))
        {
            if (byId.ContainsKey(cell.SlotId!.Value)) matched[cell.SlotId.Value] = cell;
        }
        // Second pass: cells without a known id adopt the slot already at their position.
        foreach (var cell in parkingCells.Where(c => c.SlotId is null || !byId.ContainsKey(c.SlotId.Value)))
        {
            if (byPosition.TryGetValue((cell.Row, cell.Col), out var atPosition) && !matched.ContainsKey(atPosition.Id))
                matched[atPosition.Id] = cell;
            else
                additions.Add(cell);
        }

        var now = DateTime.UtcNow;
        var removed = existing.Where(s => !matched.ContainsKey(s.Id)).ToList();
        var occupiedRemoved = removed.FirstOrDefault(s => s.Status == SlotStatus.Occupied);
        if (occupiedRemoved is not null)
        {
            throw AppException.Conflict(ErrorCodes.OccupiedSlotImmutable,
                $"Spot {occupiedRemoved.Name} is occupied and cannot be removed or replaced. Ask the driver to check out first.");
        }

        var changed = new List<(ParkingSlot Slot, LayoutCellInput Cell)>();
        int renamed = 0, moved = 0;
        foreach (var (id, cell) in matched)
        {
            var slot = byId[id];
            var nameChanged = !string.Equals(slot.Name, cell.Label, StringComparison.Ordinal);
            var positionChanged = slot.Row != cell.Row || slot.Col != cell.Col;
            if (!nameChanged && !positionChanged) continue;
            if (slot.Status == SlotStatus.Occupied)
            {
                throw AppException.Conflict(ErrorCodes.OccupiedSlotImmutable,
                    $"Spot {slot.Name} is occupied and cannot be renamed or moved right now.");
            }
            if (nameChanged) renamed++;
            if (positionChanged) moved++;
            changed.Add((slot, cell));
        }

        // Phase 1: detach removed and changed slots from the "active" unique indexes.
        foreach (var slot in removed) slot.ArchivedAt = now;
        foreach (var (slot, _) in changed) slot.ArchivedAt = now;
        await db.SaveChangesAsync(ct);

        // Phase 2: write final values.
        foreach (var (slot, cell) in changed)
        {
            slot.Name = cell.Label!;
            slot.NormalizedName = Normalize.SlotKey(cell.Label!);
            slot.Row = cell.Row;
            slot.Col = cell.Col;
            slot.ArchivedAt = null;
        }
        foreach (var cell in additions)
        {
            db.ParkingSlots.Add(new ParkingSlot
            {
                Id = Guid.CreateVersion7(),
                CommunityId = communityId,
                Name = cell.Label!,
                NormalizedName = Normalize.SlotKey(cell.Label!),
                Row = cell.Row,
                Col = cell.Col,
            });
        }

        var staticCells = cells.Where(c => c.Type != CellType.Parking)
            .Select(c => new StaticCell(c.Row, c.Col, c.Type, c.Label))
            .OrderBy(c => c.Row).ThenBy(c => c.Col)
            .ToList();
        community.GridRows = body.Rows;
        community.GridCols = body.Cols;
        community.LayoutJson = JsonSerializer.Serialize(staticCells, JsonDefaults.Options);
        community.LayoutVersion++;
        community.MapVersion++;

        var summary = new LayoutChangeSummary(additions.Count, removed.Count, renamed, moved, staticCells.Count);
        db.Audit(communityId, actorId, AuditActions.LayoutUpdated, metadata: new { version = community.LayoutVersion, body.Rows, body.Cols, summary });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await realtime.PublishAsync(new CommunityBroadcast(communityId, new RealtimeEvent
        {
            Type = RealtimeEventTypes.LayoutUpdated,
            CommunityId = communityId,
            MapVersion = community.MapVersion,
            Data = new { layoutVersion = community.LayoutVersion },
        }));
        return Results.Ok(new { layoutVersion = community.LayoutVersion, mapVersion = community.MapVersion, summary });
    }
}
