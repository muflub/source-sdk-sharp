//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Server;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Senses;

/// <summary>
/// The rules' flags a TF2 client is told (reviews P2, Q2): <see cref="AttackDefend"/> is stock's replicated
/// <c>tf_attack_defend_map</c> (tf_gamerules.cpp:785), which the rules set from <c>IsAttackDefenseMode</c> (TF2's
/// <c>TFAttackDefenseMode</c>) and a client's match HUD reads (tf_hud_match_status.cpp:169). The meter reads the convar
/// only, never the rules' server-side inputs (a master's <c>switch_teams</c> keyvalue reaches no client), so it holds what
/// a client holds. Every bot's HUD reads the same.
/// </summary>
[SideService(Side.Server)]
public sealed class TFRulesMeters(TFAttackDefendMapConVar attackDefendMap) : ITFHudMeters, IOrderedHook
{
    /// <summary>1 on an attack/defend level, else 0.</summary>
    public const string AttackDefend = "rules.attack_defend";

    /// <summary>After the building tray's (200), at an order of its own.</summary>
    public const int Order = 210;

    public int HookOrder => Order;

    public void Read(EntityHandle bot, TFClass playerClass, List<TFMeter> into)
        => into.Add(new TFMeter(AttackDefend, attackDefendMap.Value ? 1f : 0f));
}
