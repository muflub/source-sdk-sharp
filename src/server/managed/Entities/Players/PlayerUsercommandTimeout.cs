//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Server.Interop;
using SourceSharp.Shared;

namespace SourceSharp.Server;

[ConVar("sv_player_usercommand_timeout", "3", Flags = ConVarFlags.Cheat,
        Help = "After this many seconds without a usercommand from a player, the server will RunNullCommand as if client sends an empty command.")]
public sealed class PlayerUsercommandTimeoutConVar : FloatConVar;

/// <summary>
/// Stock's null command for a silent player (<c>CBasePlayer::PhysicsSimulate</c>, player.cpp:3385-3390): once a frame,
/// a player whose commands have not run for <c>sv_player_usercommand_timeout</c> seconds runs one null command, so its
/// PreThink, PostThink and game state still run. A bot never does: stock's <c>GetTimeSinceLastUserCommand</c> answers
/// 0 for a fake client (player.h:606). Run after the frame's queued commands, where stock's else arm sits.
/// </summary>
public sealed class PlayerUsercommandTimeout(IEntityDirectory entities, ServerPlayerMoves moves, PlayerCommandQueue queue,
                                             INullPlayerCommands nulls, IEngineEnvironment environment,
                                             PlayerUsercommandTimeoutConVar timeout)
{
    /// <summary>How many null commands ran, for the facts and the command report.</summary>
    public long Ran { get; private set; }

    /// <summary>Each silent player's null command for this frame. Answers how many ran.</summary>
    public int RunFrame()
    {
        Globals g = environment.Globals;
        if (!g.IsAvailable)
            return 0;

        float now = g.CurTime;
        int ran = 0;

        foreach (var entity in entities.OfClass(EntityNames.Player))
        {
            if (Due(entity.Handle, now) && nulls.Run(entity.Handle))
                ran++;
        }

        Ran += ran;
        return ran;
    }

    /// <summary>
    /// Whether <paramref name="player"/> is past the timeout at <paramref name="now"/>: stock's
    /// <c>GetTimeSinceLastUserCommand() &gt; sv_player_usercommand_timeout</c>, 0 for a bot. A last command time ahead
    /// of the clock is an earlier level's, as stock's new player entity starts from 0.
    /// </summary>
    public bool Due(EntityHandle player, float now)
    {
        if (moves.Find(player) is { } m && (m.Move.Flags & ServerCommandRules.FlFakeClient) != 0)
            return false;

        float last = queue.LastCommandTime(player);
        if (last > now)
            last = 0f;

        return now - last > timeout.Value;
    }
}
