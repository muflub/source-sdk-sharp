using System.Globalization;

using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Descent.Server.Items;
using TF2.Descent.Server.Mode;
using TF2.Descent.Shared;

namespace TF2.Descent.Server.Hero;

/// <summary>
/// <c>tf2_descent_corpse</c>: a hero's corpse (plan_descent_logic WO5, death
/// plan M4), one a hero, made where he died and kept for the level's life,
/// across his respawn. It is drawn as a TF2 gravestone (no new art; the
/// hero's ragdoll fades as stock's does), not solid, takes no damage, and is
/// sent to every client (death plan Q3: everyone sees bodies) wherever it
/// stands, so the owner's client knows where his body lies for the automap.
/// Section 2's budget: one edict a hero, under "hero bodies".
/// </summary>
[ScriptedEntity(CorpseNetState.ClassName, ScriptedEntityKind.Item)]
[Precache(PrecacheKind.Model, Model)]
public sealed class CorpseEntity(IEngineEntityRender render) : ScriptedEntity
{
    /// <summary>What a corpse looks like: a TF2 prop, from the mounted TF2 content.</summary>
    public const string Model = "models/props_manor/gravestone_05.mdl";

    [NetState] public CorpseNetState State = new();

    public override bool SpawnsPhysics => false;

    public override bool TakesDamage => false;

    public override void OnSpawn()
    {
        SetModel(Model);
        SetSolidity(SolidType.None, SolidFlags.None);
        render.SetTransmitAlways(Handle, true);
    }
}

/// <summary>The engine work a corpse needs, behind one interface so the corpse rules have facts over a fake world.</summary>
public interface ICorpseWorld
{
    /// <summary>A new corpse entity at <paramref name="at"/>; null when none could be made.</summary>
    (EntityHandle Entity, CorpseNetState State)? Make(Vector at);

    void Move(EntityHandle corpse, Vector at);

    /// <summary>The corpse entity <paramref name="corpse"/> names and its state, or null: a hot reload's corpse taken up again (plan_descent_logic L35).</summary>
    (EntityHandle Entity, CorpseNetState State)? At(EntityHandle corpse);

    void Remove(EntityHandle corpse);

    /// <summary>
    /// The floor under <paramref name="at"/>: where a line straight down through the world's
    /// brushes first meets one, or <paramref name="at"/> itself when none is below.
    /// </summary>
    Vector Ground(Vector at);
}

/// <summary>The engine's corpses: <see cref="CorpseEntity"/> made, moved and removed.</summary>
[SideService(Side.Server, As = [typeof(ICorpseWorld)])]
public sealed class EngineCorpseWorld(IEngineEntities entities, IEntityDirectory directory, IEngineWorldQuery world) : ICorpseWorld
{
    /// <summary>How far below a death the floor is looked for: a fall off a ledge into a pit, not the void under the map.</summary>
    public const float GroundReach = 4096f;

    public Vector Ground(Vector at)
    {
        // From a unit above: a hero who died standing has his origin on the floor's very face.
        var from = at + new Vector(0f, 0f, 1f);
        var hit = world.TraceLine(from, from - new Vector(0f, 0f, GroundReach + 1f), TraceMask.Brushes);
        return hit.Hit && hit.Fraction < 1f ? hit.End : at;
    }

    public (EntityHandle Entity, CorpseNetState State)? Make(Vector at)
    {
        var handle = entities.Create(CorpseNetState.ClassName);
        if (handle == EntityHandle.None)
            return null;
        entities.SetOrigin(handle, at);
        entities.Spawn(handle);
        return directory.Get(handle) is CorpseEntity corpse ? (handle, corpse.State) : null;
    }

    public void Move(EntityHandle corpse, Vector at) => entities.SetOrigin(corpse, at);

    public void Remove(EntityHandle corpse)
    {
        if (corpse != EntityHandle.None && entities.IsValid(corpse))
            entities.Remove(corpse);
    }

    public (EntityHandle Entity, CorpseNetState State)? At(EntityHandle corpse) =>
        directory.Get(corpse) is CorpseEntity c ? (corpse, c.State) : null;
}

