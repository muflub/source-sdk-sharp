//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using TF2.Shared;

namespace TF2.Server.Rules;

/// <summary>The captures each team made this round: stock's <c>m_iNumCaps</c>, which the round's win reports for its loser.</summary>
public interface ITFRoundCaps
{
    /// <summary>The control points <paramref name="team"/> captured since the round began.</summary>
    int CapsOf(TFTeam team);
}

/// <summary>
/// Stock's <c>m_iNumCaps</c> (tf_gamerules.h:1069): <c>CTFGameRules::FireGameEvent</c> counts each
/// <c>teamplay_point_captured</c> for the team that capped (tf_gamerules.cpp:18187-18197) and <c>SetupOnRoundStart</c> zeroes
/// every team's (:4845-4848); the round's win sends the loser's count (<c>FillOutTeamplayRoundWinEvent</c>, :13843). The
/// events reach the mod as the core's teamplay hook (lane r5evt), and a hot reload carries the count (review P6).
/// </summary>
[SideService(Side.Server, As = [typeof(ITFRoundCaps)])]
public sealed class TFRoundCaps : ITFRoundCaps, ITeamplayEventHook, IOrderedHook, IGameLifecycle, ISaveCustom
{
    /// <summary>In TF2's thousand below the mods' first stage (before the AI's tap, First + 907).</summary>
    public int HookOrder => ModStages.First - 1_000 + 970;

    /// <summary>A lifecycle participant so a managed hot reload carries the round's count (review P6), and a level's init clears it (Q5).</summary>
    public int LifecycleOrder => ModStages.First - 1_000 + 970;

    /// <summary>
    /// The service outlives a level; stock's count dies with its gamerules (review Q5). A level carried across a reload runs
    /// OnLevelCarried instead, so the carried count stands.
    /// </summary>
    void IGameLifecycle.OnLevelInitPostEntity(string mapName) => Array.Clear(_caps);

    /// <summary>The count across a hot reload: the build that goes writes it, the build that comes reads it back.</summary>
    void ISaveCustom.OnSave(ISaveWriter writer)
    {
        writer.Write("red", _caps[(int)TFTeam.Red]);
        writer.Write("blue", _caps[(int)TFTeam.Blue]);
    }

    void ISaveCustom.OnRestore(ISaveReader reader)
    {
        _caps[(int)TFTeam.Red] = reader.ReadInt("red");
        _caps[(int)TFTeam.Blue] = reader.ReadInt("blue");
    }

    private readonly int[] _caps = new int[(int)TFTeam.Blue + 1];

    public int CapsOf(TFTeam team) => (uint)team < (uint)_caps.Length ? _caps[(int)team] : 0;

    public void OnRoundStart(TeamplayRoundStartArgs e) => Array.Clear(_caps);

    public void OnPointCaptured(TeamplayPointCapturedArgs e)
    {
        if ((uint)e.Team < (uint)_caps.Length)
            _caps[e.Team]++;
    }
}
