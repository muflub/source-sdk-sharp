using SourceSharp.Ai.Server.Nav;

namespace SourceSharp.Ai.TF2.Jump;

/// <summary>
/// The water a jump's takeoff stands in: none (<see cref="Surface"/> NaN), a wade (its surface, which the simulated blast reads), or
/// deeper than a wade (<see cref="Deep"/>: the game moves a body in it by its water movement, which the simulator has not).
/// </summary>
public readonly record struct JumpWaterAt(float Surface, bool Deep)
{
    /// <summary>No water, or water the simulator prices as none.</summary>
    public static JumpWaterAt Dry => new(float.NaN, false);
}

/// <summary>
/// The water at each cell of a level's graph, read from its <c>.nav3d</c> (review b22 D1 to D3): a cell flagged
/// <see cref="NavCellFlags.Water"/> is a floor leaf whose voxels overlap a water or slime brush (map-tools' <c>Nav3dLeafFlags.Water</c>,
/// set per voxel, so a wet run never merges with a dry one). The leaf is that run of wet voxels from the floor up, so the surface
/// lies within the run's top voxel: the water is at most <c>TopZ − FloorZ</c> deep and more than that less a voxel. Hence
/// (<see cref="Of(float, float, float)"/>): one wet voxel is shallower than a wade, and priced dry (stock's <c>FL_INWATER</c> clears once
/// the point a unit over the feet leaves the surface, a few units into the jump); two are a wade, its surface taken at its lowest
/// (the floor and a voxel), so a blast is priced in water only while the body is surely under it; three or more may be waist deep
/// (stock's <c>WaterMove</c> past <c>WL_Feet</c>), and the planner jumps from none. The surface's own height, finer than a voxel,
/// is not in the file (docs/todo.md).
/// </summary>
public sealed class JumpWater(JumpWaterAt[] cells)
{
    /// <summary>The cells a jump is priced in water at (a wade).</summary>
    public int Wades { get; } = cells.Count(static c => !float.IsNaN(c.Surface));

    /// <summary>The cells a jump is refused at (deeper than a wade).</summary>
    public int Deeps { get; } = cells.Count(static c => c.Deep);

    /// <summary>The water at <paramref name="cell"/>; none off the graph.</summary>
    public JumpWaterAt At(CellId cell) => cell.IsValid && cell.Index < cells.Length ? cells[cell.Index] : JumpWaterAt.Dry;

    /// <summary>The water of a wet floor run from <paramref name="floorZ"/> to <paramref name="topZ"/> in voxels of <paramref name="voxel"/>.</summary>
    public static JumpWaterAt Of(float floorZ, float topZ, float voxel)
    {
        int voxels = (int)MathF.Ceiling((topZ - floorZ) / voxel - 1e-3f);
        return voxels <= 1 ? JumpWaterAt.Dry
            : voxels == 2 ? new JumpWaterAt(floorZ + voxel, false)
            : new JumpWaterAt(float.NaN, true);
    }

    /// <summary>The water at every cell of <paramref name="level"/>'s graph; null for a file that is no <c>.nav3d</c> (a hull's box reaches its ceiling, not the water).</summary>
    public static JumpWater? Of(LoadedNav level)
    {
        ArgumentNullException.ThrowIfNull(level);
        if (level.File.Kind != NavFile.Nav3d)
            return null;
        NavGraph graph = level.Nav.Graph;
        var cells = new JumpWaterAt[graph.CellCount];
        float voxel = level.File.Source.VoxelSize;
        for (int c = 0; c < cells.Length; c++)
        {
            NavCell cell = graph.Cell(c);
            if ((cell.Flags & NavCellFlags.Water) == 0 || c >= level.Nav.LeafOfCell.Length)
            {
                cells[c] = JumpWaterAt.Dry;
                continue;
            }

            cells[c] = Of(cell.FloorZ, level.File.Source.Leaf(level.Nav.LeafOfCell[c]).TopZ, voxel);
        }

        return new JumpWater(cells);
    }
}
