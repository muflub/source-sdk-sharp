//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Server.Interop;

namespace SourceSharp.Ai.Server.Senses;

/// <summary>
/// <c>ai_bot_hitsound</c>: 1, the bots play with the hit sound on (stock's <c>tf_dingalingaling</c>, off by default,
/// tf_hud_account.cpp:88; coordinator's ruling 2026-11-27: on, as most players enable hit sounds): a hit nobody saw still
/// tells its bot that someone took it. A game whose client has no hit sound (HL2MP) gives none whatever this says.
/// </summary>
[ConVar("ai_bot_hitsound", "1", Help = "1 (most players enable hit sounds): bots hear their hit sound (tf_dingalingaling): a hit they did not see tells them someone took it; 0: stock's default, off")]
public sealed class AiBotHitSoundConVar : BoolConVar { }

/// <summary>
/// <c>ai_bot_hit_use</c>: 1, a bot uses what its hits showed it (lane r3hit's step 3): a body hit out of its sight is placed
/// there, a hit nobody saw is placed at its own blast, a building hit is known. 0, the control: the hits tell only the
/// damage, a cue on a Spy and the engagement.
/// </summary>
[ConVar("ai_bot_hit_use", "1", Help = "1: bots place what their hits showed (a body, their own blast, a building); 0: hits tell only the damage, a Spy's cue and the engagement")]
public sealed class AiBotHitUseConVar : BoolConVar { }

