using SourceSharp.Abi;
using SourceSharp.Shared;

namespace SourceSharp.Server;

/// <summary>One player's death, as <see cref="IPlayerDeathHook"/> is told it.</summary>
/// <param name="Player">The dead player.</param>
/// <param name="EntIndex">Their entity index: what <c>IClientLifecycle</c> calls them.</param>
/// <param name="Attacker">The killer; not a valid entity when the world killed them.</param>
/// <param name="Origin">Where they died, read before anything of dying moved them.</param>
/// <param name="Body">The body they left, or <see cref="EntityHandle.None"/> if none was made.</param>
/// <param name="EngineAttacker">
/// The attacker the engine reported when a credit hook (<see cref="IDeathCreditHook"/>) re-pointed
/// <paramref name="Attacker"/>; null when nothing did. Stock re-points only the scored copy of the death's info and
/// keeps the original for the rest of <c>Event_Killed</c> (<c>pPlayerAttacker</c>, tf_player.cpp:11580-11584): the
/// freeze cam, the killer's kit drop, a killer's weapon's kill effects and the flag defence read
/// <see cref="FromEngine"/>.
/// </param>
public readonly record struct PlayerDeath(EntityHandle Player, int EntIndex, EntityHandle Attacker,
                                          Vector Origin, EntityHandle Body, EntityHandle? EngineAttacker = null)
{
    /// <summary>The killer as the engine reported it (stock's unmodified info), whoever the death is credited to.</summary>
    public EntityHandle FromEngine => EngineAttacker ?? Attacker;
}

/// <summary>
/// A player's death, as a hook: implement it on a server <c>[SideService]</c>
/// and <see cref="PlayerDeaths"/> calls it once per death, after the body is
/// made and the player's record is updated. Order among several is
/// <see cref="IOrderedHook"/>'s.
/// </summary>
public interface IPlayerDeathHook
{
    void OnPlayerDied(PlayerDeath death);
}

/// <summary>
/// Whom a death is credited to, as a hook: stock's <c>CTFPlayer::Event_Killed</c> points its damage info's attacker
/// at someone else before the base class scores the death (a fall or a hazard's kill to the last enemy who hurt or
/// pushed the victim, tf_player.cpp:12512-12538). <see cref="PlayerDeaths"/> asks every hook in order before the
/// notice, the record and the death hooks, each handed the attacker the one before answered; with none the attacker
/// is the engine's.
/// </summary>
public interface IDeathCreditHook
{
    EntityHandle Credit(EntityHandle player, EntityHandle attacker);
}

/// <summary>
/// A veto on respawning, as a hook: <see cref="Players.Think"/> asks every
/// gate before it respawns a dead player, and any <c>false</c> keeps them dead
/// (watching) for that frame. With no gates the stock cycle is unchanged. A
/// gate that throws is logged and does not veto, so a broken mod cannot trap
/// a player dead.
/// </summary>
public interface IRespawnGate
{
    bool MayRespawn(EntityHandle player, int entIndex);
}

/// <summary>
/// A player's death, in order: the body, the record, then the mods. What
/// <c>ServerModule.OnPlayerKilled</c> did inline, here so the order and the
/// dispatch are testable without a module.
/// </summary>
public sealed class PlayerDeaths(ILog log, IEngineEntities entities, Corpses corpses, Players players,
                                 IGameClock clock, IHooks<IPlayerDeathHook> hooks, DeathNotice deathNotice,
                                 IEnginePlayers enginePlayers, IPlayerFlashlight? flashlight = null,
                                 IHooks<IDeathCreditHook>? credits = null)
{
    public void OnKilled(EntityHandle player, EntityHandle attacker)
    {
        // WHOM IT IS CREDITED TO, before anything reads the attacker: stock re-points the death's info first
        // (CTFPlayer::Event_Killed, before BaseClass::Event_Killed scores it and the rules announce it).
        EntityHandle engineAttacker = attacker;
        if (credits is { } chain)
        {
            foreach (IDeathCreditHook credit in chain.All)
            {
                // A hook that throws keeps the attacker it was handed; the death goes on (as the rules' damage chain).
                try
                {
                    attacker = credit.Credit(player, attacker);
                }
                catch (Exception e)
                {
                    log.Warning($"[SourceSharp/Server] death credit {credit.GetType().FullName} threw: {e.Message}\n");
                }
            }
        }

        // WHERE THEY DIED, read before anything else: making the body can run
        // map logic, and the respawn cycle will shortly move this very entity.
        Vector origin = entities.GetOrigin(player);

        // THE BODY FIRST, before anything else touches the player. Stock has
        // the same ordering and the same reason: CHL2MP_Player::Event_Killed
        // calls CreateRagdollEntity as its first act, because the corpse is a
        // copy of where the player IS and every later step of dying moves them
        // -- OnKilled below strips their inventory, and the respawn cycle will
        // shortly teleport this very entity to a spawn point.
        EntityHandle body = corpses.Make(player);

        // Stock's PlayerKilled announces the death before it scores it
        // (CMultiplayRules::PlayerKilled -> DeathNotice): the engine's
        // player_death event, which the rules' scoreboard hears.
        deathNotice.Fire(player, attacker);

        players.OnKilled(player, attacker, clock.Now);

        // CBasePlayer::Event_Killed's `if ( FlashlightIsOn() ) FlashlightTurnOff();`,
        // after the record says they are dead (stock: after m_lifeState went
        // LIFE_DYING), so TurnOff's living-player sound does not play.
        if (flashlight is { } light && light.IsOn(player))
            light.TurnOff(player);

        var death = new PlayerDeath(player, entities.GetIndex(player), attacker, origin, body,
                                    attacker == engineAttacker ? null : engineAttacker);
        hooks.Each(nameof(IPlayerDeathHook.OnPlayerDied), h => h.OnPlayerDied(death));

        // The inventory dies with them, AFTER the hooks: stock's Event_Killed
        // lets the death's own drops read the live ammo (CTFPlayer::Event_Killed
        // drops its ammo pack at tf_player.cpp:12161, five hundred lines before
        // the RemoveAllItems(true) at :12658), so a drop hook must see the
        // ammo and weapons while they are still there. What used to be
        // Players.OnKilled's own last act; the record is the record, and the
        // wipe belongs where the stock order puts it.
        enginePlayers.RemoveAllItems(player, stripSuit: false);

        log.Msg($"[SourceSharp/Server] {player} killed by " +
                $"{(entities.IsValid(attacker) ? attacker.ToString() : "world")} " +
                $"({players[player].Deaths} death(s))\n");
    }
}
