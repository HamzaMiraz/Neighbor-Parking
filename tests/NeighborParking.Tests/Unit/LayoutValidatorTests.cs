using NeighborParking.Api.Common;
using NeighborParking.Api.Domain;
using NeighborParking.Api.Features.Layout;

namespace NeighborParking.Tests.Unit;

public sealed class LayoutValidatorTests
{
    private static SaveLayoutRequest Layout(int rows, int cols, params LayoutCellInput[] cells) => new(rows, cols, 1, [.. cells]);
    private static LayoutCellInput Cell(int row, int col, CellType type, string? label = null, Guid? slotId = null) => new(row, col, type, label, slotId);

    private static AppException Fails(SaveLayoutRequest request) => Assert.Throws<AppException>(() => LayoutValidator.Validate(request));

    [Fact]
    public void Valid_mixed_layout_is_normalized()
    {
        var slotId = Guid.NewGuid();
        var cells = LayoutValidator.Validate(Layout(3, 3,
            Cell(0, 0, CellType.Parking, "  A-1  "),
            Cell(0, 1, CellType.Road, " ", slotId),
            Cell(1, 1, CellType.EntryGate, "In"),
            Cell(2, 2, CellType.Parking, "a-2", slotId)));

        Assert.Equal(4, cells.Count);
        Assert.Equal("A-1", cells[0].Label);
        Assert.Null(cells[1].Label);
        Assert.Null(cells[1].SlotId); // slot ids are ignored on static cells
        Assert.Equal(slotId, cells[3].SlotId);
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(5, 0)]
    [InlineData(51, 5)]
    [InlineData(5, 51)]
    public void Grid_dimensions_must_be_1_to_50(int rows, int cols)
    {
        var ex = Fails(Layout(rows, cols));
        Assert.Equal(422, ex.Status);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(3, 0)]
    [InlineData(0, 3)]
    public void Cells_outside_grid_are_rejected(int row, int col)
    {
        var ex = Fails(Layout(3, 3, Cell(row, col, CellType.Road)));
        Assert.Equal(400, ex.Status);
        Assert.Equal(ErrorCodes.InvalidLayout, ex.Code);
    }

    [Fact]
    public void Duplicate_positions_are_rejected()
    {
        var ex = Fails(Layout(3, 3, Cell(1, 1, CellType.Road), Cell(1, 1, CellType.Wall)));
        Assert.Equal(ErrorCodes.InvalidLayout, ex.Code);
    }

    [Fact]
    public void Empty_cells_are_skipped_and_do_not_count_as_duplicates()
    {
        var cells = LayoutValidator.Validate(Layout(2, 2, Cell(0, 0, CellType.Empty), Cell(0, 0, CellType.Road)));
        Assert.Single(cells);
        Assert.Equal(CellType.Road, cells[0].Type);
    }

    [Fact]
    public void Parking_cells_need_a_name()
    {
        var ex = Fails(Layout(2, 2, Cell(0, 0, CellType.Parking, "   ")));
        Assert.Equal(422, ex.Status);
        Assert.Contains("needs a name", ex.Errors!["cells"][0], StringComparison.Ordinal);
    }

    [Fact]
    public void Slot_names_are_unique_case_insensitively()
    {
        var ex = Fails(Layout(2, 2, Cell(0, 0, CellType.Parking, "A-1"), Cell(0, 1, CellType.Parking, "a-1")));
        Assert.Equal(422, ex.Status);
        Assert.Contains("used twice", ex.Errors!["cells"][0], StringComparison.Ordinal);
    }

    [Fact]
    public void Same_slot_id_twice_is_rejected()
    {
        var id = Guid.NewGuid();
        var ex = Fails(Layout(2, 2, Cell(0, 0, CellType.Parking, "A", id), Cell(0, 1, CellType.Parking, "B", id)));
        Assert.Equal(ErrorCodes.InvalidLayout, ex.Code);
    }

    [Fact]
    public void Labels_have_length_limits()
    {
        Assert.Equal(422, Fails(Layout(2, 2, Cell(0, 0, CellType.Parking, new string('P', 41)))).Status);
        Assert.Equal(422, Fails(Layout(2, 2, Cell(0, 0, CellType.NoParking, new string('L', 25)))).Status);
        LayoutValidator.Validate(Layout(2, 2, Cell(0, 0, CellType.Parking, new string('P', 40)), Cell(0, 1, CellType.Wall, new string('L', 24))));
    }

    [Fact]
    public void More_cells_than_the_grid_holds_is_rejected()
    {
        var ex = Fails(Layout(1, 2, Cell(0, 0, CellType.Empty), Cell(0, 1, CellType.Empty), Cell(0, 0, CellType.Empty)));
        Assert.Equal(ErrorCodes.InvalidLayout, ex.Code);
    }

    [Fact]
    public void Unknown_cell_type_is_rejected()
    {
        var ex = Fails(Layout(2, 2, Cell(0, 0, (CellType)99)));
        Assert.Equal(ErrorCodes.InvalidLayout, ex.Code);
    }

    [Fact]
    public void Null_cell_list_means_empty_layout() =>
        Assert.Empty(LayoutValidator.Validate(new SaveLayoutRequest(4, 4, 1, null)));
}
