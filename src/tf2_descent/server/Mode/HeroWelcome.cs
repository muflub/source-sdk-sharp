using SourceSharp.Abi;
using SourceSharp.Server;
using TF2.Descent.Server.Items;
using TF2.Descent.Shared;

namespace TF2.Descent.Server.Mode;

/// <summary>
/// The message of the day on a hero's first level of the session only (user
/// 2026-11-15): the town he joins on may greet him, and every later load in
/// the same session (a cage descent, a hop, a portal home, an admin
/// <c>changelevel</c>) lets him simply arrive. Under another mode every
/// activation shows it, as the core's does.
///
/// <para>
/// "The session" is the engine's user id: a level change keeps it, and every
/// new connection gets a new one. Not the slot: a slot keyed greeting showed the
/// message on every load while the core's <c>OnClientDisconnected</c> fired at
/// each level change (seen live 2026-11-15: "player 1 left" ahead of the level
/// shutdown). The core now calls it only for a real departure (the engine's
/// <c>player_disconnect</c>, main 7ba83b22e), and the user id still names the
/// connection without asking it.
/// </para>
///
/// <para>
/// Hosted, every level is a new process and every hop a new connection, so neither rule can tell a hero who
/// travelled from one who joined: the activation shows nothing, and the greeting waits for the join
/// (<see cref="HostedWelcome"/>), which knows whether he arrived by a hop.
/// </para>
///
/// <para>The core's <see cref="MotdPanel"/> asks once per activation.</para>
/// </summary>
[HotReload(HotReload.Rebuilt, "a carried player was greeted already (OnClientCarried)")]
[SideService(Side.Server)]
public sealed class HeroWelcome(IDescentModeState mode, IEnginePlayers players, IItemLedger ledger, ILog log) : IMotdGate, IOrderedHook, IClientLifecycle
{
    public int ClientLifecycleOrder => ModStages.First + 2101;

    /// <summary>A hot reload carried the player (plan_descent_logic L35): he was greeted on this session's first level, as before.</summary>
    public void OnClientCarried(int entIndex)
    {
        int user = players.GetUserId(players.GetHandle(entIndex));
        if (user > 0)
            _greeted.Add(user);
    }

    /// <summary>The one Descent member of the chain, past TF2's band.</summary>
    public const int Order = ModStages.First + 110;

    /// <summary>The user ids already greeted.</summary>
    private readonly HashSet<int> _greeted = [];

    public int HookOrder => Order;

    public bool ShowsMotd(int entIndex)
    {
        if (ledger.Kind == LedgerKind.Hosted)
        {
            log.Msg($"[TF2Descent/Mode] player {entIndex}: the message of the day waits for the host's join (hosted)\n");
            return false;
        }

        // Counted under any mode, so a session that turns Descent mid-way
        // does not greet a player twice. No user id (no player in the slot):
        // nothing to remember him by, so he is greeted.
        int user = players.GetUserId(players.GetHandle(entIndex));
        bool first = user <= 0 || _greeted.Add(user);
        bool shows = first || !mode.Active;
        log.Msg(shows
            ? $"[TF2Descent/Mode] player {entIndex} (user {user}): the message of the day shows (first level of the session)\n"
            : $"[TF2Descent/Mode] player {entIndex} (user {user}): no message of the day (a later level of the session)\n");
        return shows;
    }
}

/// <summary>
/// The hosted greeting (user 2026-12-05: the message of the day covered the death screen on every hosted level):
/// once the host's join answers, a hero who joined (the town's first join) is shown the message of the day, and
/// one who arrived by a hop (<see cref="IHopArrivals"/>: a descent, a death's trip home, a portal) is not, as an
/// unhosted level change shows him none. <see cref="HeroWelcome"/> kept it from the activation.
/// </summary>
[SideService(Side.Server)]
public sealed class HostedWelcome(IDescentModeState mode, IHopArrivals arrivals, MotdPanel motd, ILog log) : IHeroJoinHook
{
    /// <summary>Whether a hero whose join answered is greeted: the mode's, and not when he travelled.</summary>
    public static bool Greets(bool modeActive, bool travelled) => !modeActive || !travelled;

    public void OnHeroJoined(int entIndex, string steamId)
    {
        bool travelled = arrivals.Travelled(entIndex);
        if (!Greets(mode.Active, travelled))
        {
            log.Msg($"[TF2Descent/Mode] {steamId} (player {entIndex}) arrived by a hop: no message of the day\n");
            return;
        }
        log.Msg($"[TF2Descent/Mode] {steamId} (player {entIndex}) joined: the message of the day shows\n");
        motd.Show(entIndex);
    }
}