/// <summary>
/// What a bot's client shows of a hit it dealt (lane r3hit), stock TF2's:
/// <list type="bullet">
/// <item>The damage number (<c>hud_combattext</c>, on by default, tf_hud_account.cpp:79), drawn over the body
/// (its origin, :630-639), only when a brush-only line from the body's middle to the attacker's eye is clear
/// (:622-625, "so it's not a cheat") and only on the screen (:1122): here, in the bot's field of view.</item>
/// <item>The hit sound (<c>tf_dingalingaling</c>, :573-617): heard whatever the line, but saying neither who nor where
/// (its pitch is 100 at every damage by default, :90-91). <see cref="AiBotHitSoundConVar"/> says whether the bots play with it.</item>
/// <item>Neither for a self-hit (:545), nor for an enemy Spy cloaked or dressed in the attacker's team unless his Dead
/// Ringer is ready (:549-563): the game's <see cref="IBotGameView.HitShown"/>.</item>
/// <item>A crit's sound in the attacker's ears (c_tf_player.cpp:276, :10857-10965), whatever the line, but not for a
/// disguised victim (:10895).</item>
/// <item>Blood on the body for a bullet, a blade or a club, flames for fire, where the bot could see it and the game shows
/// them (<see cref="HitFeedback.Blood"/>, <see cref="HitFeedback.Flames"/>: TF2 draws no blood on a Spy dressed in the
/// attacker's team, tf_player.cpp:8395-8398, :10805-10806). Flames on a body drawn as a teammate are the Spy tell.</item>
/// <item>HL2MP's client draws no number and plays no hit sound (<see cref="PlainBotGameView.HitShown"/>): a hit marks a body in
/// view, blood or the bot's own blast throwing it, and the event carries the weapon's damage, which its player knows.</item>
/// <item>For a building, <c>npc_hurt</c> (tf_obj.cpp:2054-2080) through the same feedback: the number and the sound, no
/// Spy rule, the crit only as the number's size.</item>
/// </list>
/// A hit that showed no body is placed, when the bot's own blast did it, at the blast (the inflictor's place: its rocket's,
/// its pipe's), which the bot saw or heard go off and whose reach the victim stood in. Nothing else is: a sentry's shell
/// opens its scope at the sentry (TFSentryGun's shot), and an arrow, a flare or a cleaver at the body it struck, a place
/// no player watching elsewhere knows. Nothing else of the hit reaches the bot: not the health
/// left, which no client is sent of an enemy it is not healing or aiming at.
/// </summary>
[SideService(Side.Server)]
public sealed class HitSense(VisionPass vision, ITraceQueries traces, DamageInflictors inflictors, DamageHitGroups hitGroups, IBotGame game,
                             IEngineEntities entities, AiBotHitSoundConVar hitSound, AiBotHitUseConVar use)
{
    /// <summary><c>MASK_SOLID_BRUSHONLY</c> (bspflags.h): solid, moveable, window and grate brushes; no body stops it.</summary>
    public const uint BrushOnlyMask = 0x1 | 0x2 | 0x8 | 0x4000;

    /// <summary>What followed an unexpected hit is counted for this long (the brief's five seconds).</summary>
    public const float FollowSeconds = 5f;

    private readonly List<ThingRead> _things = new();
    private readonly Dictionary<(int Bot, int Victim), int> _followUntil = new();
    private readonly Dictionary<(int Bot, int Victim), int> _spyUntil = new();

    /// <summary>Hits told to bots, and of them: with a number, a body and no number (blood), nobody's, a building's.</summary>
    public int Told { get; private set; }

    public int Numbers { get; private set; }

    public int BledOnly { get; private set; }

    public int Anonymous { get; private set; }

    public int Buildings { get; private set; }

    /// <summary>Hits told on a player the bot did not hold in sight: the unexpected ones (the brief's step 4).</summary>
    public int Unexpected { get; private set; }

    /// <summary>The bot's damage on, and its kills of, a victim within <see cref="FollowSeconds"/> of an unexpected hit on him.</summary>
    public int FollowDamage { get; private set; }

    public int FollowKills { get; private set; }

    /// <summary>Hits that showed flames on an enemy drawn as the bot's teammate, and those Spies the bot killed within <see cref="FollowSeconds"/>.</summary>
    public int SpyUnmasks { get; private set; }

    public int SpyKills { get; private set; }

    /// <summary>
    /// What the attacker's client shows of a hit (the type's summary), pure: the cues, where they place it, the number.
    /// <paramref name="sees"/> is the line and the screen for the body at <paramref name="body"/>; <paramref name="blood"/>
    /// and <paramref name="flames"/> whether the hit shows blood or flames on it; <paramref name="shot"/> the bot's own shot's landing, when one did it.
    /// </summary>
    public static (HitCues Cues, AiVector At, float Amount) Cues(HitFeedback feedback, int amount, bool sees, AiVector body, bool blood, bool flames, bool ding, AiVector? shot)
    {
        if (amount <= 0)
            return (HitCues.None, default, 0f);
        bool shown = (feedback & HitFeedback.Shown) != 0;
        HitCues cues = HitCues.None;
        AiVector at = default;
        float number = 0f;
        if (shown && sees)
        {
            (cues, at, number) = (HitCues.Number | HitCues.Placed, body, amount);
        }

        if ((blood || flames) && sees)
            (cues, at) = (cues | HitCues.Bled | HitCues.Placed | (flames ? HitCues.Burned : HitCues.None), body);
        if ((feedback & HitFeedback.Crit) != 0)
            cues |= HitCues.Crit;
        if (shown && ding)
            cues |= HitCues.Ding;
        if ((cues & HitCues.Placed) == 0 && (cues & (HitCues.Ding | HitCues.Crit)) != 0 && shot is { } s)
            (cues, at) = (cues | HitCues.Placed, s);
        return (cues, at, number);
    }

    /// <summary>Whether a bot told <paramref name="cues"/> was shown whose body it was: the number's, or the blood's.</summary>
    public static bool ShowsBody(HitCues cues) => (cues & (HitCues.Number | HitCues.Bled)) != 0;

    /// <summary>
    /// <paramref name="e"/> as a bot is told it when the use is off (<see cref="AiBotHitUseConVar"/> 0): a hit on a body keeps
    /// its number and its cues but no place; a hit that showed no body, and a building's, tell nothing.
    /// </summary>
    public static AiEvent? Unused(in AiEvent e)
    {
        HitCues cues = e.Cues;
        if (!ShowsBody(cues) || (cues & HitCues.Building) != 0)
            return null;
        return e with { Code = (int)(cues & ~HitCues.Placed), Position = default };
    }

    /// <summary>Whether damage of <paramref name="kind"/> shows on a body (blood, or flames).</summary>
    public static bool Bleeds(DamageType kind) => (kind & (DamageType.Bullet | DamageType.Slash | DamageType.Club)) != 0;

    /// <summary>
    /// The bot <paramref name="bot"/>'s hit on the player <paramref name="victim"/> (actor <paramref name="victimActor"/>,
    /// in <paramref name="victimSlot"/>) as its client showed it, or null when it showed nothing. <paramref name="fovDeg"/> is
    /// the bot's field of view: its screen.
    /// </summary>
    public AiEvent? OfPlayer(ActorId bot, EntityHandle attacker, ActorId victimActor, int victimSlot, EntityHandle victim, int amount, DamageType kind,
                             float fovDeg, Tick tick)
    {
        if (attacker == victim || vision.ReadOf(bot.Slot) is not { } me)
            return null;
        bool critical = hitGroups.Critical;
        HitFeedback feedback = game.View.HitShown(attacker, victim, critical);
        AiVector body = Vec(entities.GetOrigin(victim));
        AiVector middle = vision.ReadOf(victimSlot) is { } them ? VisionPass.Centre(them) : body + new AiVector(0f, 0f, 36f);
        bool sees = Sees(in me, middle, body, fovDeg);
        bool blood = ((feedback & HitFeedback.Blood) != 0 && Bleeds(kind)) || (feedback & HitFeedback.Body) != 0,
             flames = (feedback & HitFeedback.Flames) != 0 && (kind & DamageType.Burn) != 0;
        (HitCues cues, AiVector at, float number) = Cues(feedback, amount, sees, body, blood, flames, hitSound.Value, Shot(attacker, kind));
        // HL2MP's: no number, but the weapon's damage the player knows, on a body he saw it mark.
        if ((feedback & HitFeedback.KnownDamage) != 0 && (cues & HitCues.Bled) != 0)
            number = amount;
        if (cues == HitCues.None)
            return null;
        Count(bot.Slot, victimSlot, cues, tick, game.View.ShownAs(attacker, victim, victimActor) != victimActor && (cues & HitCues.Burned) != 0);
        var e = AiEvent.HitSeen(bot, tick, ShowsBody(cues) ? victimActor : ActorId.None, at, number, cues);
        return use.Value ? e : Unused(in e);
    }

    /// <summary>The bot <paramref name="bot"/>'s hit on <paramref name="thing"/>, which is no player, as its client showed it; null when nothing, or it is no building.</summary>
    public AiEvent? OfThing(ActorId bot, EntityHandle attacker, EntityHandle thing, int amount, DamageType kind, bool critical, float fovDeg, Tick tick)
    {
        if (amount <= 0 || vision.ReadOf(bot.Slot) is not { } me)
            return null;
        game.View.Things(_things);
        foreach (ThingRead t in _things)
        {
            if (t.Entity != thing || t.Facts.Kind != ThingKind.Building)
                continue;
            ThingFacts drawn = t.Facts;
            if (!game.View.RenderThing(attacker, ref drawn))
                return null;
            AiVector body = drawn.Origin;
            bool sees = Sees(in me, Vec(entities.GetWorldSpaceCenter(thing)), body, fovDeg);
            (HitCues cues, AiVector at, float number) = Cues(HitFeedback.Shown, amount, sees, body, blood: false, flames: false, hitSound.Value, Shot(attacker, kind));
            if ((cues & HitCues.Number) != 0)
                cues = (cues & ~HitCues.Ding) | HitCues.Building | (critical ? HitCues.Crit : HitCues.None);
            if (cues == HitCues.None)
                return null;
            Told++;
            if ((cues & HitCues.Building) != 0)
            {
                Buildings++;
                AiEvent b = AiEvent.HitSeen(bot, tick, ActorId.None, at, number, cues, drawn.Id, new AiVector(drawn.Type, drawn.Team, drawn.Level));
                return use.Value ? b : null;
            }

            Anonymous++;
            AiEvent e = AiEvent.HitSeen(bot, tick, ActorId.None, at, 0f, cues);
            return use.Value ? e : null;
        }

        return null;
    }

    /// <summary>The bot <paramref name="botSlot"/>'s hit on <paramref name="victimSlot"/> after one it was told, or none: what followed an unexpected one.</summary>
    public void Hurt(int botSlot, int victimSlot, int amount, Tick tick)
    {
        if (_followUntil.TryGetValue((botSlot, victimSlot), out int until) && tick.Value <= until)
            FollowDamage += amount;
    }

    /// <summary>The player in <paramref name="victimSlot"/> died to the one in <paramref name="killerSlot"/>.</summary>
    public void Died(int victimSlot, int killerSlot, Tick tick)
    {
        if (_followUntil.Remove((killerSlot, victimSlot), out int until) && tick.Value <= until)
            FollowKills++;
        if (_spyUntil.Remove((killerSlot, victimSlot), out int spy) && tick.Value <= spy)
            SpyKills++;
    }

    /// <summary>A new level: the windows were the last one's.</summary>
    public void Clear()
    {
        _followUntil.Clear();
        _spyUntil.Clear();
    }

    private void Count(int botSlot, int victimSlot, HitCues cues, Tick tick, bool unmasks)
    {
        Told++;
        if ((cues & HitCues.Number) != 0)
            Numbers++;
        else if ((cues & HitCues.Bled) != 0)
            BledOnly++;
        else
            Anonymous++;
        int until = tick.Value + (int)(FollowSeconds / ServerAiSession.TickSeconds);
        if (vision.SightOf(botSlot) is not { } sight || !sight.Sees(victimSlot))
        {
            Unexpected++;
            _followUntil[(botSlot, victimSlot)] = until;
        }

        if (unmasks)
        {
            SpyUnmasks++;
            _spyUntil[(botSlot, victimSlot)] = until;
        }
    }

    /// <summary>
    /// What bot <paramref name="botSlot"/>'s two lines to building <paramref name="thing"/> answer now (the hidden-sentry stage of
    /// wave 5's Demoman lane): its sight's (<see cref="ThingSight.SightLineClear"/>), its hit number's (<see cref="Sees"/>'s brush-only
    /// line from the building's world-space centre), and whether the building is in a cone of <paramref name="fovDeg"/>. A building
    /// a hit can find unseen is one whose number's line is clear and whose sight line is not. Null when the bot or the building is
    /// not read.
    /// </summary>
    public (bool Sight, bool Number, bool InCone)? LinesTo(int botSlot, EntityHandle thing, float fovDeg)
    {
        if (vision.ReadOf(botSlot) is not { } me)
            return null;
        game.View.Things(_things);
        foreach (ThingRead t in _things)
        {
            if (t.Entity != thing || t.Facts.Kind != ThingKind.Building)
                continue;
            return (ThingSight.SightLineClear(traces, me.Eye, in t, me.Player), NumberLineClear(in me, Vec(entities.GetWorldSpaceCenter(thing))),
                    VisionMath.InCone(me.Eye, VisionMath.Forward(me.View), t.Facts.Origin, fovDeg));
        }

        return null;
    }

    /// <summary>Whether the bot could see a hit's mark on a body: a brush-only line from <paramref name="middle"/> to its eye, and <paramref name="body"/> in its field of view.</summary>
    private bool Sees(in ActorRead me, AiVector middle, AiVector body, float fovDeg)
    {
        return VisionMath.InCone(me.Eye, VisionMath.Forward(me.View), body, fovDeg) && NumberLineClear(in me, middle);
    }

    /// <summary>The number's line: brush-only, from <paramref name="middle"/> to the bot's eye, all the way.</summary>
    private bool NumberLineClear(in ActorRead me, AiVector middle)
        => traces.Line(new Vector(middle.X, middle.Y, middle.Z), new Vector(me.Eye.X, me.Eye.Y, me.Eye.Z), BrushOnlyMask, EntityHandle.None).Fraction >= 1f;

    /// <summary>Where the bot's own blast went off, when the hit is a blast's (the inflictor's place); null for any other hit.</summary>
    private AiVector? Shot(EntityHandle attacker, DamageType kind)
        => (kind & DamageType.Blast) != 0 && inflictors.TryCurrent(out EntityHandle inflictor, out Vector origin) && inflictor != attacker
           && inflictor != EntityHandle.None ? Vec(origin) : null;

    private static AiVector Vec(Vector v) => new(v.X, v.Y, v.Z);
}
