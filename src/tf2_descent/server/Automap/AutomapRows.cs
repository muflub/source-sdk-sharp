using System.Collections.Immutable;

using SourceSharp.Abi;

using AutomapModel = TF2.Descent.Rules.Automap.Automap;

namespace TF2.Descent.Server.Automap;

/// <summary>
/// Each hero's automap in rows a hot reload carries (plan_descent_logic L35): a row a hero's map,
/// each set one field of its members, one a line.
/// </summary>
public static class AutomapRows
{
    public static void Write(ISaveWriter writer, string kind, IEnumerable<KeyValuePair<string, AutomapModel>> maps, Func<ReloadRow, ReloadRow>? tag = null)
    {
        tag ??= r => r;
        foreach (var (hero, map) in maps)
            tag(writer.AddRow().Set("kind", kind).Set("hero", hero)
                    .Set("rooms", string.Join('\n', map.RoomsSeen)).Set("doors", string.Join('\n', map.DoorsSeen))
                    .Set("shrines", string.Join('\n', map.ShrinesUsed)).Set("containers", string.Join('\n', map.ContainersOpened))
                    .Set("portal", map.PortalRoom).Set("portalSet", map.PortalRoom is not null)
                    .Set("corpses", string.Join('\n', map.Corpses.Select(c => c.Key + "\t" + c.Value))));
    }

    /// <summary>The maps <see cref="Write"/> wrote under <paramref name="kind"/>, of the rows <paramref name="keep"/> takes; null when none was.</summary>
    public static Dictionary<string, AutomapModel>? Read(IEnumerable<ReloadRow> rows, string kind, Func<ReloadRow, bool>? keep = null)
    {
        keep ??= _ => true;
        Dictionary<string, AutomapModel>? maps = null;
        foreach (var row in rows)
        {
            if (row.GetString("kind") != kind || !keep(row))
                continue;
            maps ??= new Dictionary<string, AutomapModel>(StringComparer.Ordinal);
            maps[row.GetString("hero")] = new AutomapModel
            {
                RoomsSeen = Set(row.GetString("rooms")),
                DoorsSeen = Set(row.GetString("doors")),
                ShrinesUsed = Set(row.GetString("shrines")),
                ContainersOpened = Set(row.GetString("containers")),
                PortalRoom = row.GetBool("portalSet") ? row.GetString("portal") : null,
                Corpses = row.GetString("corpses").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(c => c.Split('\t'))
                             .ToImmutableSortedDictionary(c => c[0], c => c[1], StringComparer.Ordinal),
            };
        }

        return maps;
    }

    private static ImmutableSortedSet<string> Set(string lines) =>
        lines.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToImmutableSortedSet(StringComparer.Ordinal);
}
