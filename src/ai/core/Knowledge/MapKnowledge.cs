using System.Collections.Immutable;

namespace SourceSharp.Ai;

/// <summary>What a weapon's second trigger does, as far as a bot fights with it (§5.4, ruling 2026-11-03).</summary>
public enum AltFireKind : byte
{
    /// <summary>Nothing that hurts anyone: no second trigger, a pistol's or a .357's; a crossbow's scope; an RPG's laser.</summary>
    None = 0,

    /// <summary>A contact grenade on an arc: it goes off on what it first touches, and its blast is the bot's own problem too.</summary>
    Lob,

    /// <summary>A flat ball that hurts what it touches and flies on: aimed as a direct hit.</summary>
    Ball,

    /// <summary>Both barrels: more shot, wider, from the clip.</summary>
    Double,

    /// <summary>A fused grenade, underhand: a lob standing, a roll along the floor ducked.</summary>
    Underhand,
}

/// <summary>A weapon's second trigger, from the classes it runs on (§5.4).</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Speed">How fast it leaves, 0 for shot.</param>
/// <param name="Gravity">What pulls it down, units/s²; 0 flies flat.</param>
/// <param name="BlastRadius">How far its blast reaches, the shooter too; 0 no blast.</param>
/// <param name="Damage">What it does at its best.</param>
/// <param name="AmmoCost">What a press costs.</param>
/// <param name="FromClip">It is paid for from the clip, not a pool of its own.</param>
public readonly record struct AltFireFacts(AltFireKind Kind, float Speed = 0f, float Gravity = 0f, float BlastRadius = 0f, float Damage = 0f, int AmmoCost = 1, bool FromClip = false);

/// <summary>
/// What a weapon kind is, as a player who knows the game knows it (plan_hl2mp_ai
/// §5.0, ruling 2026-11-01): its clip, how fast it fires, how long its reload
/// takes and whether others hear it, whether it reloads shell by shell, how
/// fast its projectile flies (0 for hitscan), what pulls that projectile down
/// (<c>ProjectileGravity</c>, units/s², 0 flies flat: a grenade launcher's arc)
/// and how long a charge takes (<c>ChargeSeconds</c>, 0 none: a sniper rifle's,
/// a bow's; plan_bots_teams_tf2 C.2). The binding reads every number from the
/// classes the weapons run on.
/// </summary>
public readonly record struct WeaponFacts(int Kind, string Name, int ClipSize, float CadenceSeconds, float ReloadSeconds, bool ReloadAudible,
                                          bool ShellByShell, float ProjectileSpeed, AltFireFacts Alt = default, float ProjectileGravity = 0f,
                                          float ChargeSeconds = 0f, float LaunchUp = 0f)
{
    /// <summary>Whether the weapon has a clip to estimate (a melee weapon, a grenade or the RPG fires from its reserve).</summary>
    public bool HasClip => ClipSize > 0;
}

/// <summary>The game's weapon table as the core reads it: by the binding's weapon kind.</summary>
public sealed class WeaponKnowledge
{
    private readonly WeaponFacts?[] _byKind;

    public WeaponKnowledge(IEnumerable<WeaponFacts> facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        All = [.. facts];
        int max = All.Length == 0 ? 0 : All.Max(f => f.Kind) + 1;
        _byKind = new WeaponFacts?[max];
        foreach (WeaponFacts f in All)
        {
            if (f.Kind < 0)
                throw new ArgumentException($"{f.Name} has no kind", nameof(facts));
            _byKind[f.Kind] = f;
        }
    }

    public ImmutableArray<WeaponFacts> All { get; }

    public bool TryGet(int kind, out WeaponFacts facts)
    {
        if ((uint)kind < (uint)_byKind.Length && _byKind[kind] is { } f)
        {
            facts = f;
            return true;
        }

        facts = default;
        return false;
    }
}

/// <summary>What a static item spawn holds.</summary>
public enum ItemKind : byte
{
    Other = 0,
    Weapon,
    Health,
    Armour,
    Ammo,
    Charger,

    /// <summary>The packs of a game that sizes them (plan_bots_teams_tf2 C.2, TF2's three of each).</summary>
    HealthSmall,
    HealthMedium,
    HealthLarge,
    AmmoSmall,
    AmmoMedium,
    AmmoLarge,
}

