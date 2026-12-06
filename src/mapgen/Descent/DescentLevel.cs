using System.Globalization;
using System.Text;
using System.Text.Json;
using SourceSharp.Host.Contracts;
using TF2.Descent.Rules.Layout;

namespace SourceSharp.MapGen.Descent;

/// <summary>
/// The transition keys of a level: the map above (the town for depth 1) and
/// the map below, or null for none.
/// </summary>
public sealed record LevelKeys(string? UpMap, string? DownMap)
{
    /// <summary>The town map the cage at the shaft's head is in.</summary>
    public const string TownMap = "tf2_descent_town";

    /// <summary>The mod's name, which names its levels <c>&lt;mod&gt;-&lt;depth&gt;</c>.</summary>
    public const string Mod = "tf2_descent";

    /// <summary>The keys the host gives a level of <paramref name="depth"/>: up to the town or the level above, down to the level below but at the bottom.</summary>
    public static LevelKeys ForDepth(int depth) => new(
        depth == 1 ? TownMap : string.Create(CultureInfo.InvariantCulture, $"{Mod}-{depth - 1}"),
        depth < DepthTable.Depths ? string.Create(CultureInfo.InvariantCulture, $"{Mod}-{depth + 1}") : null);
}

/// <summary>
/// A Descent level from the real layout (plan task C1 through the tools): a
/// library's <c>library.json</c> read as the host reads it, laid out by the
/// rules module's <see cref="LevelLayout"/>, and written as the level file the
/// host writes for <c>ssmap link</c>.
/// </summary>
public static class DescentLevel
{
    /// <summary>The largest grid a level file may hold, in cells (the tools' guard).</summary>
    public const int MaxCells = 4096;

    /// <summary>
    /// The rooms of a <c>library.json</c> as the layout takes them: name, tags,
    /// weight and depth range, in name order (the host's
    /// <c>LibraryManifest.RoomInfos</c>; a missing weight is 1, missing depths
    /// [1, 99], one depth both ends).
    /// </summary>
    /// <exception cref="InvalidDataException">The text is not a manifest.</exception>
    public static (string Library, IReadOnlyList<RoomInfo> Rooms) ReadManifest(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"library.json: {e.Message}", e);
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            string library = root.TryGetProperty("library", out JsonElement l) ? l.GetString() ?? "" : "";
            var rooms = new List<RoomInfo>();
            if (root.TryGetProperty("rooms", out JsonElement all))
                foreach (JsonProperty room in all.EnumerateObject())
                {
                    JsonElement e = room.Value;
                    string[] tags = e.TryGetProperty("tags", out JsonElement t) ? [.. t.EnumerateArray().Select(x => x.GetString() ?? "")] : [];
                    int weight = e.TryGetProperty("weight", out JsonElement w) ? w.GetInt32() : 1;
                    int[] depths = e.TryGetProperty("depths", out JsonElement d) ? [.. d.EnumerateArray().Select(x => x.GetInt32())] : [1, 99];
                    int min = depths.Length > 0 ? depths[0] : 1;
                    int max = depths.Length > 1 ? depths[1] : min;
                    rooms.Add(new RoomInfo(room.Name, tags, weight, min, max));
                }