/// <summary>A hero's corpse as a level left keeps it (plan_descent_logic L27): the owner's slot when he fell, where it lies, and whether hardcore.</summary>
public sealed record KeptCorpse(int OwnerIndex, Vector At, bool Hardcore);

/// <summary>A hero's corpse on this level: whose (the ledger's name and the owner's slot), its entity and state, where, and whether hardcore.</summary>
public sealed class HeroCorpse(string hero, int ownerIndex, EntityHandle entity, CorpseNetState state, Vector at, bool hardcore)
{
    public string Hero { get; } = hero;
    public int OwnerIndex { get; set; } = ownerIndex;
    public EntityHandle Entity { get; } = entity;
    public CorpseNetState State { get; } = state;
    public Vector At { get; set; } = at;
    public bool Hardcore { get; set; } = hardcore;
}

/// <summary>
/// LOOT YOUR OWN BODY (plan_descent_logic WO5; death plan M4; plan_tf2_rpg
/// Phase 10): every hero's corpse on the level, and the use that takes it back.
///
/// <list type="bullet">
/// <item>A death (<see cref="HeroDeathCosts"/>) leaves what the rules drop on
/// the hero's corpse, through the ledger, and stands its entity where he
/// fell. One corpse a hero: a second death merges onto the first (the ledger
/// keeps one corpse a hero; the rules are silent), and the corpse moves to
/// where he fell last.</item>
/// <item>A press of +use within <see cref="LootRange"/> units of his own
/// corpse, standing and up, takes all that fits through the ledger
/// (<see cref="IItemLedger.LootCorpse"/>); what does not fit stays, and an
/// emptied corpse is removed. Another hero's corpse is refused (D6, Q3), as
/// is a hardcore hero's, by its owner too (D7).</item>
/// <item>The corpses are the level's: a new level starts with none. The level they lay on is
/// gone for good (R5; unhosted, one process holds one map), so the ledger moves each to the Lost
/// &amp; Found in town (<see cref="IItemLedger.CorpsesLost"/>; hosted, the host does that when it
/// reaps the instance), and its owner is told so when he next stands up.</item>
/// </list>
/// </summary>
[HotReload(HotReload.Carried, "each corpse by its entity, and who is to be told")]
[SideService(Side.Server)]
public sealed class HeroCorpses(IDescentModeState mode, Heroes heroes, HeroKeys keys, IItemLedger ledger, ICorpseWorld world,
                                IDownedWorld players, ClientMessages messages, ILog log, Level.LevelMemory memory) : IGameLifecycle, ISaveCustom
{
    //-------------------------------------------------------------------------
    // A hot reload (plan_descent_logic L35): each corpse on the level by its
    // entity, and who is still to be told his corpse went to the Lost & Found.
    // The reloaded build takes each corpse up over the entity the build before
    // made; the ledger (carried too) holds what is on it.
    //-------------------------------------------------------------------------

    private List<(string Hero, int Owner, EntityHandle Entity, Vector At, bool Hardcore)>? _carried;

    void ISaveCustom.OnSave(ISaveWriter writer)
    {
        foreach (var c in _byHero.Values)
            writer.AddRow().Set("kind", "corpse").Set("hero", c.Hero).Set("owner", c.OwnerIndex).Set("entity", c.Entity).Set("at", c.At).Set("hardcore", c.Hardcore);
        foreach (string hero in _toTell)
            writer.AddRow().Set("kind", "tell").Set("hero", hero);
    }

    void ISaveCustom.OnRestore(ISaveReader reader)
    {
        _carried = [];
        foreach (var row in reader.Rows)
        {
            if (row.GetString("kind") == "tell")
                _toTell.Add(row.GetString("hero"));
            else if (row.GetString("kind") == "corpse")
                _carried.Add((row.GetString("hero"), row.GetInt("owner"), reader.Resolve(row.GetHandle("entity")), row.GetVector("at"), row.GetBool("hardcore")));
        }
    }

    public void OnLevelCarried(string mapName)
    {
        var carried = _carried;
        _carried = null;
        if (carried is null)
            return;
        foreach (var (hero, owner, entity, at, hardcore) in carried)
        {
            if (world.At(entity) is not { } stands)
            {
                log.Warning($"[TF2Descent/Corpse] {hero}'s corpse entity is gone after the reload: what is on it stays in the ledger\n");
                continue;
            }
            _byHero[hero] = new HeroCorpse(hero, owner, stands.Entity, stands.State, at, hardcore);
        }
        if (carried.Count > 0)
            log.Msg($"[TF2Descent/Corpse] {mapName}: {_byHero.Count} corpse(s) carried across the reload ({string.Join(", ", _byHero.Keys)})\n");
    }

    /// <summary>The plan's reach for the use (death plan M4).</summary>
    public const float LootRange = 96f;

    /// <summary>In TF2 Descent's downed block.</summary>
    public const int Order = ModStages.First + 953;

    public int LifecycleOrder => Order;

    private readonly Dictionary<string, HeroCorpse> _byHero = new(StringComparer.Ordinal);
    private readonly HashSet<int> _useHeld = [];
    private readonly HashSet<string> _toTell = new(StringComparer.Ordinal);

    /// <summary>
    /// What a hero whose corpse went to the Lost &amp; Found is told when he stands on the next level
    /// (the whole run's F16: it was an English line naming a console command): where to go, the
    /// resupply locker in town (<c>TownService.Use</c> reclaims there), and the fee as <c>%s1</c>.
    /// </summary>
    public const string LostToken = "#Descent_Lost_Notice";

    /// <summary>The same, when the ledger cannot say the fee (hosted: the host keeps the Lost &amp; Found).</summary>
    public const string LostTokenNoFee = "#Descent_Lost_Notice_NoFee";

    /// <summary>Every corpse on the level.</summary>
    public IReadOnlyCollection<HeroCorpse> All => _byHero.Values;

    /// <summary>The corpse of the hero the ledger names <paramref name="hero"/>, or null.</summary>
    public HeroCorpse? Of(string hero) => _byHero.GetValueOrDefault(hero);

    /// <summary>
    /// The hero in <paramref name="ownerIndex"/> died at <paramref name="at"/> and
    /// the ledger has his corpse: its entity stands on the floor below there
    /// (<see cref="ICorpseWorld.Ground"/>; made, or moved from where he fell
    /// before), counting what the ledger holds on it. Nothing stands for a
    /// corpse with nothing on it.
    /// </summary>
    public HeroCorpse? Place(int ownerIndex, string hero, Vector at, bool hardcore)
    {
        // On the floor under where he fell (the user, 2026-12-06: "death marker should be placed on
        // ground"): a hero blown up mid-air or killed falling left his gravestone hanging there.
        at = world.Ground(at);
        var held = ledger.Corpse(hero);
        bool unknown = ledger.Kind == LedgerKind.Hosted;
        if (!unknown && (held is null || held.Empty))
        {
            log.Msg($"[TF2Descent/Corpse] player {ownerIndex} left nothing to a corpse\n");
            return null;
        }

        string moved = "";
        if (_byHero.TryGetValue(hero, out var corpse))
        {
            // One corpse a hero: a death before the last one was taken moves it here, still holding
            // what that death left (the whole run's F24 read this line against the death's own).
            moved = string.Create(CultureInfo.InvariantCulture,
                $" (moved from ({corpse.At.X:0} {corpse.At.Y:0} {corpse.At.Z:0}), holding what earlier deaths left too)");
            world.Move(corpse.Entity, at);
            corpse.At = at;
            corpse.OwnerIndex = ownerIndex;
            corpse.Hardcore |= hardcore;
        }
        else
        {
            if (world.Make(at) is not { } made)
            {
                log.Warning($"[TF2Descent/Corpse] no {CorpseNetState.ClassName} could be made for player {ownerIndex}\n");
                return null;
            }
            corpse = new HeroCorpse(hero, ownerIndex, made.Entity, made.State, at, hardcore);
            _byHero[hero] = corpse;
            // One corpse a hero: one he left on a kept level merged onto this one, and lies here now (L27).
            memory.CorpseMoved(hero);
        }

        Count(corpse);
        log.Msg(string.Create(CultureInfo.InvariantCulture,
            $"[TF2Descent/Corpse] player {ownerIndex}'s corpse stands at ({at.X:0} {at.Y:0} {at.Z:0}): {Describe(held)}{moved}{(corpse.Hardcore ? ", hardcore: lootable by nobody" : "")}\n"));
        return corpse;
    }

    /// <summary>Each frame: a hero who presses +use near a corpse loots his own, or is told whose it is.</summary>
    public void Think()
    {
        if (!mode.Active)
            return;
        foreach (var hero in heroes.All)
        {
            int index = hero.PlayerIndex;
            if (_toTell.Count > 0 && players.IsAlive(hero.Player) && keys.Of(index) is { } who && _toTell.Remove(who))
                Tell(index, who);
            bool held = players.IsAlive(hero.Player) && players.HoldingUse(hero.Player);
            bool pressed = held && _useHeld.Add(index);
            if (!held)
                _useHeld.Remove(index);
            if (pressed && !hero.Downed)
                _ = Use(index);
        }
    }

    private void Tell(int index, string hero)
    {
        if (ledger.ReclaimFee(hero) is { } fee)
            messages.Notice(index, LostToken, fee.ToString(CultureInfo.InvariantCulture));
        else
            messages.Notice(index, LostTokenNoFee);
    }

    /// <summary>
    /// A use by the hero in <paramref name="playerIndex"/>: his own corpse in
    /// reach is looted; another's in reach is refused by name. Answers what
    /// happened, for the dev command and the facts.
    /// </summary>
    public async Task<string> Use(int playerIndex)
    {
        if (heroes.Of(playerIndex) is not { } hero || keys.Of(playerIndex) is not { } key)
            return "no hero";
        Vector here = players.Origin(hero.Player);
        var near = _byHero.Values.Where(c => (c.At - here).Length <= LootRange).OrderBy(c => (c.At - here).Length).ToList();
        if (near.FirstOrDefault(c => c.Hero == key) is not { } mine)
        {
            if (near.FirstOrDefault() is { } other)
            {
                messages.Notice(playerIndex, $"That is player {other.OwnerIndex}'s body: only its owner can loot it");
                return $"refused: player {other.OwnerIndex}'s body";
            }
            return "no corpse in reach";
        }
        if (mine.Hardcore)
        {
            messages.Notice(playerIndex, "A hardcore hero's body cannot be looted");
            return "refused: hardcore";
        }

        var answer = await ledger.LootCorpse(key);
        if (!answer.Ok)
        {
            log.Warning($"[TF2Descent/Corpse] player {playerIndex}'s loot was refused: {answer.Reason}\n");
            messages.Notice(playerIndex, "Your body could not be looted: " + answer.Reason);
            return "refused: " + answer.Reason;
        }

        var left = ledger.Corpse(key);
        // What stayed is said: a full backpack recovered nothing and read "Recovered 0 item(s)" beside
        // a body still holding everything (the user, 2026-12-06).
        messages.Notice(playerIndex, left is { Items.Count: > 0 } stayed
            ? $"Recovered {answer.Recovered} item(s): your backpack is full, {stayed.Items.Count} stay on your body"
            : $"Recovered {answer.Recovered} item(s)");
        // Hosted, the ledger cannot list what stayed: a loot the host took ends the corpse.
        if (left is null)
        {
            world.Remove(mine.Entity);
            _byHero.Remove(key);
            log.Msg($"[TF2Descent/Corpse] player {playerIndex} recovered {answer.Recovered} item(s): the corpse is empty and gone\n");
            return $"recovered {answer.Recovered}, corpse gone";
        }
        Count(mine);
        log.Msg($"[TF2Descent/Corpse] player {playerIndex} recovered {answer.Recovered} item(s); {Describe(left)} stay on the corpse\n");
        return $"recovered {answer.Recovered}, {left.Items.Count} stay";
    }

    /// <summary>Every corpse, one line each, for <c>tf2_descent_corpses</c>.</summary>
    public IEnumerable<string> Lines() =>
        _byHero.Values.Select(c => string.Create(CultureInfo.InvariantCulture,
            $"{c.Hero} (player {c.OwnerIndex}) at ({c.At.X:0} {c.At.Y:0} {c.At.Z:0}) {c.Entity}: {Describe(ledger.Corpse(c.Hero))}{(c.Hardcore ? ", hardcore" : "")}"))
        .Concat(heroes.All.Select(h => keys.Of(h.PlayerIndex)).OfType<string>().Distinct()
            .Select(k => (Key: k, Lost: ledger.LostAndFound(k))).Where(x => x.Lost is not null)
            .Select(x => string.Create(CultureInfo.InvariantCulture,
                $"{x.Key} in the Lost & Found: {Describe(x.Lost)}, fee {ledger.ReclaimFee(x.Key)}")));

    private void Count(HeroCorpse corpse)
    {
        corpse.State.OwnerIndex = (byte)Math.Clamp(corpse.OwnerIndex, 0, 127);
        corpse.State.Hardcore = corpse.Hardcore;
        corpse.State.Items = ledger.Corpse(corpse.Hero) is { } held ? (short)Math.Min(held.Items.Count, short.MaxValue) : (short)-1;
    }

    private static string Describe(LedgerCorpse? held) =>
        held is null ? "contents unknown (the ledger lists no corpse)"
        : $"{held.Items.Count} item(s) [{string.Join(' ', held.Items)}] and {held.Australium} Australium";

    /// <summary>
    /// Hosted: the host's reap moved <paramref name="hero"/>'s corpse to its Lost &amp; Found (<see cref="HostedLostNotices"/>
    /// read <paramref name="entries"/> new entries there): he is told as an unhosted hero is when his level goes.
    /// </summary>
    public void LostOnHost(string hero, int entries)
    {
        _toTell.Add(hero);
        log.Msg($"[TF2Descent/Corpse] {hero}'s corpse went to the host's Lost & Found ({entries} new item(s))\n");
    }

    /// <summary>
    /// The level is left: its corpses lie on it still, kept with it for re-entry when this process keeps
    /// the levels it leaves (L27); the ledger holds what is on them.
    /// </summary>
    public void OnLevelShutdownPreEntity()
    {
        if (memory.Leaving() is not { } kept)
            return;
        kept.Corpses.Clear();
        foreach (var c in _byHero.Values)
        {
            kept.Corpses[c.Hero] = new KeptCorpse(c.OwnerIndex, c.At, c.Hardcore);
            log.Msg($"[TF2Descent/Corpse] player {c.OwnerIndex}'s corpse stays on {kept.Map} with its level: {Describe(ledger.Corpse(c.Hero))}\n");
        }
    }

    /// <summary>
    /// A new level: a corpse whose level is gone went with it, and what was on it to the Lost &amp; Found
    /// (R5). Unhosted, a level left is kept until the process ends or a new seed takes its depth (L27), so
    /// only the corpses no kept level holds go; the rest stay on their levels.
    /// </summary>
    public void OnLevelInit(string mapName)
    {
        foreach (string hero in ledger.CorpsesLost(hero => !memory.HoldsCorpse(hero)))
        {
            _toTell.Add(hero);
            log.Msg($"[TF2Descent/Corpse] {hero}'s corpse went with its level: {Describe(ledger.LostAndFound(hero))} in the Lost & Found, fee {ledger.ReclaimFee(hero)}\n");
        }

        _byHero.Clear();
        _useHeld.Clear();
    }

    /// <summary>A level entered again: each corpse it kept stands where it lay, holding what the ledger holds on it (L27).</summary>
    public void OnLevelReady(string mapName)
    {
        if (memory.Kept(mapName) is not { Corpses.Count: > 0 } kept)
            return;
        foreach (var (hero, place) in kept.Corpses.ToList())
        {
            var held = ledger.Corpse(hero);
            if (held is null || held.Empty)
            {
                kept.Corpses.Remove(hero);
                continue;
            }
            if (world.Make(place.At) is not { } made)
            {
                log.Warning($"[TF2Descent/Corpse] no {CorpseNetState.ClassName} could be made for {hero}'s kept corpse\n");
                continue;
            }
            var corpse = new HeroCorpse(hero, place.OwnerIndex, made.Entity, made.State, place.At, place.Hardcore);
            _byHero[hero] = corpse;
            Count(corpse);
            log.Msg(string.Create(CultureInfo.InvariantCulture,
                $"[TF2Descent/Corpse] player {place.OwnerIndex}'s corpse lies where he left it on {mapName}, at ({place.At.X:0} {place.At.Y:0} {place.At.Z:0}): {Describe(held)}\n"));
        }
    }
}
