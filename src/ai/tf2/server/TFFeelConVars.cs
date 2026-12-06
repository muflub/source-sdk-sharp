using SourceSharp.Abi;
using SourceSharp.Ai.TF2.Trees;

namespace SourceSharp.Ai.TF2;

/// <summary>
/// <c>ai_tf_feel_carrier</c>: 0 makes the enemy carrying a bot's flag no one special as a target
/// (<see cref="TFFeelSwitches.Carrier"/>). Each of these switches one part of the feel layer
/// (plan_bots_teams_tf2_part_g G.2.1) off, to tell in a live game which part changed the bots'
/// play; a bot reads them once, when it is added, so each is a cheat as <c>ai_sync</c> is.
/// </summary>
[ConVar("ai_tf_feel_carrier", "1", Help = "0: the enemy carrying a bot's flag is no special target (no tier, no bonus); for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelCarrierConVar : BoolConVar { }

/// <summary><c>ai_tf_feel_search</c>: 0 and a bot does not go to look into a sound it heard (<see cref="TFFeelSwitches.Search"/>).</summary>
[ConVar("ai_tf_feel_search", "1", Help = "0: a bot does not go to look into a sound it heard; for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelSearchConVar : BoolConVar { }

/// <summary><c>ai_tf_feel_aim</c>: 0 and a bot's aim error is a new draw at each decide, as it was before it wandered (<see cref="TFFeelSwitches.Aim"/>).</summary>
[ConVar("ai_tf_feel_aim", "1", Help = "0: a bot's aim error is a new draw each decide, where it wanders; for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelAimConVar : BoolConVar { }

/// <summary><c>ai_tf_feel_retreat</c>: 0 and every bot goes for health under 40 %, whatever its skills (<see cref="TFFeelSwitches.Retreat"/>).</summary>
[ConVar("ai_tf_feel_retreat", "1", Help = "0: every bot goes for health under 40 %, not at the share its skills say; for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelRetreatConVar : BoolConVar { }

/// <summary><c>ai_tf_feel_friendgate</c>: 0 and a bot fires with a teammate in the way (<see cref="TFFeelSwitches.FriendGate"/>).</summary>
[ConVar("ai_tf_feel_friendgate", "1", Help = "0: a bot does not hold its fire for a teammate in the way; for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelFriendGateConVar : BoolConVar { }

/// <summary><c>ai_tf_feel_glance</c>: 0 and a bot on its way does not glance off its route (<see cref="TFFeelSwitches.Glance"/>).</summary>
[ConVar("ai_tf_feel_glance", "1", Help = "0: a bot on its way does not glance off its route; for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelGlanceConVar : BoolConVar { }

/// <summary><c>ai_tf_feel_prefire</c>: 0 and a bot fires at nothing it has not seen: no rocket at where an enemy it lost is believed (<see cref="TFFeelSwitches.Prefire"/>).</summary>
[ConVar("ai_tf_feel_prefire", "1", Help = "0: a bot puts no rocket at where an enemy it lost from sight is believed; for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelPrefireConVar : BoolConVar { }

/// <summary>
/// <c>ai_tf_feel_jumphealth</c> (lane G9): 0 and a Soldier's planned rocket jump keeps the health floor of 90 wherever it
/// lands; 1 (the default) and one that lands by a health pack or a cabinet it may use may leave it under the floor
/// (<see cref="TFFeelSwitches.JumpHealth"/>, <see cref="Jump.JumpHealthRule"/>). A bot reads it when added; the level's
/// links are published by it when the level loads (a change takes a <c>changelevel</c>).
/// </summary>
[ConVar("ai_tf_feel_jumphealth", "1", Help = "0: a Soldier's rocket jump keeps the health floor of 90 even when it lands by a health pack; for bots added and levels loaded afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelJumpHealthConVar : BoolConVar { }

/// <summary>
/// <c>ai_tf_feel_fight</c> (lane Gfight): 0 and a fighting Soldier moves as it did before the lane: a sidestep only in
/// Agility's share of its stretches (a Medium one stood still for most of a fight), a coin for each side, no hop, crouch
/// or cover (<see cref="TFFeelSwitches.Fight"/>, TFDecider.Fight.cs).
/// </summary>
[ConVar("ai_tf_feel_fight", "1", Help = "0: a fighting bot sidesteps only by Agility's share, with no hop, crouch or cover, as before; for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelFightConVar : BoolConVar { }

/// <summary>
/// <c>ai_tf_feel_routes</c> (lane Groutes): 0 and a bot's searches have no field of its own, so every bot from one place
/// takes the one shortest way, as before (<see cref="TFFeelSwitches.Routes"/>, <see cref="Nav.TFRouteVariation"/>).
/// </summary>
[ConVar("ai_tf_feel_routes", "1", Help = "0: a bot's searches have no field of its own, so every bot takes the one shortest way; for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelRoutesConVar : BoolConVar { }

/// <summary>
/// <c>ai_tf_feel_splash</c> (lane r3sol, the user's 2026-11-26 ask): 0 and a Soldier shoots a sentry, and a sentry's Engineer,
/// as before: no rocket at the floor between them (<see cref="TFFeelSwitches.Splash"/>, TFSoldierSplash.cs).
/// </summary>
[ConVar("ai_tf_feel_splash", "1", Help = "0: a Soldier does not aim its rockets to splash a sentry's Engineer; for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelSplashConVar : BoolConVar { }

/// <summary>
/// <c>ai_tf_feel_spytouch</c> (lane r3spy): 1 and a Spy whose unmasked victim stands within touch has his cover blown to
/// him and stabs at once (<see cref="TFFeelSwitches.SpyTouch"/>, TFSpyPlay's TouchedVictim). Off by default (batch 14 ruling,
/// 2026-11-27): stock has no such rule, and in the lane's A/B on one build it cost the Spy kills (7.5 to 5) and backstabs
/// (7.5 to 4) and prevented no lock.
/// </summary>
[ConVar("ai_tf_feel_spytouch", "0", Help = "1: a Spy whose unmasked victim is within touch has his cover blown and stabs at once (off as stock); for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelSpyTouchConVar : BoolConVar { }

/// <summary>
/// <c>ai_tf_feel_dhfocus</c> (lane r5sol, the r3sol row's A/B): 0 and a Direct Hit Soldier splashes a sentry's Engineer as the
/// stock launcher does, where by default it shoots the sentry itself (the user, 2026-11-26: "direct hit should focus on sentry
/// as it fires fast enough to negate repairs"; <see cref="TFFeelSwitches.DirectHitFocus"/>, TFSoldierSplash.cs).
/// </summary>
[ConVar("ai_tf_feel_dhfocus", "1", Help = "0: a Direct Hit Soldier splashes a sentry's Engineer as the stock launcher does, not the sentry; for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelDirectHitFocusConVar : BoolConVar { }

/// <summary>
/// <c>ai_tf_feel_hitshot</c> (lane r5sol, the r4hit row on the repeat at a thrown body): 0 and a Soldier puts no rocket at
/// the place a hit nobody was seen to take showed (its own blast's), and leaves it to the search the hit begins
/// (<see cref="TFFeelSwitches.HitShot"/>, TFDecider.Prefire.cs).
/// </summary>
[ConVar("ai_tf_feel_hitshot", "1", Help = "0: a Soldier fires no rocket again where a hit nobody was seen to take showed, and only searches it; for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFFeelHitShotConVar : BoolConVar { }

/// <summary>
/// The feel layer's switches as the fourteen convars stand now. <see cref="TFBotGame"/> reads them when
/// it makes a bot's decider, which keeps them for its life.
/// </summary>
[SideService(Side.Server)]
public sealed class TFFeelSwitchConVars(TFFeelCarrierConVar carrier, TFFeelSearchConVar search, TFFeelAimConVar aim, TFFeelRetreatConVar retreat,
                                        TFFeelFriendGateConVar friendGate, TFFeelGlanceConVar glance, TFFeelPrefireConVar prefire,
                                        TFFeelJumpHealthConVar jumpHealth, TFFeelFightConVar fight, TFFeelRoutesConVar routes,
                                        TFFeelSpyTouchConVar spyTouch, TFFeelSplashConVar? splash = null, TFFeelDirectHitFocusConVar? directHitFocus = null,
                                        TFFeelHitShotConVar? hitShot = null)
{
    public TFFeelSwitches Read() => new(carrier.Value, search.Value, aim.Value, retreat.Value, friendGate.Value, glance.Value, prefire.Value, jumpHealth.Value,
                                        fight.Value, routes.Value, splash?.Value ?? true, spyTouch.Value, directHitFocus?.Value ?? true,
                                        hitShot?.Value ?? true);
}
