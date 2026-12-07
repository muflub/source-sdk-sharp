using System.Globalization;
using SourceSharp.Abi;
using SourceSharp.Host.Sdk;
using SourceSharp.Server;
using TF2.Descent.Shared;

namespace TF2.Descent.Server.Level;

/// <summary>
/// What one level left behind when its heroes left it (plan_descent_logic's ruling of 2026-12-06):
/// each kind's part is written by the service that owns it as the level shuts down, and read back by
/// the same service when the level is built again. A part is null until its owner first leaves the
/// level with something to keep.
/// </summary>
public sealed class KeptLevel(string map)
{
    /// <summary>The level's map name, <c>tf2_descent-&lt;depth&gt;-s&lt;seed&gt;</c>: the depth and seed that rebuild the same layout.</summary>
    public string Map { get; } = map;

    /// <summary>The horde's part: the robots killed, the party size rolled for, the kills told.</summary>
    public TF2.Descent.Server.Horde.KeptHorde? Horde { get; set; }

    /// <summary>The automap's part: each hero's map as he left it (rooms explored and discovered, shrines used), by the key the automap holds it under.</summary>
    public IReadOnlyDictionary<string, TF2.Descent.Rules.Automap.Automap>? Automap { get; set; }

    /// <summary>The furniture's part: each piece changed from how the rules placed it, by its marker, and the keys found.</summary>
    public TF2.Descent.Server.Furniture.KeptFurniture? Furniture { get; set; }

    /// <summary>The loot floor's part: each drop left lying, its seats and its kill pile.</summary>
    public IReadOnlyList<TF2.Descent.Server.Loot.KeptDrop>? Floor { get; set; }

    /// <summary>The item ledger's part of the floor: the items and piles the drops name, and the breakables each hero broke.</summary>
    public TF2.Descent.Server.Items.LedgerFloor? LedgerFloor { get; set; }

    /// <summary>
    /// The heroes' corpses lying on it, by the ledger's hero name: where each lies (the ledger holds what
    /// is on it). A hero who dies on another level takes his corpse there (one corpse a hero), and it
    /// leaves this list.
    /// </summary>
    public Dictionary<string, TF2.Descent.Server.Hero.KeptCorpse> Corpses { get; } = new(StringComparer.Ordinal);
}

