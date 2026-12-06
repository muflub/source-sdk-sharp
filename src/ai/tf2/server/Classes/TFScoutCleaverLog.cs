using System.Globalization;
using SourceSharp.Abi;
using SourceSharp.Ai.Server.Senses;
using SourceSharp.Server;
using SourceSharp.Shared;
using TF2.Server.Combat;
using TF2.Shared;
using TF2.Shared.Combat;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary><c>ai_tf_scout_cleaver_log</c>: 1, a console line for each cleaver thrown and each that struck (<see cref="TFScoutCleaverLog"/>).</summary>
[ConVar("ai_tf_scout_cleaver_log", "0", Help = "1: a console line for each cleaver a player throws and each that strikes a player (the cleaver aim A/B's per-throw log)", Flags = ConVarFlags.Cheat)]
public sealed class TFScoutCleaverLogConVar : BoolConVar { }

/// <summary>
/// The cleaver aim A/B's per-throw log (<c>ai_tf_scout_cleaver_aim</c>'s arms, lane r5sct): with
/// <see cref="TFScoutCleaverLogConVar"/> on, a line when a player's cleaver leaves (the arsenal's shot of
/// <c>tf_weapon_cleaver</c>) naming the aim, the enemy nearest the thrower's view line and how far off it is, and a line when a
/// cleaver strikes a player (the hit the damage layer recorded as the cleaver's own, not its bleed), naming the throw it was.
/// A measurement: no bot reads it.
/// </summary>
[SideService(Side.Server)]
public sealed class TFScoutCleaverLog(TFScoutCleaverLogConVar on, TFScoutCleaverAimConVar aim, WeaponCatalog weapons, VisionPass vision, IEnginePlayers players,
                                      TFDamageRecords records, IEngineFrame frame, ILog log) : IPlayerWeaponEventHook, IPlayerHurtHook, IOrderedHook
{
    /// <summary>Among the hooks after the damage and weapon tallies (+937, +941) and the Sniper's hit tally (+948), a measurement.</summary>
    public int HookOrder => ModStages.First + 960;

    /// <summary>The cleaver's class, the weapon whose shot is a throw.</summary>
    public const string CleaverClass = "tf_weapon_cleaver";

    /// <summary>
    /// An enemy further off the thrower's view line (in the flat) than this is no mark of the throw: wide enough for a mark
    /// crossing at 400 u/s led over the dragged flight (14 degrees at 1,000 u, 16 at 1,500 u), so no aim's marks read none
    /// for its lead.
    /// </summary>
    public const float MarkDegrees = 25f;

    /// <summary>An enemy further than a cleaver flies (about 2,100 u level, <see cref="ScoutDraggedReach"/>) is no mark.</summary>
    public const float ScoutDraggedReach = 2100f;

    private readonly int[] _lastThrow = new int[VisionPass.Slots];
    private readonly int[] _lastThrowTick = new int[VisionPass.Slots];
    private int _throws;

    public void OnWeaponEvent(EntityHandle player, int weaponType, PlayerWeaponEvent e, int count)
    {
        int slot = player.EntryIndex;
        if (!on.Value || e != PlayerWeaponEvent.Fired || (uint)slot >= (uint)VisionPass.Slots || weapons.ByIndex(weaponType)?.Name != CleaverClass
            || vision.ReadOf(slot) is not { } me)
            return;
        int id = ++_throws, tick = frame.TickCount();
        (_lastThrow[slot], _lastThrowTick[slot]) = (id, tick);
        int team = players.GetTeam(player);
        var marks = new List<Mark>();
        for (int i = 1; i < VisionPass.Slots; i++)
        {
            if (i != slot && vision.ReadOf(i) is { } them && players.GetTeam(them.Player) is var other && other != team && other > 1)
                marks.Add(new Mark(i, VisionPass.Centre(them), them.Velocity, vision.SightOf(slot)?.Sees(i) ?? true));
        }

        log.Msg(Thrown(id, slot, tick, aim.Value, me.Eye, me.View, marks));
    }

    public void OnPlayerHurt(in PlayerHurt hurt)
    {
        int slot = hurt.Attacker.EntryIndex;
        if (!on.Value || hurt.Attacker == EntityHandle.None || hurt.Attacker == hurt.Player || (uint)slot >= (uint)VisionPass.Slots
            || records.LastHit(hurt.Player.EntryIndex) is not { } hit || hit.Attacker != hurt.Attacker || !Struck(hit))
            return;
        log.Msg(string.Create(CultureInfo.InvariantCulture,
                              $"[SourceSharp/Ai] cleaver struck id={_lastThrow[slot]} slot={slot} victim={hurt.Player.EntryIndex} damage={hurt.Taken} ticks={frame.TickCount() - _lastThrowTick[slot]}\n"));
    }

    /// <summary>Whether a hit is a cleaver's own strike: its weapon and its custom kind (the bleed it leaves is another kind).</summary>
    public static bool Struck(in TFHitRecord hit) => hit.Weapon == TFWeaponId.Cleaver && hit.Custom is TFDamageCustom.Cleaver or TFDamageCustom.CleaverCrit;

    /// <summary>An enemy at a throw: its slot, its body's middle, its run, and whether the thrower sees him (a human thrower: true).</summary>
    public readonly record struct Mark(int Slot, AiVector Body, AiVector Velocity, bool Seen = true);

    /// <summary>
    /// A throw's line: its id, the thrower, the aim, the look's degrees over the level, and the enemy nearest the view line (in
    /// the flat) within <see cref="MarkDegrees"/>, in the thrower's sight and within <see cref="ScoutDraggedReach"/>
    /// (its slot, the eye's distance to its body, its height over the eye, its run's speed and how far off the line), or
    /// <c>mark=none</c>.
    /// </summary>
    public static string Thrown(int id, int slot, int tick, int aim, AiVector eye, AiAngles view, IReadOnlyList<Mark> marks)
    {
        // Off the line in the flat: a throw's look is pitched up its arc, over the body it is thrown at.
        AiVector forward = VisionMath.Forward(view with { Pitch = 0f });
        Mark? best = null;
        float bestOff = MarkDegrees;
        foreach (Mark m in marks)
        {
            AiVector to = new(m.Body.X - eye.X, m.Body.Y - eye.Y, 0f);
            float len = to.Length;
            if (len < 1f || !m.Seen || (m.Body - eye).Length > ScoutDraggedReach)
                continue;
            float off = MathF.Acos(Math.Clamp(forward.Dot(to) / len, -1f, 1f)) * (180f / MathF.PI);
            if (off <= bestOff)
                (best, bestOff) = (m, off);
        }

        string mark = best is { } b
            ? string.Create(CultureInfo.InvariantCulture,
                            $"mark={b.Slot} dist={(b.Body - eye).Length:F0} flat={new AiVector(b.Body.X - eye.X, b.Body.Y - eye.Y, 0f).Length:F0} rise={b.Body.Z - eye.Z:F0} run={new AiVector(b.Velocity.X, b.Velocity.Y, 0f).Length:F0} off={bestOff:F1}")
            : "mark=none";
        return string.Create(CultureInfo.InvariantCulture, $"[SourceSharp/Ai] cleaver thrown id={id} slot={slot} tick={tick} aim={aim} up={0f - view.Pitch:F1} {mark}\n");
    }
}
