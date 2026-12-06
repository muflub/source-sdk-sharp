//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Server;

namespace TF2.Server.Combat;

/// <summary>
/// An environmental death credited to the enemy who sent the victim there (<c>CTFPlayer::Event_Killed</c>,
/// tf_player.cpp:12512-12538): a death whose attacker is its own inflictor and a brush model (a <c>trigger_hurt</c>'s
/// death pit, a crushing door, the world's fall damage) goes to the victim's last enemy damager within
/// <see cref="CreditWindow"/> seconds. Stock asks the history's second entry (<c>GetRecentDamager( this, 1, 5.0 )</c>)
/// because its history also holds the hazard that dealt the killing hit; this port's history holds enemy players only
/// (<see cref="TFDamageRecords"/>), so the same damager is its first. The airblast's push writes that history
/// (<see cref="TFDamageRecords.NoteDamager"/>), so a push into a pit is the Pyro's kill: his frag, his kill stat and the
/// notice's attacker, which then reads as stock's (<see cref="Credited"/>: the suicide custom kind, no weapon and no
/// inflictor, so the feed says "finished off").
/// </summary>
[SideService(Side.Server)]
public sealed class TFEnvironmentalDeathCredit(IEnginePlayers players, IEngineEntities entities, IEngineEntityRender render,
                                               TFDamageRecords records, IGameClock clock, DamageInflictors inflictors, ILog log)
    : IDeathCreditHook, IOrderedHook
{
    /// <summary>TF2's band (+700..+799 of its thousand, beside <see cref="TFDeathNotice.Order"/>): one hook to an order, so a second mod's credit composes.</summary>
    public const int Order = 1_000_000 - 1_000 + 713;

    public int HookOrder => Order;

    /// <summary>The history's reach back for the credit (<c>GetRecentDamager( this, 1, 5.0 )</c>, tf_player.cpp:12530).</summary>
    public const float CreditWindow = 5f;

    private readonly HashSet<int> _credited = [];

    /// <summary>Whether <paramref name="victimIndex"/>'s last death was an environmental one credited to an enemy (it stays until read).</summary>
    public bool Credited(int victimIndex) => _credited.Contains(victimIndex);

    /// <summary>
    /// <see cref="Credited"/>, and forgets it: the death's notice reads it once, so a later notice for the same player that
    /// no death of his asked the credit for (a Spy's feigned death, TFSpy's own notice) is not read as environmental.
    /// </summary>
    public bool TakeCredited(int victimIndex) => _credited.Remove(victimIndex);

    public EntityHandle Credit(EntityHandle player, EntityHandle attacker)
    {
        int victim = player.EntryIndex;
        _credited.Remove(victim);
        if (!Environmental(player, attacker))
            return attacker;
        EntityHandle pusher = records.RecentDamager(victim, 0, CreditWindow, clock.Now);
        if (pusher == EntityHandle.None || pusher == player || players.GetHandle(pusher.EntryIndex) != pusher)
            return attacker;
        _credited.Add(victim);
        log.Msg($"[TF2/Combat] environmental death of {player} (by {attacker}) credited to {pusher}\n");
        return pusher;
    }

    /// <summary>
    /// Stock's test (tf_player.cpp:12512): the attacker is the inflictor (no projectile or blast open between them) and a
    /// BSP model: the world (a fall; also no attacker at all) or a brush entity, whose model name is a submodel's
    /// <c>*N</c>. A player, his own death and a prop are not.
    /// </summary>
    private bool Environmental(EntityHandle player, EntityHandle attacker)
    {
        if (attacker == player)
            return false;
        if (inflictors.TryCurrent(out EntityHandle inflictor, out _) && inflictor != attacker)
            return false;
        if (attacker == EntityHandle.None || attacker.EntryIndex == 0)
            return true;
        if (!entities.IsValid(attacker) || entities.IsPlayer(attacker))
            return false;
        return render.GetModelName(attacker).StartsWith('*');
    }
}