/// <summary>A static item spawn the map places (§5.0): where, what, and how long it takes to come back.</summary>
public readonly record struct ItemSpawn(int Index, string ClassName, ItemKind Kind, AiVector Position, float RespawnSeconds, int WeaponKind = -1);

/// <summary>A team's own spawn point (plan_bots_teams_tf2 B.5), by the game's team number.</summary>
public readonly record struct TeamSpawn(int Team, AiVector Position);

/// <summary>What a team's own volume of the map is (plan_bots_teams_tf2 C.7, P6 step 5).</summary>
public enum ZoneKind : byte
{
    /// <summary>Where the team respawns: the other team may not be fought in it, and a player may change class in their own.</summary>
    RespawnRoom = 0,

    /// <summary>A cabinet's volume that refills health and ammunition when stood in (TF2's resupply), the team's own.</summary>
    Resupply,

    /// <summary>
    /// A volume that kills whoever stands in it (a death pit's <c>trigger_hurt</c>, as hurt as the map set it): the zone's team is
    /// the team it hurts, 0 for every team (a TF2 trigger behind a team filter kills that team only).
    /// </summary>
    Hurt,

    /// <summary>
    /// A volume no building may be put in (TF2's <c>func_nobuild</c>): for the team it names, or every team's (team 0). A
    /// builder knows the map's no-build areas as a player does: the blueprint turns red there.
    /// </summary>
    NoBuild,
}

/// <summary>A volume of the map that belongs to a team (plan_bots_teams_tf2 C.7), as its brush's bounds; team 0 is every team's.</summary>
public readonly record struct TeamZone(int Team, ZoneKind Kind, AiVector Mins, AiVector Maxs)
{
    /// <summary>Whether <paramref name="p"/> lies inside the volume.</summary>
    public bool Contains(AiVector p)
        => p.X >= Mins.X && p.X <= Maxs.X && p.Y >= Mins.Y && p.Y <= Maxs.Y && p.Z >= Mins.Z && p.Z <= Maxs.Z;
}

/// <summary>
/// What every bot knows of a map before it plays (§5.0): the item spawns, the
/// player spawns and the teams' own spawns from the entity lump, and the weapon table. Immutable,
/// shared by every bot of the map. Anything dynamic (an item there now, a
/// player anywhere) comes only through perception.
/// </summary>
public sealed class MapKnowledge(string map, ImmutableArray<ItemSpawn> items, ImmutableArray<AiVector> spawns, WeaponKnowledge weapons,
                                  ImmutableArray<TeamSpawn> teamSpawns = default, AbilityTable abilities = default,
                                  ObjectiveKnowledge? objectives = null, ImmutableArray<TeamZone> teamZones = default,
                                  BodyKnowledge? bodies = null)
{
    public string Map { get; } = map;

    public ImmutableArray<ItemSpawn> Items { get; } = items;

    public ImmutableArray<AiVector> Spawns { get; } = spawns;

    /// <summary>The teams' own spawns, empty on a map with none (the deathmatch spawns are <see cref="Spawns"/>).</summary>
    public ImmutableArray<TeamSpawn> TeamSpawns { get; } = teamSpawns.IsDefault ? [] : teamSpawns;

    public WeaponKnowledge Weapons { get; } = weapons;

    /// <summary>The game's abilities, by row (plan_bots_teams_tf2 C.3): empty for a game with none.</summary>
    public AbilityTable Abilities { get; } = abilities;

    /// <summary>The map's objectives (plan_bots_teams_tf2 C.6): none on a map without.</summary>
    public ObjectiveKnowledge Objectives { get; } = objectives ?? new ObjectiveKnowledge([]);

    /// <summary>The teams' own volumes (plan_bots_teams_tf2 C.7: the respawn rooms, the resupply cabinets), empty on a map with none.</summary>
    public ImmutableArray<TeamZone> TeamZones { get; } = teamZones.IsDefault ? [] : teamZones;

    /// <summary>The game's bodies by class (plan_bots_teams_tf2_part_g G.2.1): everybody at <see cref="BodyKnowledge.DefaultRunSpeed"/> for a game that names none.</summary>
    public BodyKnowledge Bodies { get; } = bodies ?? BodyKnowledge.Default();

    /// <summary>A map with nothing on it (a fact's, or a level without navigation).</summary>
    public static MapKnowledge Empty(WeaponKnowledge weapons) => new("", [], [], weapons);
}
