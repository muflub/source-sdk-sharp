//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;

namespace SourceSharp.Server.Interop;

/// <summary>Runs stock's null command for a player (<c>CBasePlayer::RunNullCommand</c>).</summary>
public interface INullPlayerCommands
{
    /// <summary>
    /// One null command for <paramref name="player"/>: no buttons, no movement, its eye angles, on a time base of the
    /// frame's curtime, through the command's stages and decisions (PreThink, the move, PostThink). False when the
    /// player was not there to run it.
    /// </summary>
    bool Run(EntityHandle player);
}

/// <summary>
/// <see cref="INullPlayerCommands"/> over the player command loop (<see cref="PlayerCommandQueue"/>) and the server's
/// command stages, as <c>CBasePlayer::RunNullCommand</c> (player.cpp:3185-3215) runs it: the frame's curtime and
/// frametime are put back afterwards.
/// </summary>
public sealed class NullPlayerCommands : INullPlayerCommands
{
    private readonly PlayerCommandQueue _queue;
    private readonly ServerPlayerCommands _commands;
    private readonly IEngineEnvironment _environment;
    private readonly ISideModule? _module;
    private readonly IServerModule? _game;

    internal NullPlayerCommands(PlayerCommandQueue queue, ServerPlayerCommands commands, IEngineEnvironment environment,
                                ISideModule? module, IServerModule? game)
    {
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _module = module;
        _game = game;
    }

    /// <summary>The runner over the server's queue and command stages, for the module's sinks.</summary>
    public static NullPlayerCommands For(PlayerCommandQueue queue, ServerPlayerCommands commands,
                                         IEngineEnvironment environment, ISideModule module, IServerModule game)
        => new(queue, commands, environment, module, game);

    public unsafe bool Run(EntityHandle player)
    {
        Globals g = _environment.Globals;
        if (!g.IsAvailable)
            return false;

        float curTime = g.CurTime;
        float frameTime = g.FrameTime;
        try
        {
            _commands.PlaceTimeBase(player);
            UserCmd cmd = default;
            cmd.StructSize = (uint)sizeof(UserCmd);
            return _queue.RunNull(player, in cmd, _commands.NullCommandStage, _module, _game);
        }
        finally
        {
            g.SetClock(curTime, frameTime);
        }
    }
}