/// <summary>
/// THE LEVELS THIS PROCESS HAS LEFT, KEPT FOR RE-ENTRY (plan_descent_logic's ruling of 2026-12-06): a
/// level left keeps its state, as Diablo 2 does within one game, until the game process ends. The same
/// seed rebuilds the same layout, so the state is keyed by the level's name (depth and seed) and applied
/// by each service after it builds the level again.
///
/// <list type="bullet">
/// <item>Unhosted only: hosted, each level is a server of its own and the instance's drain grace
/// governs (<see cref="Enter"/> is told so, and keeps nothing).</item>
/// <item>A level of a depth whose kept level carries another seed ends that level's memory: a new
/// layout is a new game of that depth. Its corpses go to the Lost &amp; Found then.</item>
/// <item>The town and any map that is no level are never kept.</item>
/// </list>
///
/// The memory outlives every level (a service), and nothing in it is static: a process restart starts
/// with none.
/// </summary>
[HotReload(HotReload.Carried, "every level the process keeps (L27)", By = typeof(TF2.Descent.Server.Level.LevelMemoryLifecycle))]
[SideService(Side.Server)]
public sealed class LevelMemory(ILog log)
{
    private readonly Dictionary<string, KeptLevel> _kept = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The map this process is on, from its level's start until the next level starts (so a level's shutdown still reads it).</summary>
    public string? Here { get; private set; }

    /// <summary>Whether this process keeps the levels it leaves: unhosted, on a level.</summary>
    public bool Keeping { get; private set; }

    /// <summary>Every level kept, by map name.</summary>
    public IReadOnlyCollection<KeptLevel> Levels => _kept.Values;

    /// <summary>
    /// The level <paramref name="map"/> starts. Hosted (<paramref name="hosted"/>) nothing is kept;
    /// unhosted, a kept level of the same depth under another name (a new seed) is forgotten, and its
    /// name is answered so its corpses can go to the Lost &amp; Found.
    /// </summary>
    public IReadOnlyList<string> Enter(string map, bool hosted)
    {
        Here = map;
        Keeping = !hosted && LevelNames.IsLevel(map);
        if (!Keeping)
            return [];

        int depth = LevelNames.Depth(map);
        var ended = _kept.Keys.Where(k => LevelNames.Depth(k) == depth && !string.Equals(k, map, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (string old in ended)
        {
            _kept.Remove(old);
            log.Msg($"[TF2Descent/Level] {old}'s memory ends: {map} is a new layout of depth {depth}\n");
        }

        return ended;
    }

    /// <summary>What <paramref name="map"/> kept when it was last left; null for a level never left (or not kept).</summary>
    public KeptLevel? Kept(string map) => _kept.GetValueOrDefault(map);

    /// <summary>What the level now running keeps when it is left; null when nothing is kept (hosted, the town).</summary>
    public KeptLevel? Leaving()
    {
        if (!Keeping || Here is not { } map)
            return null;
        if (!_kept.TryGetValue(map, out var kept))
            _kept[map] = kept = new KeptLevel(map);
        return kept;
    }

    /// <summary>Whether <paramref name="map"/> is kept.</summary>
    public bool Keeps(string map) => _kept.ContainsKey(map);

    /// <summary>Where the process is and every level it keeps, each part in rows tagged with its level's name (plan_descent_logic L35).</summary>
    public void Save(ISaveWriter writer)
    {
        writer.Write("keeping", Keeping);
        if (Here is { } here)
            writer.Write("here", here);
        foreach (var level in _kept.Values)
        {
            ReloadRow Tag(ReloadRow row) => row.Set("level", level.Map);
            Tag(writer.AddRow().Set("kind", "level"));
            if (level.Horde is { } horde)
                Tag(writer.AddRow().Set("kind", "horde").Set("party", horde.PartySize).Set("kills", horde.KillsTold.ToString(CultureInfo.InvariantCulture))
                                   .Set("dead", string.Join(";", horde.Dead.Select(d => string.Create(CultureInfo.InvariantCulture, $"{d.Room},{d.Marker},{d.Seed}")))));
            if (level.Automap is { } maps)
                TF2.Descent.Server.Automap.AutomapRows.Write(writer, "automap", maps, Tag);
            if (level.Furniture is { } furniture)
                TF2.Descent.Server.Furniture.KeptFurnitureRows.Write(writer, "furniture", furniture, Tag);
            if (level.Floor is { } floor)
                TF2.Descent.Server.Loot.KeptDropRows.Write(writer, "floor", floor, Tag);
            if (level.LedgerFloor is { } ledger)
            {
                foreach (var item in ledger.Items)
                    TF2.Descent.Server.Items.ItemRows.Floor(Tag(writer.AddRow().Set("kind", "ledger.item")), item);
                foreach (var pile in ledger.Piles)
                    TF2.Descent.Server.Items.ItemRows.Pile(Tag(writer.AddRow().Set("kind", "ledger.pile")), pile);
                foreach (var (seq, hero) in ledger.Broken)
                    Tag(writer.AddRow().Set("kind", "ledger.broken").Set("seq", seq.ToString(CultureInfo.InvariantCulture)).Set("hero", hero));
                Tag(writer.AddRow().Set("kind", "ledger"));
            }
            foreach (var (hero, corpse) in level.Corpses)
                Tag(writer.AddRow().Set("kind", "corpse").Set("hero", hero).Set("owner", corpse.OwnerIndex).Set("at", corpse.At).Set("hardcore", corpse.Hardcore));
        }
    }

    /// <summary>What <see cref="Save"/> wrote, in place of what this memory held; nothing carried changes nothing.</summary>
    public void Restore(ISaveReader reader)
    {
        if (!reader.Has("keeping"))
            return;
        _kept.Clear();
        Keeping = reader.ReadBool("keeping");
        Here = reader.Has("here") ? reader.ReadString("here") : null;
        var rows = reader.Rows;
        foreach (string map in rows.Where(r => r.GetString("kind") == "level").Select(r => r.GetString("level")).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            bool Of(ReloadRow row) => string.Equals(row.GetString("level"), map, StringComparison.OrdinalIgnoreCase);
            var level = new KeptLevel(map);
            if (rows.FirstOrDefault(r => r.GetString("kind") == "horde" && Of(r)) is { } horde)
            {
                var dead = System.Collections.Immutable.ImmutableHashSet.CreateBuilder<TF2.Descent.Server.Horde.KeptRobot>();
                foreach (string d in horde.GetString("dead").Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = d.Split(',');
                    dead.Add(new TF2.Descent.Server.Horde.KeptRobot(int.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture),
                                                                    ulong.Parse(p[2], CultureInfo.InvariantCulture)));
                }
                level.Horde = new TF2.Descent.Server.Horde.KeptHorde(horde.GetInt("party"), dead.ToImmutable(),
                                                                     uint.Parse(horde.GetString("kills"), CultureInfo.InvariantCulture));
            }
            level.Automap = TF2.Descent.Server.Automap.AutomapRows.Read(rows, "automap", Of);
            level.Furniture = TF2.Descent.Server.Furniture.KeptFurnitureRows.Read(rows, "furniture", Of);
            if (rows.Any(r => (r.GetString("kind") == "floor.drop" || r.GetString("kind") == "floor.seat") && Of(r)))
                level.Floor = TF2.Descent.Server.Loot.KeptDropRows.Read(rows, "floor", Of);
            if (rows.Any(r => r.GetString("kind") == "ledger" && Of(r)))
                level.LedgerFloor = new TF2.Descent.Server.Items.LedgerFloor(
                    [.. rows.Where(r => r.GetString("kind") == "ledger.item" && Of(r)).Select(TF2.Descent.Server.Items.ItemRows.Floor)],
                    [.. rows.Where(r => r.GetString("kind") == "ledger.pile" && Of(r)).Select(TF2.Descent.Server.Items.ItemRows.Pile)],
                    [.. rows.Where(r => r.GetString("kind") == "ledger.broken" && Of(r))
                            .Select(r => (uint.Parse(r.GetString("seq"), CultureInfo.InvariantCulture), r.GetString("hero")))]);
            foreach (var row in rows.Where(r => r.GetString("kind") == "corpse" && Of(r)))
                level.Corpses[row.GetString("hero")] = new TF2.Descent.Server.Hero.KeptCorpse(row.GetInt("owner"), row.GetVector("at"), row.GetBool("hardcore"));
            _kept[map] = level;
        }
    }

    /// <summary>Whether a kept level holds <paramref name="hero"/>'s corpse: it is that level's until its memory ends.</summary>
    public bool HoldsCorpse(string hero) => _kept.Values.Any(l => l.Corpses.ContainsKey(hero));

    /// <summary><paramref name="hero"/>'s corpse lies on no kept level any more (he died again elsewhere: one corpse a hero).</summary>
    public void CorpseMoved(string hero)
    {
        foreach (var level in _kept.Values)
            level.Corpses.Remove(hero);
    }
}

/// <summary>Tells <see cref="LevelMemory"/> each level that starts, and whether this server is hosted.</summary>
[SideService(Side.Server)]
public sealed class LevelMemoryLifecycle(LevelMemory memory, HostService host) : IGameLifecycle, ISaveCustom
{
    /// <summary>
    /// A hot reload (plan_descent_logic L35) carries the levels this process keeps (L27): before it
    /// a reload ended every level's memory, and a level left after it came back new.
    /// </summary>
    void ISaveCustom.OnSave(ISaveWriter writer) => memory.Save(writer);

    void ISaveCustom.OnRestore(ISaveReader reader) => memory.Restore(reader);

    /// <summary>After the host service (First + 10) decides the mode, before the level is read (First + 50) or built.</summary>
    public const int Order = ModStages.First + 45;

    public int LifecycleOrder => Order;

    public void OnLevelInitPreEntity(string mapName) => memory.Enter(mapName, host.Mode == HostingMode.Hosted);
}
