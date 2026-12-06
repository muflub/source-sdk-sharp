using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using SourceSharp.Ai.Server;

namespace SourceSharp.Ai.Server.Senses;

/// <summary>One scoreboard row: its frags and deaths, and its team and class columns (0 where the game shows none).</summary>
public readonly record struct ScoreRow(ActorId Actor, int Frags, int Deaths, int Team = 0, int Class = 0);

/// <summary>
/// The bots' kill feed, for a game that builds its own from what its clients' feed shows (TF2's <c>player_death</c>
/// notices, a Dead Ringer's feign among them: <see cref="IBotGameView.OwnKillFeed"/>).
/// </summary>
public interface IBotKillFeed
{
    /// <summary>
    /// A line of the feed: <paramref name="victim"/> killed by <paramref name="killer"/>, shown to every bot but, for a
    /// <paramref name="silent"/> kill, the victim's teammates (stock's <c>tf_hud_deathnotice.cpp:695-702</c>).
    /// </summary>
    void Feed(EntityHandle victim, EntityHandle killer, bool silent);

    /// <summary>
    /// A line of the feed for a building (TF2's <c>object_destroyed</c>): building <paramref name="building"/> (the view's
    /// thing id) destroyed by <paramref name="killer"/>, shown to every bot as to every client.
    /// </summary>
    void FeedBuilding(int building, EntityHandle killer);
}

/// <summary>When a bot last gave or took a hit, as its own HUD showed it (§3.6's "in a fight"); -1 for never.</summary>
public interface IBotFightClock
{
    int LastHitTick(int slot);
}