            return (library, [.. rooms.OrderBy(r => r.Name, StringComparer.Ordinal)]);
        }
    }

    /// <summary>The library's VMF as a level file names it.</summary>
    public static string LibraryFile(string library) => library + ".vmf";

    /// <summary>
    /// A plan as a level file, byte for byte what the host writes
    /// (<c>TF2.Descent.MapForge.LevelFileWriter.Write</c> through the tools'
    /// <c>LevelYaml.Write</c>): row 0 is the south row and is written last,
    /// column 0 the west; a placement's rotation is counter-clockwise from
    /// above, written <c>room@degrees</c> when not 0; an empty cell is <c>~</c>;
    /// each column is padded to its widest cell.
    /// </summary>
    /// <exception cref="ArgumentException">A plan the format cannot hold.</exception>
    /// <summary>The token of a cell a larger room covers besides its anchor.</summary>
    public const string CoveredCell = "+";

    public static string Write(LevelPlan plan, string library, LevelKeys? keys, IEnumerable<string>? comments = null)
    {
        if (plan.Rows < 1 || plan.Columns < 1 || (long)plan.Rows * plan.Columns > MaxCells)
            throw new ArgumentException($"a {plan.Rows}x{plan.Columns} plan is not a level grid (1 to {MaxCells} cells)");
        var cells = new (string Room, int Turns)?[plan.Rows * plan.Columns];
        foreach (Placement p in plan.Placements)
        {
            if (p.Row < 0 || p.Row >= plan.Rows || p.Column < 0 || p.Column >= plan.Columns)
                throw new ArgumentException($"placement of '{p.Room}' at row {p.Row}, column {p.Column} is outside the {plan.Rows}x{plan.Columns} grid");
            if (p.Rotation % 90 != 0)
                throw new ArgumentException($"placement of '{p.Room}' turns {p.Rotation} degrees; a level turns rooms by quarter turns");
            ref var cell = ref cells[p.Row * plan.Columns + p.Column];
            if (cell is { } taken)
                throw new ArgumentException($"row {p.Row}, column {p.Column} holds '{taken.Room}' and '{p.Room}'");
            cell = (p.Room, ((p.Rotation / 90) % 4 + 4) % 4);
        }

        // A room larger than one cell (M24) is written in its anchor, the south-west cell as placed;
        // every other cell it covers holds '+' (map tools' level file).
        foreach (Placement p in plan.Placements)
        {
            if (!RoomName.TryParse(p.Room, out var shape, out _) || !shape!.IsMultiCell)
                continue;
            bool turned = (p.Rotation / 90) % 2 != 0;
            int w = turned ? shape.CellsY : shape.CellsX, d = turned ? shape.CellsX : shape.CellsY;
            for (int r = 0; r < d; r++)
                for (int x = 0; x < w; x++)
                {
                    if (r == 0 && x == 0)
                        continue;
                    int row = p.Row + r, column = p.Column + x;
                    if (row >= plan.Rows || column >= plan.Columns)
                        throw new ArgumentException($"'{p.Room}' at row {p.Row}, column {p.Column} covers ({row}, {column}), outside the {plan.Rows}x{plan.Columns} grid");
                    ref var covered = ref cells[row * plan.Columns + column];
                    if (covered is { } taken)
                        throw new ArgumentException($"'{p.Room}' covers row {row}, column {column}, which holds '{taken.Room}'");
                    covered = (CoveredCell, 0);
                }
        }

        var text = new StringBuilder();
        foreach (string comment in comments ?? [])
            text.Append("# ").Append(comment).Append('\n');
        text.Append("library: ").Append(Quote(LibraryFile(library))).Append('\n');
        text.Append("rows: ").Append(plan.Rows.ToString(CultureInfo.InvariantCulture)).Append('\n');
        text.Append("columns: ").Append(plan.Columns.ToString(CultureInfo.InvariantCulture)).Append('\n');
        if (keys is not null)
        {
            if (keys.UpMap is null)
                text.Append("up: none\n");
            if (keys.DownMap is null)
                text.Append("down: none\n");
            if (keys.UpMap is { } up)
                text.Append("up_map: ").Append(Quote(up)).Append('\n');
            if (keys.DownMap is { } down)
                text.Append("down_map: ").Append(Quote(down)).Append('\n');
        }

        text.Append("grid:\n");
        var tokens = new string[plan.Columns, plan.Rows];
        var width = new int[plan.Columns];
        for (int y = 0; y < plan.Rows; y++)
            for (int x = 0; x < plan.Columns; x++)
            {
                var cell = cells[y * plan.Columns + x];
                string token = cell is not { } c ? "~"
                    : c.Turns == 0 ? c.Room
                    : string.Create(CultureInfo.InvariantCulture, $"{c.Room}@{c.Turns * 90}");
                tokens[x, y] = token;
                width[x] = Math.Max(width[x], token.Length);
            }

        for (int y = plan.Rows - 1; y >= 0; y--)
        {
            text.Append("  - [");
            for (int x = 0; x < plan.Columns; x++)
            {
                if (x == plan.Columns - 1)
                    text.Append(tokens[x, y]);
                else
                    text.Append(tokens[x, y]).Append(',').Append(' ', width[x] - tokens[x, y].Length + 1);
            }

            text.Append("]\n");
        }

        return text.ToString();
    }

    /// <summary>A scalar as the level file writes it: plain when it may be, else double-quoted with escapes.</summary>
    private static string Quote(string value)
    {
        bool plain = value.Length > 0 && value[0] is not ('-' or '?' or ':' or '@' or '`' or '\'' or '"' or '&' or '*' or '!' or '|' or '>' or '%' or '#' or '[' or ']' or '{' or '}' or ',' or ' ');
        foreach (char c in value)
            if (!(char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or '/' or '\\' or '@' or '+'))
                plain = false;
        if (plain && value[^1] != ' ')
            return value;

        var quoted = new StringBuilder("\"");
        foreach (char c in value)
            quoted.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\t' => "\\t",
                _ when char.IsControl(c) => string.Create(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}"),
                _ => c.ToString(),
            });
        return quoted.Append('"').ToString();
    }

    /// <summary>The report's lines, as comments at the head of the level file.</summary>
    public static IReadOnlyList<string> Comments(int depth, ulong seed, LayoutReport report) =>
    [
        string.Create(CultureInfo.InvariantCulture, $"generated by src/mapgen (descent-level): depth {depth}, seed {seed}"),
        string.Create(CultureInfo.InvariantCulture,
            $"rooms {report.Rooms}, joints {report.Joints}, loops {report.Loops}, path {report.CriticalPath.Count}, capped doors {report.CappedDoors}, wasted doors {report.WastedDoors}"),
        string.Create(CultureInfo.InvariantCulture,
            $"S-tier spots {report.STierSpots}, B-tier spots {report.BTierSpots}, treasure {(report.TreasurePlaced ? "yes" : "no")}, attempts {report.Attempts}")
        + (report.JumpFallbackReason is { } why ? "; fallback: " + why : ""),
    ];

    /// <summary>The most per-room cameras a preview gets (one per family placed).</summary>
    public const int MaxCameras = 12;

    /// <summary>
    /// The preview's per-room cameras (<c>ssmap preview -camera</c>), one per
    /// family the level places, at most <see cref="MaxCameras"/>, a larger room's
    /// first (the level's set piece is never the one the cap cuts): the room's
    /// own corner camera from <c>library.json</c> (<see cref="PreviewCamera"/>,
    /// at a player's eye in a corner of its body looking across it at its
    /// focus), turned with the room; for a manifest without one, at a
    /// player's eye on the line from the family's first placed room's first
    /// door to its focus, 448 short of the focus (96 in from the door at
    /// least), looking at the focus. Each is labelled with the room's name.
    /// Each is "x y z pitch yaw fov label" in the linked map's frame: cell
    /// (row, column) at (column, row) × the cell, turned counter-clockwise
    /// about its centre by the placement's rotation.
    /// </summary>
    public static IReadOnlyList<string> Cameras(LevelPlan plan, string manifestJson)
    {
        using var doc = JsonDocument.Parse(manifestJson);
        var rooms = doc.RootElement.GetProperty("rooms");
        var cameras = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // A larger room (a great hall, a grotto) first, so the cap never cuts the level's set piece
        // (brief p4: level 3 seed 3 lost its hall's camera to the cap).
        static bool Larger(Placement p) => RoomName.TryParse(p.Room, out var s, out _) && s!.IsMultiCell;
        // A quiet room last (brief p9): it stands beside the way in, the level's best-lit corner, and a
        // family's camera there read the level brighter than its other rooms are.
        static bool Quiet(Placement p) => RoomName.TryParse(p.Room, out var s, out _) && s!.Quiet;
        foreach (Placement p in plan.Placements.OrderByDescending(Larger).ThenBy(Quiet).ThenBy(p => p.Row).ThenBy(p => p.Column))
        {
            if (!rooms.TryGetProperty(p.Room, out JsonElement room) || !RoomName.TryParse(p.Room, out var shape, out _) || !seen.Add(shape!.Family))
                continue;
            string[] doors = [.. room.GetProperty("doors").EnumerateArray().Select(d => d.GetString() ?? "")];
            if (doors.Length == 0 || !room.TryGetProperty("focus", out JsonElement f) || !room.TryGetProperty("cell", out JsonElement cellSize))
                continue;
            // A larger room turns about its footprint's middle.
            float cell = cellSize.GetSingle(), m = shape.CellsX * cell / 2;
            float[] focus = [.. f.EnumerateArray().Select(v => v.GetSingle())];
            float floor = focus[2];
            (float X, float Y) Turn((float X, float Y) q)
            {
                double a = p.Rotation * Math.PI / 180;
                float dx = q.X - m, dy = q.Y - m;
                return (p.Column * cell + m + (float)(dx * Math.Cos(a) - dy * Math.Sin(a)), p.Row * cell + m + (float)(dx * Math.Sin(a) + dy * Math.Cos(a)));
            }

            // The room's own corner camera (PreviewCamera), turned with the room.
            if (room.TryGetProperty("camera", out JsonElement cam))
            {
                float[] c = [.. cam.EnumerateArray().Select(v => v.GetSingle())];
                var corner = Turn((c[0], c[1]));
                cameras.Add(string.Create(CultureInfo.InvariantCulture, $"{Math.Round(corner.X)} {Math.Round(corner.Y)} {c[2]} 6 {Math.Round(((c[3] + p.Rotation) % 360 + 360) % 360)} 90 {p.Room}"));
                if (cameras.Count == MaxCameras)
                    break;
                continue;
            }

            // On the line from the first door to the focus, 448 short of the focus and 96 in at least:
            // just inside the room's door.
            // The door's middle on its wall: a larger room's whole side (its first socket's wall).
            float e = shape.CellsX * cell;
            (float X, float Y) door = doors[0] switch
            {
                "east" => (e, m),
                "west" => (0, m),
                "north" => (m, e),
                _ => (m, 0),
            };
            float fx = focus[0] - door.X, fy = focus[1] - door.Y, length = MathF.Sqrt(fx * fx + fy * fy);
            float inward = length > 0 ? Math.Max(96, length - 448) / length : 0;
            (float X, float Y) eye = (door.X + fx * inward, door.Y + fy * inward);

            var at = Turn(eye);
            var look = Turn((focus[0], focus[1]));
            double yaw = Math.Atan2(look.Y - at.Y, look.X - at.X) * 180 / Math.PI;
            cameras.Add(string.Create(CultureInfo.InvariantCulture, $"{Math.Round(at.X)} {Math.Round(at.Y)} {floor + 64} 12 {Math.Round((yaw + 360) % 360)} 90 {p.Room}"));
            if (cameras.Count == MaxCameras)
                break;
        }

        return cameras;
    }

    /// <summary>
    /// One camera per placed room, every room (brief p9, the per-room light of plan_descent_logic Y5):
    /// its own corner camera from <c>library.json</c> (<see cref="PreviewCamera"/>), turned with the
    /// room as <see cref="Cameras"/> turns it, labelled <c>room &lt;column&gt; &lt;row&gt; &lt;name&gt;</c>
    /// by the placement's south-west cell, so a reader matches it to the <c>.map2d</c>'s room by its cell.
    /// A room without a camera in the manifest has none.
    /// </summary>
    public static IReadOnlyList<string> RoomCameras(LevelPlan plan, string manifestJson)
    {
        using var doc = JsonDocument.Parse(manifestJson);
        var rooms = doc.RootElement.GetProperty("rooms");
        var cameras = new List<string>();
        foreach (Placement p in plan.Placements.OrderBy(p => p.Row).ThenBy(p => p.Column))
        {
            if (!rooms.TryGetProperty(p.Room, out JsonElement room) || !RoomName.TryParse(p.Room, out var shape, out _)
                || !room.TryGetProperty("camera", out JsonElement cam) || !room.TryGetProperty("cell", out JsonElement cellSize))
                continue;
            float cell = cellSize.GetSingle(), m = shape!.CellsX * cell / 2;
            float[] c = [.. cam.EnumerateArray().Select(v => v.GetSingle())];
            double a = p.Rotation * Math.PI / 180;
            float dx = c[0] - m, dy = c[1] - m;
            float x = p.Column * cell + m + (float)(dx * Math.Cos(a) - dy * Math.Sin(a)), y = p.Row * cell + m + (float)(dx * Math.Sin(a) + dy * Math.Cos(a));
            cameras.Add(string.Create(CultureInfo.InvariantCulture,
                $"{Math.Round(x)} {Math.Round(y)} {c[2]} 6 {Math.Round(((c[3] + p.Rotation) % 360 + 360) % 360)} 90 room {p.Column} {p.Row} {p.Room}"));
        }

        return cameras;
    }

    /// <summary>
    /// A preview camera on one joined doorway of the level (the review of 0c79c6fc2: the door frames
    /// and the track at a door were not in any view): from inside one room of a joint, 320 in and 96
    /// to the side, looking at the doorway's middle. A joint between a room whose family carries
    /// track (<paramref name="tracked"/>) and one that does not is chosen first, so the view shows
    /// how a track that stops at a door reads; null when the level has no joint of rooms of one cell.
    /// </summary>
    public static string? DoorwayCamera(LevelPlan plan, IReadOnlySet<string> tracked, int cell = 1024)
    {
        var at = new Dictionary<(int, int), (Placement P, Doors Doors, string Family)>();
        foreach (Placement p in plan.Placements)
            if (RoomName.TryParse(p.Room, out var shape, out _) && !shape!.IsMultiCell)
                at[(p.Row, p.Column)] = (p, DoorSets.Rotate(shape.Doors, p.Rotation), shape.Family);
        (Placement P, Doors Side, int Score)? best = null;
        foreach (var ((row, column), (p, doors, family)) in at.OrderBy(kv => kv.Key.Item1).ThenBy(kv => kv.Key.Item2))
            foreach (Doors side in (Doors[])[Doors.North, Doors.East, Doors.South, Doors.West])
            {
                if ((doors & side) == 0)
                    continue;
                var next = side switch { Doors.North => (row + 1, column), Doors.South => (row - 1, column), Doors.East => (row, column + 1), _ => (row, column - 1) };
                if (!at.TryGetValue(next, out var other) || (other.Doors & DoorSets.Opposite(side)) == 0)
                    continue;
                int score = tracked.Contains(family) && !tracked.Contains(other.Family) ? 2 : tracked.Contains(family) ? 1 : 0;
                if (best is not { } b || score > b.Score)
                    best = (p, side, score);
            }
        if (best is not { } chosen)
            return null;
        float h = cell / 2f, cx = chosen.P.Column * cell + h, cy = chosen.P.Row * cell + h;
        var (dx, dy) = chosen.Side switch { Doors.North => (0, 1), Doors.South => (0, -1), Doors.East => (1, 0), _ => (-1, 0) };
        float doorX = cx + dx * h, doorY = cy + dy * h;
        float eyeX = doorX - dx * 320 + dy * 96, eyeY = doorY - dy * 320 + dx * 96;
        double yaw = Math.Atan2(doorY - eyeY, doorX - eyeX) * 180 / Math.PI;
        return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(eyeX)} {Math.Round(eyeY)} 80 6 {Math.Round((yaw + 360) % 360)} 90 doorway {chosen.P.Room}");
    }

    /// <summary>
    /// The level's boss arena data (<see cref="ArenaData"/>) in the linked map's frame, as JSON for
    /// <c>tools/descent-arena</c>, which writes it into the level's <c>.map2d</c> as the section <c>ARNA</c>:
    /// <c>{"boss": [x, y, z, yaw], "track": [[x, y, z, flags], ...], "mouths": [[x, y, z, yaw, leg], ...]}</c>,
    /// each placed room's <c>arena</c> entry in <c>library.json</c> turned with the room as
    /// <see cref="RoomCameras"/> turns a camera (z as it is; a yaw turned by the placement). <c>{}</c> for a
    /// level with no arena; a level with two is refused. With <paramref name="faces"/> (<see cref="BossFaces"/>) the
    /// boss faces that point of the level instead: the arena's door the level's way in reaches first.
    /// </summary>
    public static string ArenaFile(LevelPlan plan, string manifestJson, (float X, float Y)? faces = null)
    {
        using var doc = JsonDocument.Parse(manifestJson);
        var rooms = doc.RootElement.GetProperty("rooms");
        var found = plan.Placements.Where(p => rooms.TryGetProperty(p.Room, out JsonElement r) && r.TryGetProperty("arena", out _)).ToList();
        if (found.Count == 0)
            return "{}\n";
        if (found.Count > 1)
            throw new InvalidOperationException($"the level places {found.Count} boss arenas ({string.Join(", ", found.Select(p => p.Room))})");
        Placement placed = found[0];
        JsonElement room = rooms.GetProperty(placed.Room), arena = room.GetProperty("arena");
        if (!RoomName.TryParse(placed.Room, out var shape, out _))
            throw new InvalidOperationException($"{placed.Room} is not a room name");
        float cell = room.GetProperty("cell").GetSingle(), m = shape!.CellsX * cell / 2;
        double a = placed.Rotation * Math.PI / 180;
        (float X, float Y) At(float x, float y)
        {
            float dx = x - m, dy = y - m;
            return (placed.Column * cell + m + (float)(dx * Math.Cos(a) - dy * Math.Sin(a)), placed.Row * cell + m + (float)(dx * Math.Sin(a) + dy * Math.Cos(a)));
        }

        string Turned(float x, float y, float z)
        {
            var (tx, ty) = At(x, y);
            return string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(tx, 2)}, {MathF.Round(ty, 2)}, {z}");
        }

        string Yaw(float yaw) => ((int)MathF.Round(((yaw + placed.Rotation) % 360 + 360) % 360)).ToString(CultureInfo.InvariantCulture);
        float[] Of(JsonElement e) => [.. e.EnumerateArray().Select(v => v.GetSingle())];
        float[] boss = Of(arena.GetProperty("boss"));
        string bossYaw = Yaw(boss[3]);
        if (faces is { } to)
        {
            var (bx, by) = At(boss[0], boss[1]);
            bossYaw = (((int)MathF.Round(MathF.Atan2(to.Y - by, to.X - bx) * 180 / MathF.PI) + 360) % 360).ToString(CultureInfo.InvariantCulture);
        }

        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"{{\"room\": \"{placed.Room}\", \"boss\": [{Turned(boss[0], boss[1], boss[2])}, {bossYaw}],\n \"track\": [");
        sb.Append(string.Join(",\n  ", arena.GetProperty("track").EnumerateArray().Select(Of).Select(t => $"[{Turned(t[0], t[1], t[2])}, {(uint)t[3]}]")));
        sb.Append("],\n \"mouths\": [");
        sb.Append(string.Join(",\n  ", arena.GetProperty("mouths").EnumerateArray().Select(Of).Select(t => $"[{Turned(t[0], t[1], t[2])}, {Yaw(t[3])}, {(int)t[4]}]")));
        sb.Append("]}\n");
        return sb.ToString();
    }

    /// <summary>
    /// The point of the level the boss faces at its intro when the arena alone cannot say (<see cref="ArenaFile"/>'s
    /// <c>faces</c>): level 5's, the Magazine's door the maze's way in reaches first (<see cref="MazeLevel.ArrivalDoorPoint"/>);
    /// null at every other depth, whose arena faces its one way in.
    /// </summary>
    public static (float X, float Y)? BossFaces(int depth, ulong seed) =>
        depth == MazeLevel.Depth ? MazeLevel.ArrivalDoorPoint(MazeLayout.Lay(seed), DescentRooms.KitFor(depth).Cell) : null;

    /// <summary>The breakables a level holds: each placed room's <c>breakables</c> in <c>library.json</c> (0 for a room without one).</summary>
    public static int BreakablesIn(LevelPlan plan, string manifestJson)
    {
        using var doc = JsonDocument.Parse(manifestJson);
        var rooms = doc.RootElement.GetProperty("rooms");
        return plan.Placements.Sum(p => rooms.TryGetProperty(p.Room, out JsonElement room) && room.TryGetProperty("breakables", out JsonElement n) ? n.GetInt32() : 0);
    }

    /// <summary>
    /// Why a level holds too many breakables for the server's manager (more than
    /// <see cref="Breakables.LevelCap"/>), or null. The library's rooms are capped so no level
    /// of their depth can (<see cref="Breakables.CapAt"/>); this refuses a level that does anyway.
    /// </summary>
    public static string? OverLevelCap(LevelPlan plan, string manifestJson) =>
        BreakablesIn(plan, manifestJson) is var n && n > Breakables.LevelCap
            ? string.Create(CultureInfo.InvariantCulture, $"the level holds {n} breakables, over the level cap of {Breakables.LevelCap}")
            : null;

    /// <summary>
    /// Lays out a level of <paramref name="depth"/> from the library in
    /// <paramref name="libraryDir"/> and writes its level file to
    /// <paramref name="output"/>, and beside it the preview's per-room
    /// cameras, a line each (<c>.cameras</c>), and a camera in every room
    /// (<c>.roomcams</c>, <see cref="RoomCameras"/>); the layout's error when
    /// the pool cannot make one.
    /// </summary>
    public static (string? Error, IReadOnlyList<string>? Comments) Generate(string libraryDir, int depth, ulong seed, string output)
    {
        string manifest = File.ReadAllText(Path.Combine(libraryDir, "library.json"));
        var (library, rooms) = ReadManifest(manifest);
        var (laid, comments, why) = Lay(depth, seed, rooms, room => BreakablesOf(manifest, room));
        if (laid is not { } plan)
            return (why, null);

        if (OverLevelCap(plan, manifest) is { } over)
            return (over, null);
        File.WriteAllText(output, Write(plan, library, LevelKeys.ForDepth(depth), comments));
        var cameras = Cameras(plan, manifest).ToList();
        if (DoorwayCamera(plan, DescentRooms.ThemeFor(depth).Props.RailFamilies, DescentRooms.KitFor(depth).Cell) is { } doorway)
            cameras.Add(doorway);
        File.WriteAllLines(Path.ChangeExtension(output, ".cameras"), cameras);
        File.WriteAllLines(Path.ChangeExtension(output, ".roomcams"), RoomCameras(plan, manifest));
        File.WriteAllText(Path.ChangeExtension(output, ".arena"), ArenaFile(plan, manifest, BossFaces(depth, seed)));
        return (null, comments);
    }

    /// <summary>
    /// A level's plan and the level file's comments from a library's rooms: level 5's maze by <see cref="MazeLayout"/>
    /// (brief p18), every other depth by the rules module's generator; or why there is none.
    /// </summary>
    public static (LevelPlan? Plan, IReadOnlyList<string> Comments, string? Error) Lay(int depth, ulong seed, IReadOnlyList<RoomInfo> rooms, Func<string, int> breakablesOf)
    {
        if (depth == MazeLevel.Depth)
        {
            var (maze, laid, error) = MazeLayout.Plan(seed, rooms, breakablesOf);
            return maze is null ? (null, [], error) : (maze, MazeLevel.Comments(seed, maze, laid!), null);
        }

        LayoutResult result = new LevelLayout().Generate(depth, seed, rooms);
        return result.Ok ? (result.Plan, Comments(depth, seed, result.Report!), null) : (null, [], result.Error);
    }

    /// <summary>The breakables <c>library.json</c> counts for one room (0 for a room without one).</summary>
    public static int BreakablesOf(string manifestJson, string room)
    {
        using var doc = JsonDocument.Parse(manifestJson);
        return doc.RootElement.GetProperty("rooms").TryGetProperty(room, out JsonElement r) && r.TryGetProperty("breakables", out JsonElement n) ? n.GetInt32() : 0;
    }
}
