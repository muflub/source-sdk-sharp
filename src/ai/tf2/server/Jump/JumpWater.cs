using SourceSharp.Ai.Server.Nav;
using SourceSharp.Ai.TF2.Knowledge;
using TF2.Shared.Movement;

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
/// set per voxel, so a wet run never merges with a dry one). Where the map's water brushes are read (<see cref="TFWaterBrushes"/>),
/// the surface over the cell is the brush's own top, and stock's own levels sort it
/// (<see cref="OfSurface(float, float, float)"/>): dry while the unit over the feet is out of it (<c>CheckWater</c>'s
/// <c>WL_Feet</c> point, which sets <c>FL_INWATER</c>), a wade while the waist is out of it (<see cref="Waist"/>, TF's 53 u: <c>WL_Waist</c>), else deep, where the game
/// moves a body by its <c>WaterMove</c>, which the simulator has not. Without them the floor leaf's run of wet voxels bounds it
/// (<see cref="Of(float, float, float)"/>): one wet voxel is priced dry, two or three a wade with the surface at its lowest (the run's
/// top voxel's bottom), four or more refused (their top is past the waist). That bound reads low: a leaf is split where the file's clearance changes, so the floor leaf may
/// hold only the water's first voxel or two (ctf_2fort's river, 132 u deep, reads a wade by it in hundreds of cells).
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
        // The surface lies in the run's top voxel: a wade at its lowest while even its highest is under the waist (three voxels,
        // 48 u, under TF's 53), else it may be over the waist, and deep (review r5-cls round 2, finding 7).
        return voxels <= 1 ? JumpWaterAt.Dry
            : voxels * voxel <= Waist ? new JumpWaterAt(floorZ + (voxels - 1) * voxel, false)
            : new JumpWaterAt(float.NaN, true);
    }

    /// <summary>
    /// The waist's height over the feet in the game's TF movement: the hull's middle and <see cref="TFMovementRules.WaistRise"/>
    /// (stock's <c>CTFGameMovement::CheckWater</c>, 53 u), where water past it is <c>WL_Waist</c> and the game swims the body.
    /// </summary>
    public static float Waist => (TFViewVectors.Params.HullMin.Z + TFViewVectors.Params.HullMax.Z) * 0.5f + TFMovementRules.WaistRise;

    /// <summary>
    /// The water of a wet floor at <paramref name="floorZ"/> whose surface is at <paramref name="surface"/>, for a hull whose middle
    /// stands <paramref name="waist"/> over its feet: dry unless the surface is over the unit above the feet, deep once it is over
    /// the waist, else a wade with that surface.
    /// </summary>
    public static JumpWaterAt OfSurface(float floorZ, float surface, float waist)
        => !(surface > floorZ + 1f) ? JumpWaterAt.Dry : surface > floorZ + waist ? new JumpWaterAt(float.NaN, true) : new JumpWaterAt(surface, false);

    /// <summary>
    /// The water at every cell of <paramref name="level"/>'s graph, its surfaces from <paramref name="brushes"/> where they hold the
    /// cell's middle a unit over its floor, else from its voxels; null for a file that is no <c>.nav3d</c> (a hull's box reaches its
    /// ceiling, not the water).
    /// </summary>
    public static JumpWater? Of(LoadedNav level, TFWaterBrushes? brushes = null)
    {
        ArgumentNullException.ThrowIfNull(level);
        if (level.File.Kind != NavFile.Nav3d)
            return null;
        NavGraph graph = level.Nav.Graph;
        var cells = new JumpWaterAt[graph.CellCount];
        float voxel = level.File.Source.VoxelSize, waist = Waist;
        for (int c = 0; c < cells.Length; c++)
        {
            NavCell cell = graph.Cell(c);
            if ((cell.Flags & NavCellFlags.Water) == 0 || c >= level.Nav.LeafOfCell.Length)
            {
                cells[c] = JumpWaterAt.Dry;
                continue;
            }

            AiVector mid = cell.Centre;
            float surface = brushes?.SurfaceOver(mid.X, mid.Y, cell.FloorZ + 1f) ?? float.NaN;
            cells[c] = float.IsNaN(surface)
                ? Of(cell.FloorZ, level.File.Source.Leaf(level.Nav.LeafOfCell[c]).TopZ, voxel)
                : OfSurface(cell.FloorZ, surface, waist);
        }

        return new JumpWater(cells);
    }

    /// <summary>What the table holds, for a cache key: each wet cell's index, surface and depth class; "" when every cell is dry. Built once.</summary>
    public string Key() => _key ??= KeyOf(cells);

    // Built once (review r5-cls round 2, finding 6): both link passes ask it of a table that never changes.
    private string? _key;

    private static string KeyOf(JumpWaterAt[] cells)
    {
        var text = new System.Text.StringBuilder();
        for (int c = 0; c < cells.Length; c++)
        {
            if (cells[c].Deep)
                text.Append(System.Globalization.CultureInfo.InvariantCulture, $"{c}:deep;");
            else if (!float.IsNaN(cells[c].Surface))
                text.Append(System.Globalization.CultureInfo.InvariantCulture, $"{c}:{cells[c].Surface:R};");
        }

        return text.ToString();
    }
}
