using System.Collections.Immutable;

using SourceSharp.Abi;

using TF2.Descent.Rules.Furniture;
using TF2.Descent.Server.Items;

namespace TF2.Descent.Server.Furniture;

/// <summary>
/// A level's furniture as kept (<see cref="KeptFurniture"/>) in rows a hot reload carries
/// (plan_descent_logic L35): a row a fixture by its marker, each state's fields under its own
/// prefix, and a row a key found; each kind prefixed so other rows can share the record.
/// </summary>
public static class KeptFurnitureRows
{
    public static void Write(ISaveWriter writer, string kind, KeptFurniture kept, Func<ReloadRow, ReloadRow>? tag = null)
    {
        tag ??= r => r;
        foreach (var (marker, f) in kept.Fixtures)
        {
            var row = tag(writer.AddRow().Set("kind", kind + ".fixture").Set("marker", marker).Set("went", f.Went)
                                .Set("broke", f.Broke is { } b ? (int)b : -1));
            if (f.Shrine is { } s)
                row.Set("shrine", true).Set("shrine.marker", s.Marker).Set("shrine.effect", s.Effect).Set("shrine.used", s.Used);
            if (f.Container is { } c)
                row.Set("container", true).Set("container.marker", c.Marker).Set("container.kind", c.Kind).Set("container.key", c.KeyId)
                   .Set("container.keySet", c.KeyId is not null).Set("container.trap", c.Trap).Set("container.trapSet", c.Trap is not null)
                   .Set("container.opened", c.Opened);
            if (f.Dispenser is { } d)
                row.Set("dispenser", true).Set("dispenser.charge", ItemRows.Text(d.Charge));
            if (f.Explosive is { } e)
                row.Set("explosive", true).Set("explosive.marker", e.Marker).Set("explosive.kind", e.Kind)
                   .Set("explosive.health", ItemRows.Text(e.Health)).Set("explosive.exploded", e.Exploded);
            if (f.Trap is { } t)
                row.Set("trap", true).Set("trap.marker", t.Marker).Set("trap.trap", t.Trap).Set("trap.phase", (int)t.Phase)
                   .Set("trap.until", ItemRows.Text(t.Until));
        }
        foreach (string key in kept.Keys)
            tag(writer.AddRow().Set("kind", kind + ".key").Set("key", key));
    }

    /// <summary>What <see cref="Write"/> wrote under <paramref name="kind"/>, of the rows <paramref name="keep"/> takes; null when none was.</summary>
    public static KeptFurniture? Read(IEnumerable<ReloadRow> rows, string kind, Func<ReloadRow, bool>? keep = null)
    {
        keep ??= _ => true;
        var fixtures = ImmutableDictionary.CreateBuilder<int, KeptFixture>();
        var keys = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        bool any = false;
        foreach (var row in rows)
        {
            if (!keep(row))
                continue;
            string k = row.GetString("kind");
            if (k == kind + ".key")
            {
                keys.Add(row.GetString("key"));
                any = true;
            }
            else if (k == kind + ".fixture")
            {
                any = true;
                int broke = row.GetInt("broke", -1);
                fixtures[row.GetInt("marker")] = new KeptFixture(
                    row.GetBool("shrine") ? new ShrineState(row.GetString("shrine.marker"), row.GetString("shrine.effect"), row.GetBool("shrine.used")) : null,
                    row.GetBool("container")
                        ? new ContainerState(row.GetString("container.marker"), row.GetString("container.kind"),
                                             row.GetBool("container.keySet") ? row.GetString("container.key") : null,
                                             row.GetBool("container.trapSet") ? row.GetString("container.trap") : null, row.GetBool("container.opened"))
                        : null,
                    row.GetBool("dispenser") ? new DispenserState(ItemRows.Double(row.GetString("dispenser.charge"))) : null,
                    row.GetBool("explosive")
                        ? new ExplosiveState(row.GetString("explosive.marker"), row.GetString("explosive.kind"),
                                             ItemRows.Double(row.GetString("explosive.health")), row.GetBool("explosive.exploded"))
                        : null,
                    row.GetBool("trap")
                        ? new TrapState(row.GetString("trap.marker"), row.GetString("trap.trap"), (TrapPhase)row.GetInt("trap.phase"),
                                        ItemRows.Double(row.GetString("trap.until")))
                        : null,
                    row.GetBool("went"), broke < 0 ? null : (BreakOutcome)broke);
            }
        }

        return any ? new KeptFurniture(fixtures.ToImmutable(), keys.ToImmutable()) : null;
    }
}
