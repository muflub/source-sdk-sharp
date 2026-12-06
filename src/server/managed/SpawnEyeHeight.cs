//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Shared;

namespace SourceSharp.Server;

/// <summary>
/// The spawn's eye height, after every mod's spawn hook has written the player's class: stock TF2's
/// <c>CTFPlayer::Spawn</c> runs <c>SetViewOffset( GetClassEyeHeight() )</c> (src/game/server/tf/tf_player.cpp:3733) after
/// <c>ForceRespawn</c>'s <c>GetPlayerClass()->Init</c>, so a spawn into a new class stands at the new class's eye. The
/// spawn point's choice (<c>ServerModule.SelectSpawnPoint</c>) runs before the hooks, while the old class (or none) is
/// still the player's; and movement writes the standing eye only when an unduck ends, so a bot that never ducked kept
/// that eye for its whole life (todo, 2026-11-22: still dev bots read TF's VEC_VIEW, 72, not their class's 65 to 75).
/// The eye is the movement rules' (<see cref="MovementRules.EyeHeight"/>, the constants' standing view by default), set
/// on the player's networked state and movement record, which native adopts at the spawn's end. Registered by
/// <c>ServerModule</c> beside the movement rules it reads (the core declares no side services).
/// </summary>
public sealed class SpawnEyeHeight(MovementRulesResolver movementRules, IEntityDirectory directory) : IPlayerSpawnHook, IOrderedHook
{
    /// <summary>After every other spawn hook: a mod writes the class in its <see cref="IPlayerSpawnHook.OnSpawning"/>, and settles the rest in its OnSpawned.</summary>
    public const int Order = int.MaxValue;

    public int HookOrder => Order;

    public void OnSpawning(EntityHandle player, float now)
    {
    }

    /// <summary>
    /// After the kit and every mod's <see cref="IPlayerSpawnHook.OnSpawned"/>, as stock's SetViewOffset comes after
    /// <c>InitClass</c> (review b22 Y4). Not for a spawn into the observers (a classless TF player): their eye is the
    /// observer modes' (<c>Observers</c>).
    /// </summary>
    public void OnSpawned(EntityHandle player, float now)
    {
        if (directory.Get(player) is not SsPlayer body || body.State.ObserverMode != 0)
            return;
        Vector view = movementRules.Constants.View;
        view.Z = movementRules.Rules.EyeHeight(player.EntryIndex, view.Z);
        body.SetViewOffset(view);
    }
}
