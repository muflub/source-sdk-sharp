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

/// <summary>Whether the level is an attack/defend one: stock's <c>CTFGameRules::IsAttackDefenseMode</c>.</summary>
public interface ITFAttackDefenseMode
{
    /// <summary>The answer, which also sets the replicated <c>tf_attack_defend_map</c> a client reads (tf_gamerules.cpp:2777).</summary>
    bool IsAttackDefenseMode();
}

/// <summary>
/// Stock's <c>CTFGameRules::IsAttackDefenseMode</c> (tf_gamerules.cpp:2772-2779): no multiple trains, and a payload map or
/// a first control point master that plays mini-rounds or switches teams on a round's win. Stock sets the replicated
/// <c>tf_attack_defend_map</c> (:785) at each call; here every round's start calls it too, so a client (and the bots' HUD
/// meter) holds it from the first round on. Every input is the level's, so the answer is the level's.
/// </summary>
[SideService(Side.Server, As = [typeof(ITFAttackDefenseMode)])]
public sealed class TFAttackDefenseMode(IActiveTeamRoundMode modes, IObjectiveEntities objectives, TFAttackDefendMapConVar attackDefendMap)
    : ITFAttackDefenseMode, ITeamplayEventHook, IOrderedHook
{
    /// <summary>In TF2's thousand below the mods' first stage, after the round's caps (970).</summary>
    public int HookOrder => ModStages.First - 1_000 + 971;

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
