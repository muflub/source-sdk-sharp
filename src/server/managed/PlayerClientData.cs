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
/// Each player's <c>PreThink</c>, once a usercmd, as stock runs it:
/// <c>CPlayerMove::RunCommand</c> calls <c>RunPreThink</c>, and so
/// <c>player-&gt;PreThink()</c>, for every command it runs
/// (player_command.cpp:415, :264), on the command's own clock
/// (<c>gpGlobals-&gt;curtime = m_nTickBase * TICK_INTERVAL</c>, :336-342),
/// after the weapon select and before the move. Reached from the command
/// loop's phase 0 (<c>ServerModule.OnStandalonePlayerCommand</c>), after
/// ItemPreFrame's use (<c>PlayerUse.BeforeMove</c>), the first line of stock's
/// <c>CBasePlayer::PreThink</c>. The animation state's drive is the
/// command's PostThink tail (<see cref="AfterCommand"/>), after its weapon
/// frame (phase 1).
///
/// <para>
/// It ran once a frame at <c>OnPreClientUpdate</c> before (lane r5fast): every
/// frame that ran two ticks (a listen server at fps_max 60, a dedicated server
/// behind its timescale) ran one PreThink for two commands, so the water, the
/// time-based damage and the client data fell behind the moves.
/// </para>
/// </summary>
public sealed class PlayerClientData
{
    private readonly IEntityDirectory _entities;
    private readonly ILog _log;
    private readonly Observers? _observers;

    public PlayerClientData(IEntityDirectory entities, ILog log, Observers? observers = null)
    {
        _entities = entities;
        _log = log;
        _observers = observers;
    }

    /// <summary>PreThinks run since the module started, for <c>cs_sv_playercmds</c> beside the commands it ran.</summary>
    public long Thinks { get; private set; }

    /// <summary>Animation drives run since the module started, one a command as <see cref="Thinks"/>.</summary>
    public long Drives { get; private set; }

    // Whether a throw from each has been said: once each, as the frame driver said a participant's.
    private bool _thinkThrowSaid;
    private bool _driveThrowSaid;

    /// <summary>Zeroes <see cref="Thinks"/> and <see cref="Drives"/> with the command counters (<c>cs_sv_playercmds reset</c>).</summary>
    public void ResetThinks()
    {
        Thinks = 0;
        Drives = 0;
    }

    /// <summary>
    /// <paramref name="player"/>'s PreThink for one command, at <paramref name="now"/>,
    /// the command's clock. Nothing for a handle that is no <see cref="SsPlayer"/>.
    /// A throw costs the think, said once, never the command: the command loop
    /// runs on to its move, its tick base step and its publish.
    /// </summary>
    public void OnCommand(EntityHandle player, float now)
    {
        if (_entities.Get(player) is not SsPlayer p)
            return;

        try
        {
            p.PreThink(now);

            // PreThink: CheckObserverSettings each command past the freeze cam.
            if (_observers is not null && p.State.ObserverMode > (int)ObserverMode.FreezeCam)
                _observers.CheckSettings(p, now);

            // Counted once it finished, so a PreThink that throws shows in the count.
            Thinks++;
        }
        catch (Exception e)
        {
            if (!_thinkThrowSaid)
                _log.Warning($"[SourceSharp] PlayerClientData.OnCommand threw (said once): {e}\n");
            _thinkThrowSaid = true;
        }
    }

    /// <summary>
    /// <paramref name="player"/>'s PostThink tail for one command, after its
    /// move and weapon frame: the shared animation state's drive
    /// (<see cref="SsPlayer.UpdateAnimState"/>), where <c>CTFPlayer::PostThink</c>
    /// and <c>CHL2MP_Player::PostThink</c> call <c>m_PlayerAnimState-&gt;Update()</c>
    /// after their base's (tf_player.cpp:2689, hl2mp_player.cpp:622), with
    /// <paramref name="frameTime"/> the tick interval, stock's
    /// <c>gpGlobals-&gt;frametime</c> in a command. A throw costs the drive, said once.
    /// </summary>
    public void AfterCommand(EntityHandle player, float now, float frameTime)
    {
        if (_entities.Get(player) is not SsPlayer p)
            return;

        try
        {
            p.UpdateAnimState(now, frameTime);

            // Counted once it finished, as the thinks are.
            Drives++;
        }
        catch (Exception e)
        {
            if (!_driveThrowSaid)
                _log.Warning($"[SourceSharp] PlayerClientData.AfterCommand threw (said once): {e}\n");
            _driveThrowSaid = true;
        }
    }
}