/// <summary>
/// The damage, death and scoreboard taps (plan_hl2mp_ai §4.3, Phase 4 step
/// 4), each what the bot's own HUD shows: the hits it takes (with the damage
/// indicator's direction), the hits it deals (its hit marker), the kill
/// feed's every death, its own death and respawn, and the scoreboard's rows
/// with their ranks, pushed when they change (Headhunter reads the leader,
/// §5.4).
/// </summary>
[SideService(Side.Server, As = [typeof(IPlayerHurtHook), typeof(IEntityHurtHook), typeof(IPlayerDeathHook), typeof(IBotFightClock), typeof(IBotKillFeed)])]
public sealed class CombatTap(AiSenses senses, VisionPass vision, AiBots bots, IEnginePlayers players, IEngineEntities entities,
                              IPlayerDirectory directory, IEngineFrame frame, ShotTap shots, AimMeter aim, IRenderedTeams teams, IBotGame game,
                              HitSense hits)
    : IPlayerHurtHook, IEntityHurtHook, IPlayerDeathHook, IGameLifecycle, IFrameLifecycle, IBotFightClock, IOrderedHook, IBotKillFeed
{
    /// <summary>
    /// After the game's own death and hurt hooks, in the mods' range: unordered (0) it collided
    /// with TF2's TFStickyTray, also 0, and every kill on a TF2 server with bots threw a
    /// StageCollisionException out of OnPlayerKilled (live, ctf_2fort, P6).
    /// </summary>
    public int HookOrder => ModStages.First + 900;

    /// <summary>How often the scoreboard is read: twice a second.</summary>
    public const int ScoreTicks = 33;

    /// <summary>How often who is watching is read: as often as a brain decides.</summary>
    public const int SpectatorTicks = 6;

    private readonly ActorId[] _watching = new ActorId[VisionPass.Slots];

    private readonly List<AiEvent> _events = new();
    private readonly List<ScoreRow> _rows = new();
    private readonly Dictionary<(ActorId Bot, ActorId Actor), (int Frags, int Deaths, int Rank, int Team, int Class)> _shown = new();
    private readonly Dictionary<int, bool> _alive = new();
    private readonly Dictionary<int, int> _lastHit = new();
    private readonly Dictionary<(ActorId Bot, ActorId Actor), int> _toldTeam = new();
    private readonly Dictionary<(ActorId Bot, int Team), int> _toldScores = new();
    private readonly List<(ActorId Actor, int Team)> _teamRows = new();
    private readonly Dictionary<ActorId, bool> _toldFriendlyFire = new();
    private int _remakesSeen;

    public int LastHitTick(int slot) => _lastHit.GetValueOrDefault(slot, -1);

    public int LifecycleOrder => ModStages.First + 610;

    public int FrameOrder => ModStages.First + 610;

    public void OnLevelInitPostEntity(string mapName)
    {
        ForgetTold();
        _alive.Clear();
        _lastHit.Clear();
        Array.Clear(_watching);
        hits.Clear();
    }

    /// <summary>What every bot was told of the board, the teams, the scores and friendly fire: told again from nothing.</summary>
    private void ForgetTold()
    {
        _shown.Clear();
        _toldTeam.Clear();
        _toldScores.Clear();
        _toldFriendlyFire.Clear();
    }

    private ActorId ActorOf(EntityHandle p, out int slot)
    {
        slot = 0;
        if (p == EntityHandle.None)
            return ActorId.None;
        slot = entities.GetIndex(p);
        if (slot is < 1 or >= VisionPass.Slots || Spectators.Is(players, p))
            return ActorId.None;
        ActorId bot = BotIn(slot);
        return bot.IsValid ? bot : ActorDirectory.HumanActor(slot, p);
    }

    /// <summary>A bot's field of view, its skills' (<see cref="VisionCurves.For(SkillProfile)"/>): what its screen shows.</summary>
    private float FovOf(ActorId bot)
    {
        foreach (AiBot b in bots.Bots)
        {
            if (b.Id == bot)
                return VisionCurves.For(b.Skills).FovDeg;
        }

        return VisionParams.MaxFovDeg;
    }

    private ActorId BotIn(int slot)
    {
        foreach (AiBot b in bots.Bots)
        {
            if (b.Id.Slot == slot)
                return b.Id;
        }

        return ActorId.None;
    }

    public void OnPlayerHurt(in PlayerHurt hurt)
    {
        shots.OnPlayerHurt(hurt);
        if (bots.Bots.Count == 0)
            return;
        aim.Hurt(in hurt);
        ActorId victim = ActorOf(hurt.Player, out int victimSlot);
        ActorId attacker = ActorOf(hurt.Attacker, out int attackerSlot);
        _lastHit[victimSlot] = _lastHit[attackerSlot] = frame.TickCount();
        _events.Clear();
        AiEvent? seen = null;
        if (attacker.IsValid && BotIn(attackerSlot) == attacker && victim.IsValid)
        {
            hits.Hurt(attackerSlot, victimSlot, hurt.Taken, Tick);
            seen = hits.OfPlayer(attacker, hurt.Attacker, victim, victimSlot, hurt.Player, hurt.Taken, hurt.Kind, FovOf(attacker), Tick);
        }

        Hurt(victim, attacker, hurt.Taken, vision.DirectionFrom(victimSlot, attackerSlot), BotIds(), Tick, seen, _events);
        Push();
    }

    /// <summary>A bot's hit on something that is no player (a building): what its client showed of it (<see cref="HitSense.OfThing"/>).</summary>
    public void OnEntityHurt(in EntityHurt hurt)
    {
        if (bots.Bots.Count == 0)
            return;
        ActorId attacker = ActorOf(hurt.Attacker, out int attackerSlot);
        if (!attacker.IsValid || BotIn(attackerSlot) != attacker)
            return;
        if (hits.OfThing(attacker, hurt.Attacker, hurt.Victim, hurt.Taken, hurt.Kind, hurt.Critical, FovOf(attacker), Tick) is not { } seen)
            return;
        _events.Clear();
        _events.Add(seen);
        Push();
    }

    public void OnPlayerDied(PlayerDeath death)
    {
        if (bots.Bots.Count == 0)
            return;
        ActorId victim = ActorOf(death.Player, out int victimSlot);
        int killerSlot = 0;
        ActorId killer = death.Attacker != death.Player ? ActorOf(death.Attacker, out killerSlot) : ActorId.None;
        if (killer.IsValid)
            hits.Died(victimSlot, killerSlot, Tick);
        _events.Clear();
        Died(victim, killer, BotIds(), Tick, _events, feed: !game.View.OwnKillFeed);
        Push();
    }

    public void Feed(EntityHandle victim, EntityHandle killer, bool silent)
    {
        if (bots.Bots.Count == 0)
            return;
        ActorId dead = ActorOf(victim, out _);
        ActorId by = killer != victim ? ActorOf(killer, out _) : ActorId.None;
        int hidden = silent ? players.GetTeam(victim) : 0;
        _feedBots.Clear();
        foreach (AiBot b in bots.Bots)
        {
            EntityHandle p = bots.Applier.PlayerOf(b.Id);
            _feedBots.Add((b.Id, p == EntityHandle.None ? 0 : players.GetTeam(p)));
        }

        _events.Clear();
        Fed(dead, by, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_feedBots), hidden, Tick, _events);
        Push();
    }

    private readonly List<(ActorId Bot, int Team)> _feedBots = new();

    public void FeedBuilding(int building, EntityHandle killer)
    {
        if (bots.Bots.Count == 0)
            return;
        ActorId by = ActorOf(killer, out _);
        _events.Clear();
        FedBuilding(building, by, BotIds(), Tick, _events);
        Push();
    }

    /// <summary>A building's line of a game's own feed: every bot's feed shows it (<see cref="AiEventKind.BuildingDestroyed"/>).</summary>
    public static void FedBuilding(int building, ActorId killer, ReadOnlySpan<ActorId> bots, Tick tick, List<AiEvent> into)
    {
        foreach (ActorId b in bots)
            into.Add(AiEvent.BuildingDestroyed(b, tick, building, killer));
    }

    /// <summary>
    /// A line of a game's own feed (<see cref="IBotKillFeed"/>): every bot's feed shows it, but a bot on
    /// <paramref name="hiddenFromTeam"/> (a silent kill's victim's team, 0 for none) that is not the victim itself.
    /// </summary>
    public static void Fed(ActorId victim, ActorId killer, ReadOnlySpan<(ActorId Bot, int Team)> bots, int hiddenFromTeam, Tick tick, List<AiEvent> into)
    {
        if (!victim.IsValid)
            return;
        foreach ((ActorId b, int team) in bots)
        {
            if (hiddenFromTeam != 0 && team == hiddenFromTeam && b != victim)
                continue;
            into.Add(AiEvent.KillFeed(b, tick, victim, killer));
        }
    }

    private Tick Tick => new(frame.TickCount());

    private ActorId[] BotIds() => [.. bots.Bots.Select(b => b.Id)];

    private void Push()
    {
        foreach (AiEvent ev in _events)
            senses.Push(ev);
    }

    /// <summary>
    /// A hit: the victim, if a bot, takes <c>Damaged</c> (from the attacker,
    /// with the indicator's direction); the attacker, if a bot, what its
    /// client showed of the hit (<paramref name="seen"/>: <see cref="HitSense"/>),
    /// when it showed anything. Nobody else is told.
    /// </summary>
    public static void Hurt(ActorId victim, ActorId attacker, int amount, AiVector dirFromVictim, ReadOnlySpan<ActorId> bots,
                            Tick tick, AiEvent? seen, List<AiEvent> into)
    {
        foreach (ActorId b in bots)
        {
            if (b == victim)
                into.Add(AiEvent.Damaged(b, tick, attacker, amount, dirFromVictim, 0));
            else if (b == attacker && victim.IsValid && seen is { } e && e.Bot == b)
                into.Add(e);
        }
    }

    /// <summary>
    /// A death: every bot's kill feed shows it (unless <paramref name="feed"/> is false: a game whose feed is its own,
    /// <see cref="IBotKillFeed"/>); the victim, if a bot, is <c>Killed</c>.
    /// </summary>
    public static void Died(ActorId victim, ActorId killer, ReadOnlySpan<ActorId> bots, Tick tick, List<AiEvent> into, bool feed = true)
    {
        if (!victim.IsValid)
            return;
        foreach (ActorId b in bots)
        {
            if (feed)
                into.Add(AiEvent.KillFeed(b, tick, victim, killer));
            if (b == victim)
                into.Add(AiEvent.Killed(b, tick, killer));
        }
    }

    /// <summary>
    /// The ranks of <paramref name="rows"/>: by frags, most first, then by
    /// deaths, fewest first, then by slot; rank 1 is the leader (§5.4).
    /// </summary>
    public static int[] Ranks(IReadOnlyList<ScoreRow> rows)
    {
        int[] order = [.. Enumerable.Range(0, rows.Count).OrderByDescending(i => rows[i].Frags).ThenBy(i => rows[i].Deaths)
                                                         .ThenBy(i => rows[i].Actor.Slot)];
        int[] rank = new int[rows.Count];
        for (int r = 0; r < order.Length; r++)
            rank[order[r]] = r + 1;
        return rank;
    }

    public void OnPostThink(float frameTime)
    {
        Tick tick = Tick;
        _events.Clear();
        // Brains made again (a room's navigation installed: AiSenses.RemakeBrains) hold none of what the last were told: the
        // rows, teams, scores and friendly fire go to them again (review r5-snp3 T3).
        if (senses.Remakes != _remakesSeen)
        {
            _remakesSeen = senses.Remakes;
            ForgetTold();
        }

        Lives(tick);
        if (tick.Value % SpectatorTicks == 0)
        {
            Watchers(tick);
            Teams(tick);
        }

        if (tick.Value % ScoreTicks == 0)
            Scores(tick);
        Push();
    }

    /// <summary>A bot's own death and respawn, from its HUD: alive again after dead is <c>Spawned</c>.</summary>
    private void Lives(Tick tick)
    {
        foreach (AiBot b in bots.Bots)
        {
            EntityHandle p = bots.Applier.PlayerOf(b.Id);
            bool alive = p != EntityHandle.None && players.IsAlive(p) && players.GetObserverMode(p) == ObserverMode.None;
            if (_alive.TryGetValue(b.Id.Slot, out bool was) && !was && alive)
                _events.Add(AiEvent.Spawned(b.Id, tick, vision.ReadOf(b.Id.Slot)?.Origin ?? AiVector.Zero));
            _alive[b.Id.Slot] = alive;
        }
    }

    /// <summary>
    /// Who has gone to watch or come back, for every bot's memory (§4.1). A bot added
    /// later is not told of one already watching: it has nothing to forget, and nothing
    /// tells it of them (the rows and the taps leave them out).
    /// </summary>
    private void Watchers(Tick tick)
    {
        foreach ((EntityHandle player, PlayerRecord _) in directory.All)
        {
            int slot = entities.GetIndex(player);
            if (slot is < 1 or >= VisionPass.Slots || BotIn(slot).IsValid)
                continue;
            ActorId actor = ActorDirectory.HumanActor(slot, player);
            if (!WatchingChanged(_watching, slot, actor, Spectators.Is(players, player), out bool watching))
                continue;
            // Back on the board as anyone new is: every bot is told the row again.
            foreach ((ActorId Bot, ActorId Actor) key in _shown.Keys.Where(k => k.Actor == actor).ToArray())
                _shown.Remove(key);
            foreach (AiBot b in bots.Bots)
                _events.Add(AiEvent.ActorSpectating(b.Id, tick, actor, watching));
        }
    }

    /// <summary>Whether <paramref name="actor"/> in <paramref name="slot"/> has just gone to watch or come back; <paramref name="watched"/> is kept by slot.</summary>
    public static bool WatchingChanged(ActorId[] watched, int slot, ActorId actor, bool now, out bool watching)
    {
        watching = now;
        if (now == (watched[slot] == actor))
            return false;
        watched[slot] = now ? actor : ActorId.None;
        return true;
    }

    /// <summary>
    /// The rows of those in the game (§4.1, §5.4): a spectator atop the board is nobody's leader.
    /// </summary>
    public static void RowsInTheGame(IEnumerable<(EntityHandle Player, PlayerRecord Record)> all, Func<EntityHandle, int> slotOf, Func<int, ActorId> botIn, IEnginePlayers players, List<ScoreRow> into,
                                     Func<EntityHandle, int> teamOf, Func<EntityHandle, int> classOf)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(teamOf);
        ArgumentNullException.ThrowIfNull(classOf);
        ArgumentNullException.ThrowIfNull(slotOf);
        ArgumentNullException.ThrowIfNull(botIn);
        ArgumentNullException.ThrowIfNull(into);
        into.Clear();
        foreach ((EntityHandle player, PlayerRecord record) in all)
        {
            int slot = slotOf(player);
            if (slot is < 1 or >= VisionPass.Slots || Spectators.Is(players, player))
                continue;
            ActorId bot = botIn(slot);
            into.Add(new ScoreRow(bot.IsValid ? bot : ActorDirectory.HumanActor(slot, player), record.Kills, record.Deaths, teamOf(player), classOf(player)));
        }
    }

    /// <summary>
    /// Every player's team column and the team scores as each bot's HUD has them
    /// (plan_bots_teams_tf2 B.2, B.9): a change, or a bot that has not been told, is an
    /// <c>ActorTeam</c> (the bot's own included) and a <c>MatchState</c>.
    /// </summary>
    private void Teams(Tick tick)
    {
        _teamRows.Clear();
        foreach ((EntityHandle player, PlayerRecord _) in directory.All)
        {
            int slot = entities.GetIndex(player);
            if (slot is < 1 or >= VisionPass.Slots || Spectators.Is(players, player))
                continue;
            ActorId bot = BotIn(slot);
            _teamRows.Add((bot.IsValid ? bot : ActorDirectory.HumanActor(slot, player), teams.TeamOf(player)));
        }

        ActorId[] ids = BotIds();
        TellTeams(_teamRows, ids, _toldTeam, tick, _events);
        for (int team = TeamRule.FirstGameTeam; team <= TeamRule.LastGameTeam; team++)
            TellScore(team, teams.Score(team), ids, _toldScores, tick, _events);
        bool ff = teams.FriendlyFire;
        foreach (ActorId b in ids)
        {
            if (_toldFriendlyFire.TryGetValue(b, out bool was) && was == ff)
                continue;
            _toldFriendlyFire[b] = ff;
            _events.Add(AiEvent.FriendlyFireSet(b, tick, ff));
        }
    }

    /// <summary>
    /// Each bot is told each row's team when it differs from what that bot was last told
    /// (nothing for a team 0 it was never told otherwise): the <c>player_team</c> event a
    /// client gets, and the column a client joining later reads.
    /// </summary>
    public static void TellTeams(IReadOnlyList<(ActorId Actor, int Team)> rows, ReadOnlySpan<ActorId> bots,
                                 Dictionary<(ActorId Bot, ActorId Actor), int> told, Tick tick, List<AiEvent> into)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(told);
        ArgumentNullException.ThrowIfNull(into);
        foreach (ActorId b in bots)
        {
            foreach ((ActorId actor, int team) in rows)
            {
                int was = told.GetValueOrDefault((b, actor));
                if (was == team)
                    continue;
                told[(b, actor)] = team;
                into.Add(AiEvent.ActorTeam(b, tick, actor, team, was));
            }
        }
    }

    /// <summary>Each bot is told <paramref name="team"/>'s score when it differs from what it was last told (0 before).</summary>
    public static void TellScore(int team, int score, ReadOnlySpan<ActorId> bots, Dictionary<(ActorId Bot, int Team), int> told,
                                 Tick tick, List<AiEvent> into)
    {
        ArgumentNullException.ThrowIfNull(told);
        ArgumentNullException.ThrowIfNull(into);
        foreach (ActorId b in bots)
        {
            if (told.GetValueOrDefault((b, team)) == score)
                continue;
            told[(b, team)] = score;
            into.Add(AiEvent.MatchState(b, tick, team, score));
        }
    }

    private void Scores(Tick tick)
    {
        RowsInTheGame(directory.All, entities.GetIndex, BotIn, players, _rows, teams.TeamOf, game.View.ScoreboardClass);
        TellRows(_rows, Ranks(_rows), BotIds(), _shown, tick, _events);
    }

    /// <summary>
    /// Each bot is told each row when what its scoreboard shows of it differs from what that bot was last told: frags, deaths,
    /// rank, team, and the class for a row on the bot's own team (0 for another's, whose class the board does not show). Told
    /// per bot, as <see cref="TellTeams"/> is, so a bot added after a row was sent is told it, and a class change with no score
    /// change is news.
    /// </summary>
    public static void TellRows(IReadOnlyList<ScoreRow> rows, int[] ranks, ReadOnlySpan<ActorId> bots,
                                Dictionary<(ActorId Bot, ActorId Actor), (int Frags, int Deaths, int Rank, int Team, int Class)> told, Tick tick, List<AiEvent> into)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(ranks);
        ArgumentNullException.ThrowIfNull(told);
        ArgumentNullException.ThrowIfNull(into);
        foreach (ActorId b in bots)
        {
            int own = 0;
            foreach (ScoreRow r in rows)
            {
                if (r.Actor == b)
                    own = r.Team;
            }

            for (int i = 0; i < rows.Count; i++)
            {
                ScoreRow r = rows[i];
                int cls = own != 0 && r.Team == own ? r.Class : 0;
                var shown = (r.Frags, r.Deaths, ranks[i], r.Team, cls);
                if (told.TryGetValue((b, r.Actor), out var was) && was == shown)
                    continue;
                told[(b, r.Actor)] = shown;
                into.Add(AiEvent.ScoreboardRow(b, tick, r.Actor, r.Frags, r.Deaths, ranks[i], r.Team, cls));
            }
        }
    }
}
