using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using TF2.Server.Combat;

namespace SourceSharp.Ai.TF2;

/// <summary>
/// The damage each player has dealt, for the per-class harness's measure (<c>/ai/classes</c>, P7 step 5): the mod's
/// scoreboard stats do not count damage (no lane increments <c>TFStat.Damage</c>), so the hits are tallied here as the
/// damage hooks tell them, a player's and a building's alike, a player's own blast on himself not counted. Read by the
/// route only; no bot reads it.
/// </summary>
[SideService(Side.Server)]
public sealed class TFDamageTally : IPlayerHurtHook, IEntityHurtHook, IOrderedHook
{
    /// <summary>Among the hooks: after the mods' own, a measurement.</summary>
    public int HookOrder => ModStages.First + 937;

    private readonly long[] _dealt = new long[SourceSharp.Ai.Server.Senses.VisionPass.Slots];

    public void OnPlayerHurt(in PlayerHurt hurt) => Tally(hurt.Attacker, hurt.Player, hurt.Taken);

    public void OnEntityHurt(in EntityHurt hurt) => Tally(hurt.Attacker, hurt.Victim, hurt.Taken);

    private void Tally(EntityHandle attacker, EntityHandle victim, int taken)
    {
        int slot = attacker.EntryIndex;
        if (taken <= 0 || attacker == EntityHandle.None || attacker == victim || (uint)slot >= (uint)_dealt.Length)
            return;
        _dealt[slot] += taken;
    }

    /// <summary>The damage the player in <paramref name="slot"/> has dealt to others since this service was made.</summary>
    public long Dealt(int slot) => (uint)slot < (uint)_dealt.Length ? _dealt[slot] : 0;
}

/// <summary>
/// The damage each player has dealt to other players by the weapon that dealt it (round 2's class measures: the Heavy's Fat
/// Scout fights with his shotgun, a share of his damage), as the damage layer recorded the hit (<see cref="TFDamageRecords"/>:
/// it notes the hit before the hurt hook runs, so the victim's last hit is this one). A player's own blast on himself is not
/// counted. Read by the route only; no bot reads it.
/// </summary>
[SideService(Side.Server)]
public sealed class TFWeaponDamageTally(TFDamageRecords records) : IPlayerHurtHook, IOrderedHook
{
    /// <summary>Among the hooks: after the mods' own and the damage tally, a measurement.</summary>
    public int HookOrder => ModStages.First + 941;

    /// <summary>The weapon of a hit the records do not name (another attacker's last hit, none).</summary>
    public const string Unnamed = "unnamed";

    private readonly Dictionary<string, long>?[] _dealt = new Dictionary<string, long>?[SourceSharp.Ai.Server.Senses.VisionPass.Slots];

    public void OnPlayerHurt(in PlayerHurt hurt)
    {
        int slot = hurt.Attacker.EntryIndex;
        if (hurt.Taken <= 0 || hurt.Attacker == EntityHandle.None || hurt.Attacker == hurt.Player || (uint)slot >= (uint)_dealt.Length)
            return;
        string weapon = records.LastHit(hurt.Player.EntryIndex) is { } hit && hit.Attacker == hurt.Attacker && hit.WeaponName.Length > 0
            ? hit.WeaponName
            : Unnamed;
        Dictionary<string, long> by = _dealt[slot] ??= new Dictionary<string, long>(StringComparer.Ordinal);
        by[weapon] = by.GetValueOrDefault(weapon) + hurt.Taken;
    }

    /// <summary>The damage the player in <paramref name="slot"/> has dealt to other players, by weapon name, since this service was made.</summary>
    public IReadOnlyDictionary<string, long> Of(int slot)
        => (uint)slot < (uint)_dealt.Length && _dealt[slot] is { } by ? by : new Dictionary<string, long>();
}
