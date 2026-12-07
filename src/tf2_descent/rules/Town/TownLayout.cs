namespace TF2.Descent.Rules.Town;

/// <summary>A building of the town: its name (its stall marker is <c>shop_&lt;name&gt;</c>), its centre along the street, and its side (1 north, -1 south).</summary>
public readonly record struct TownBuilding(string Name, float X, int Side)
{
    /// <summary>Its footprint, map units: <see cref="TownLayout.ShopHalfWidth"/> either side of its centre, from the street face back <see cref="TownLayout.ShopDepth"/>.</summary>
    public TownRect Footprint
    {
        get
        {
            float near = TownLayout.ShopFront * Side, far = (TownLayout.ShopFront + TownLayout.ShopDepth) * Side;
            return new(X - TownLayout.ShopHalfWidth, Math.Min(near, far), X + TownLayout.ShopHalfWidth, Math.Max(near, far));
        }
    }
}

/// <summary>A rectangle on the town's ground, map units (x east, y north).</summary>
public readonly record struct TownRect(float MinX, float MinY, float MaxX, float MaxY)
{
    public bool Contains(float x, float y) => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;
}

/// <summary>
/// The town's plan (tf2_descent_town), in one place for the two that need it: the map generator
/// builds the town from it (src/mapgen/TF2DescentTown.cs), and the server draws the town's map
/// from it (the town arm of the automap). Laid out along X, the square at the west end and the
/// mine head against the east cliff; z is up and the ground's top is 0.
/// </summary>
public static class TownLayout
{
    /// <summary>The valley's half extents: the ground inside the cliffs.</summary>
    public const float HalfX = 1536f, HalfY = 1024f;

    /// <summary>The shaft: its centre along X (on the street's line), and its half width (MineShaft.Half, 192 / 2).</summary>
    public const float ShaftX = 1300f, ShaftHalf = 96f;

    /// <summary>The street's half width; it runs from the west cliff to this far short of the shaft.</summary>
    public const float StreetHalfY = 192f, StreetShortOfShaft = 128f;

    /// <summary>A building's street face, y (each side); its depth back from it; its half width.</summary>
    public const float ShopFront = 288f, ShopDepth = 384f, ShopHalfWidth = 224f;

    /// <summary>The six buildings, three a side: store, assay office, saloon; two bunkhouses and the smithy.</summary>
    public static IReadOnlyList<TownBuilding> Shops =>
    [
        new("general_store", -800f, 1), new("assay_office", -150f, 1), new("saloon", 500f, 1),
        new("bunkhouse_1", -800f, -1), new("bunkhouse_2", -150f, -1), new("smithy", 500f, -1),
    ];

    /// <summary>The valley's ground.</summary>
    public static TownRect Valley => new(-HalfX, -HalfY, HalfX, HalfY);

    /// <summary>The street, from the west cliff to the mine head.</summary>
    public static TownRect Street => new(-HalfX, -StreetHalfY, ShaftX - ShaftHalf - StreetShortOfShaft, StreetHalfY);

    /// <summary>The mine head's half width across the street: its fence, cage and winch house stand inside.</summary>
    public const float MineHeadHalfY = 256f;

    /// <summary>The mine head, where the street ends: the cage, the fenced shaft and the winch house to the east cliff.</summary>
    public static TownRect MineHead => new(Street.MaxX, -MineHeadHalfY, HalfX, MineHeadHalfY);

    /// <summary>The shaft's opening: the way down.</summary>
    public static TownRect Shaft => new(ShaftX - ShaftHalf, -ShaftHalf, ShaftX + ShaftHalf, ShaftHalf);
}
