//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using TF2.Server.Entities;
using TF2.Server.Modes;
using TF2.Shared;

namespace TF2.Server.Rules;

/// <summary>
/// Stock's <c>CTFGameRules::IsAttackDefenseMode</c> (tf_gamerules.cpp:2772-2779): no multiple trains, and a payload map or
/// a first control point master that plays mini-rounds or switches teams on a round's win; each call sets the replicated
/// <c>tf_attack_defend_map</c> (:785, :2777).
/// <para>
/// When it is set is our choice (review R3). Stock has no round-start caller: its callers are the bots
/// (<c>CTFBot::GetMyControlPoint</c>, tf_bot.cpp:1986; the Engineer's move-to-build,
/// tf_bot_engineer_move_to_build.cpp:361-362), a matchmade match's <c>InitGameRulesSettingsPostEntity</c> through
/// <c>MatchmakingShouldUseStopwatchMode</c> (tf_match_description_casual.cpp:105, tf_match_description_comp.cpp:141)
/// and VScript (tf_gamerules.cpp:22404), so stock sets it only where bots or such a match exist, and never clears it.
/// Here a round's start is the only caller, and a level's init clears it (R2). That is equal for every reader this game
/// has: every input is the level's once the round's setup has run, which is before the round's start (the trains and
/// mini-rounds are found there; <c>switch_teams</c> is a keyfield with no input, team_control_point_master.cpp:21); the
/// one stock reader, the client's match HUD (tf_hud_match_status.cpp:169), is not ported; and the bots read it as their
/// HUD meter, never by calling this.
/// </para>
/// </summary>
[SideService(Side.Server)]
public sealed class TFAttackDefenseMode(IActiveTeamRoundMode modes, IObjectiveEntities objectives, TFAttackDefendMapConVar attackDefendMap)
    : ITeamplayEventHook, IOrderedHook, IGameLifecycle
{
    /// <summary>In TF2's thousand below the mods' first stage, after the round's caps (970).</summary>
    public int HookOrder => ModStages.First - 1_000 + 971;

    /// <summary>A lifecycle participant to clear the convar at a level's init (review R2), after the round's caps (970).</summary>
    public int LifecycleOrder => ModStages.First - 1_000 + 971;

    /// <summary>
    /// The engine's convar outlives a level: cleared before the level's entities, so no bot deciding before its first round
    /// starts (the pre-game) reads the last level's answer (review R2).
    /// </summary>
    void IGameLifecycle.OnLevelInitPreEntity(string mapName) => attackDefendMap.SetValue(false);

    /// <summary>The answer, which also sets the replicated <c>tf_attack_defend_map</c> a client reads (tf_gamerules.cpp:2777).</summary>
    public bool IsAttackDefenseMode()
    {
        ITeamRoundMode? mode = modes.Current;
        TeamControlPointMaster? master = objectives.Master;
        bool answer = Of(mode?.GameType ?? TFGameType.Undefined, mode?.HasMultipleTrains ?? false,
                         master?.PlayingMiniRounds ?? false, master?.ShouldSwitchTeamsOnRoundWin ?? false);
        attackDefendMap.SetValue(answer);
        return answer;
    }

    public void OnRoundStart(TeamplayRoundStartArgs e) => IsAttackDefenseMode();

    /// <summary>
    /// <c>!HasMultipleTrains() &amp;&amp; ( tf_gamemode_payload || ( pMaster &amp;&amp; ( PlayingMiniRounds() ||
    /// ShouldSwitchTeamsOnRoundWin() ) ) )</c>; the payload flag is the escort game type the payload mode plays (:4350-4356).
    /// </summary>
    public static bool Of(TFGameType type, bool multipleTrains, bool miniRounds, bool switchTeams)
        => !multipleTrains && (type == TFGameType.Escort || miniRounds || switchTeams);
}
