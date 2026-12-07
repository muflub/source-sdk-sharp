using System.Globalization;

using SourceSharp.Abi;
using SourceSharp.Ai;
using SourceSharp.Server;
using SourceSharp.Shared;

using TF2.Descent.Ai.Level;
using TF2.Descent.Ai.Roster;
using TF2.Descent.Server.Horde.Boss;
using TF2.Descent.Server.Skills;
using TF2.Descent.Shared;

namespace TF2.Descent.Server.Horde;

/// <summary>
/// Summoned allies in the level's horde (plan_descent_logic 8.6, the coordinator's ruling of 2026-12-05;
/// <see cref="ISkillSummons"/>, the <c>summon</c> primitive's world). Each ally is a new roster row on the heroes'
/// side (<see cref="RobotRoster.Summon"/>), one cast's allies one pack, standing round the spot the spell marks
/// (the first on it, each later one <see cref="Spacing"/> out on the golden angle), its home its summoner's place
/// from then on, its lifetime the effect's. Each is lent a body at once where the pool has one free, under TF2's
/// teleporter sparkle (a summons is seen arriving, as a boss's adds are); one with no free body is a claimant of
/// the embodiment rules' second rung, which takes the lowest-ranked unseen body. Each frame after the horde's tick
/// (<see cref="OnThink"/>) the allies whose lifetime is over leave, with the sparkle where they stood: their rows die
/// (no kill: <c>RobotKills</c>), and the embodiment rules release their bodies at the next decision.
/// </summary>
[HotReload(HotReload.Transient, "counters for the dev readout, which start again")]
[SideService(Side.Server, As = [typeof(ISkillSummons)])]
public sealed class HordeSummons(IHordeCurrent horde, IHordeClock clock, IHordeRules rules, IBossWorld world, ILog log)
    : ISkillSummons, IFrameLifecycle
{
    /// <summary>After the horde's tick and the status effects (First + 505), before the kill seam's sweep (First + 540).</summary>
    public const int Order = ModStages.First + 507;

    /// <summary>
    /// How far apart one cast's allies stand: stock throws each skeleton's grenade from the burst with an offset of up
    /// to 32 on each axis (tf_weapon_spellbook.cpp:2098-2100) and a scatter after it; here a fixed ring a hull and a
    /// half apart, so no two bodies are lent on one spot.
    /// </summary>
    public const float Spacing = 48f;

    public int FrameOrder => Order;

    /// <summary>Allies put on the roster, lent a body at once, and gone at their lifetime's end, since the module started.</summary>
    public long Summoned { get; private set; }

    public long Lent { get; private set; }

    public long Expired { get; private set; }

    public int Summon(int summoner, string template, int count, double lifetimeSeconds, double? scale, Vector at, ulong seed)
    {
        if (horde.Current is not { Roster: { } roster, Level: { } level } controller)
        {
            log.Msg($"[TF2Descent/Summons] no horde this level: {count} {template} not summoned\n");
            return 0;
        }

        if (!rules.Rules.Content.Robots.Contains(template))
        {
            log.Warning($"[TF2Descent/Summons] '{template}' is not a robot template: nothing summoned\n");
            return 0;
        }

        long now = clock.Tick;
        long expires = now + (long)Math.Ceiling(lifetimeSeconds * clock.TicksPerSecond);
        AiVector centre = HordeVectors.ToAi(at);
        int room = controller.RoomNear(centre);
        int put = 0, lent = 0;
        for (int k = 0; k < count; k++)
        {
            float a = k * 2.3999632f;   // the golden angle
            float r = k == 0 ? 0f : Spacing;
            AiVector spot = centre + new AiVector(MathF.Cos(a) * r, MathF.Sin(a) * r, 0f);
            ulong s = seed + (ulong)(k + 1) * 0x9E3779B97F4A7C15UL;
            var id = roster.Summon(template, scale, room, new PackMarker(spot, a * (180f / MathF.PI)), s, Math.Max(1, controller.PartySize), summoner,
                                   expires, joinLastPack: k > 0);
            if (!id.IsValid)
            {
                log.Warning($"[TF2Descent/Summons] the roster is full ({roster.Count} of {roster.Capacity}): {count - k} {template} not summoned\n");
                break;
            }

            put++;
            world.Particle(Champions.ChampionTeleports.In, HordeVectors.ToEngine(spot + new AiVector(0f, 0f, 8f)));
            if (controller.LendByHand(id.Index, now, out _))
                lent++;
        }

        Summoned += put;
        Lent += lent;
        log.Msg(string.Create(CultureInfo.InvariantCulture,
            $"[TF2Descent/Summons] player {summoner} summoned {put} of {count} {template} into room {room} at ({at.X:0} {at.Y:0} {at.Z:0}), tick {now}, for {lifetimeSeconds:0.##} s (to tick {expires}); {lent} lent bodies, roster {roster.Count} of {roster.Capacity}\n"));
        return put;
    }

    public void OnThink(float frameTime) => Expire();

    /// <summary>The allies whose lifetime is over leave (see the class remarks); answers how many.</summary>
    public int Expire()
    {
        if (horde.Current is not { Roster: { } roster, Bodies: { } bodies })
            return 0;

        long now = clock.Tick;
        for (int i = 0; i < roster.Count; i++)
        {
            if (!roster.IsAlly(i) || now < roster.Expires(i) || roster.State(i) is RobotState.Dead or RobotState.Empty)
                continue;
            AiVector where = roster.Body(i) is int b and > 0 ? bodies.Body(b).Position : roster.Position(i);
            world.Particle(Champions.ChampionTeleports.Out, HordeVectors.ToEngine(where + new AiVector(0f, 0f, 8f)));
            log.Msg(string.Create(CultureInfo.InvariantCulture,
                $"[TF2Descent/Summons] {roster.Id(i)} {roster.Template(i)}, player {roster.Summoner(i)}'s, leaves at the end of its lifetime, tick {now} (body {roster.Body(i)})\n"));
        }

        int n = roster.Expire(now);
        Expired += n;
        return n;
    }
}
