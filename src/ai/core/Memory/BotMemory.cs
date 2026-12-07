namespace SourceSharp.Ai;

/// <summary>
/// What a bot's memory works over for one map (plan_hl2mp_ai §5.0): the map's
/// knowledge, its graph (null with no navigation), the tick length, the
/// identity an opponent's habits are kept under (§5.2), and the map's static
/// sight between cells for planning cover (null with none). Its
/// <see cref="Experience"/> is what players did on the map before
/// (plan_bots_teams_tf2 Part G, G.3), never null: empty with no store.
/// </summary>
public sealed record MemoryWorld(MapKnowledge Map, NavGraph? Graph, float TickSeconds, Func<ActorId, string> IdentityOf, ICellSight? Sight = null, ChokeSlot? Chokes = null)
{
    /// <summary>Where the map's experience turns up and is replaced at a round's start; a world made without one holds an empty one.</summary>
    public ExperienceSlot ExperienceSlot { get; init; } = new();

    /// <summary>The snapshot of the map's experience a decide reads now.</summary>
    public MapExperience Experience => ExperienceSlot.Current;

    public static MemoryWorld Empty(float tickSeconds = 0.015f)
        => new(MapKnowledge.Empty(new WeaponKnowledge([])), null, tickSeconds, id => id.ToString());
}

/// <summary>
/// A bot's memory at work (plan_hl2mp_ai §5.1): applies each event the bot
/// perceived and each tick's view to its <see cref="Blackboard"/> and to the
/// habits it keeps of each opponent, and lets time pass (confidence and
/// habits decay, ammo estimates widen). Every input is a perception: nothing
/// here can read the truth. Deterministic: integer and float updates in a
/// fixed order.
/// </summary>
public sealed class BotMemory
{
    /// <summary>How long after the bot hurt an opponent a loss of sight counts as a retreat when hurt.</summary>
    public const float HurtRetreatSeconds = 2f;

    /// <summary>How long standing in one cell is camping (§5.1: 3 s).</summary>
    public const float CampSeconds = 3f;

    /// <summary>How long into a contact its direction (closing or not) is judged.</summary>
    public const float ContactSeconds = 1f;

    private readonly MemoryParams _params;
    private readonly HabitStore _habits;
    private readonly Track[] _track;
    private Tick _lastAdvance;
    private bool _chokesKnown;

    public BotMemory(ActorId bot, int slots, MemoryParams p, MemoryWorld world, HabitStore habits)
    {
        Bot = bot;
        _params = p;
        World = world;
        _habits = habits;
        Board = new Blackboard(slots) { OwnSlot = bot.Slot };
        Board.KnowItems(world.Map);
        _track = new Track[slots];
        _drawnTrack = new Track[slots];
        _drawnTrackOf = new ActorId[slots];
    }

    // An alias's tracking (ActorId.Alias), apart from the real player's in the same slot, as its row is: by the row's place
    // in the board's pool of drawn rows, started again when that place holds another alias.
    private readonly Track[] _drawnTrack;
    private readonly ActorId[] _drawnTrackOf;
    private Track _spareTrack;

    private ref Track TrackOf(ActorId id)
    {
        if (!id.IsAlias)
            return ref _track[id.Slot];
        int i = Board.DrawnIndexOf(id);
        if (i < 0)
        {
            _spareTrack = default;
            return ref _spareTrack;
        }

        if (_drawnTrackOf[i] != id)
            (_drawnTrack[i], _drawnTrackOf[i]) = (default, id);
        return ref _drawnTrack[i];
    }

    // The one working block this memory's predictors share (they step one after another on the
    // bot's own thread), made with the first of them.
    private PredictorScratch? _scratch;

    /// <summary>
    /// The belief of where <paramref name="a"/> is, made when the bot first has a place on the graph
    /// to believe it at (<paramref name="at"/>): the callers are an enemy lost from sight, heard, or
    /// called out, never a teammate (B.3). Null with no nav graph, or before such a place. A slot
    /// nobody was lost in holds none: a memory of many slots pays some 40 KB for each opponent it
    /// has met, not for each slot.
    /// </summary>
    private PositionPredictor? Belief(KnownActor a, CellId at)
    {
        if (a.Where is null && at.IsValid && World.Graph is { } graph)
            a.Where = new PositionPredictor(graph, _scratch ??= new PredictorScratch(graph.CellCount));
        return a.Where;
    }

    /// <summary>
    /// The speed <paramref name="a"/> is believed to move at while unseen: its class's run, as the
    /// game's knowledge has it (<see cref="MapKnowledge.Bodies"/>), by the class the bot takes it for.
    /// </summary>
    public float OpponentSpeed(KnownActor a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return World.Map.Bodies.Of(a.ClassBelieved).RunSpeed;
    }

    public ActorId Bot { get; }

    /// <summary>What the bot's steps cost by part, for an instrument (<see cref="StepCost"/>): the memory marks its own parts. Null in a game.</summary>
    public StepCost? Cost { get; init; }

    /// <summary>The last time the bot killed someone it held a grudge against (§5.5).</summary>
    public (ActorId Who, Tick When) LastRevenge { get; private set; }

    public Blackboard Board { get; }

    public MemoryWorld World { get; }

    public MemoryParams Params => _params;

    /// <summary>Where the bot itself was at its last view.</summary>
    public AiVector Self { get; private set; }

    public bool Alive { get; private set; }

    /// <summary>The bot's own team, as its HUD shows it (plan_bots_teams_tf2 B.2); 0 when the mode plays none.</summary>
    public int Team { get; private set; }

    /// <summary>Whether <paramref name="a"/> is on the bot's team now (<see cref="TeamRule.Friends"/>).</summary>
    public bool IsFriend(KnownActor a) => TeamRule.Friends(Team, a.Team);

    /// <summary>
    /// The last teammate whose hit or kill the bot took (plan_bots_teams_tf2 B.3): a
    /// <c>friendly_fire</c> moment, never a grudge. Who the attacker was is judged by
    /// the team on its row when the hit is applied, so a swapper's earlier hits stay a foe's.
    /// </summary>
    public (ActorId Who, Tick When) LastFriendlyFire { get; private set; }

    /// <summary>Whether a teammate can be hurt (<c>mp_friendlyfire</c>, as the bot was told): the splash gate's (B.5).</summary>
    public bool FriendlyFireOn { get; private set; }

    /// <summary>A teammate's callout as the bot heard it (plan_bots_teams_tf2 B.4).</summary>
    public readonly record struct HeardCallout(CalloutKind Kind, AiVector Place, int Count, Tick Tick, ActorId Speaker);

    /// <summary>The last enemy callout heard from a teammate; Kind None before one.</summary>
    public HeardCallout LastEnemyCall { get; private set; }

    /// <summary>The last rally call heard (or made: the caller hears its own words); Kind None before one.</summary>
    public HeardCallout LastRally { get; private set; }

    /// <summary>The last push call heard.</summary>
    public HeardCallout LastPush { get; private set; }

    /// <summary>The last "going around" heard.</summary>
    public HeardCallout LastGoingAround { get; private set; }

    /// <summary>The last teammate's call for help heard (its count 1: for a healer), and the last warning of something to keep away from.</summary>
    public HeardCallout LastHelpCall { get; private set; }

    public HeardCallout LastHazardCall { get; private set; }

    /// <summary>
    /// A building the bot's own hit showed (<see cref="HitCues.Building"/>: its number over it, lane r3hit): the binding's id
    /// for it, its type, team and level as drawn, where, and when.
    /// </summary>
    public readonly record struct ThingHit(int Id, int Type, int Team, int Level, AiVector At, Tick Tick);

    private readonly List<ThingHit> _thingHits = new();

    /// <summary>The buildings this step's hits showed (<see cref="ThingHit"/>), cleared as each step begins.</summary>
    public IReadOnlyList<ThingHit> ThingHits => _thingHits;

    /// <summary>
    /// The last hit the bot's client showed on nobody it could see (the hit sound, a crit's sound: lane r3hit) where its own
    /// shot landed; tick 0 for none. Who took it the bot cannot say; that someone did, there, it knows.
    /// </summary>
    public (AiVector At, Tick Tick) LastBlindHit { get; private set; }

    /// <summary>
    /// The hits placed (lane r4hit's counters): enemies out of sight placed by a hit on their body
    /// (<see cref="PlacedByHit"/>), and hits nobody was seen to take placed at the bot's own blast (<see cref="LastBlindHit"/>).
    /// </summary>
    public int BodiesPlacedByHit { get; private set; }

    public int BlindHitsPlaced { get; private set; }

    // The last blind hits placed, as many as the board holds investigations: which of its investigations a hit made.
    private readonly (AiVector At, Tick Tick)[] _blindHits = new (AiVector, Tick)[Blackboard.InvestigationCapacity];
    private int _blindHitNext;

    /// <summary>Whether <paramref name="sound"/> is the place to look into that a hit nobody was seen to take made (not a sound heard).</summary>
    public bool FromBlindHit(in Investigation sound)
    {
        if (sound.Source.IsValid || sound.Kind != SoundKind.Pain)
            return false;
        foreach ((AiVector at, Tick tick) in _blindHits)
        {
            if (tick.Value > 0 && tick == sound.Tick && at == sound.Position)
                return true;
        }

        return false;
    }

    /// <summary>How wide a hit's place narrows an unseen enemy's belief: the number floats over his body (tf_hud_account.cpp:630-639).</summary>
    public const float HitPlaceWidth = 64f;

    /// <summary>A teammate the bot saw die to an enemy it also saw (B.5's Trade): the killer and when; none before one.</summary>
    public (ActorId Killer, Tick When) TradeChance { get; private set; }

    /// <summary>When the bot's team last killed an enemy, the bot's own kills included (B.5's no-progress read); tick 0 for never.</summary>
    public Tick LastTeamKill { get; private set; }

    /// <summary>Callouts taken, and those dropped (a speaker no longer a friend, or about someone who now is).</summary>
    public int CalloutsHeard { get; private set; }

    public int CalloutsDropped { get; private set; }

    /// <summary>How many hits and kills by a teammate the bot has taken.</summary>
    public int FriendlyFireTaken { get; private set; }

    // An enemy's memory is built; a teammate's never is (B.3): no ammo estimate, habits or grudge,
    // and no belief of where it is (KnownActor.Where). Losing sight of a teammate, or hearing one,
    // starts no spread over the graph: a target, a prefire and a pincer read an enemy's belief, and
    // on ctf_2fort with twelve bots the teammates' beliefs were five in six of every hop the brains
    // made, which was 99 % of a decide's time (tools/ai-replay cost). KnownActor.BelievedAt of a
    // teammate is where it was last seen or heard (HL2MP's DenyItem asks it of anyone with habits,
    // a teammate who was an enemy before among them).
    private bool Foe(KnownActor a) => !IsFriend(a);

    private void FriendlyFire(ActorId who, Tick tick)
    {
        LastFriendlyFire = (who, tick);
        FriendlyFireTaken++;
    }

    /// <summary>The weapons the bot holds (its HUD), a mask of catalog kinds; 0 before the first <see cref="AiEventKind.Holdings"/>.</summary>
    public int HeldKinds { get; private set; }

    /// <summary>The level's choke points once the bot was told they are worked out (<see cref="AiEventKind.ChokesKnown"/>), else null.</summary>
    public ChokeMap? Chokes => _chokesKnown ? World.Chokes?.Map : null;

    /// <summary>Whether a streak can start (§5.5): off until told, so a recording made before them replays as it was.</summary>
    public bool StreaksOn { get; private set; }

    /// <summary>A streak a console asked for: how many were, and the last's <see cref="AiEvent.StreakHot"/> or <see cref="AiEvent.StreakCold"/>.</summary>
    public (int Seq, int Code) StreakAsked { get; private set; }

    /// <summary>When the bot's last two kills were; tick 0 for none.</summary>
    public (Tick Last, Tick Before) OwnKills { get; private set; }

    /// <summary>When the bot's last two deaths were; tick 0 for none.</summary>
    public (Tick Last, Tick Before) OwnDeaths { get; private set; }

    /// <summary>The last answer to a look along a line (§5.4's prefire): the ask's number, the point, and whether it was clear.</summary>
    public (int Ask, AiVector Point, bool Clear) LastLine { get; private set; }

    /// <summary>The habits of <paramref name="opponent"/> on this map.</summary>
    public OpponentHabits HabitsOf(ActorId opponent)
    {
        if (Cached(opponent) is { } h)
            return h;
        h = _habits.For(World.Map.Map, World.IdentityOf(opponent), World.Graph?.CellCount ?? 0);
        Cache(opponent, h);
        return h;
    }

    public bool TryHabits(ActorId opponent, out OpponentHabits? habits)
    {
        habits = Cached(opponent);
        if (habits is not null)
            return true;
        if (!_habits.TryGet(World.Map.Map, World.IdentityOf(opponent), out habits) || habits is null)
            return false;
        Cache(opponent, habits);
        return true;
    }

    // An opponent's habits by slot, so a steady step asks no identity (a string) of the world.
    private (ActorId Id, OpponentHabits? Habits)[]? _habitCache;

    private OpponentHabits? Cached(ActorId id)
        => _habitCache is { } c && (uint)id.Slot < (uint)c.Length && c[id.Slot].Id == id ? c[id.Slot].Habits : null;

    private void Cache(ActorId id, OpponentHabits h)
    {
        _habitCache ??= new (ActorId, OpponentHabits?)[Board.Slots];
        if ((uint)id.Slot < (uint)_habitCache.Length)
            _habitCache[id.Slot] = (id, h);
    }

    private float Dt => World.TickSeconds;

    private CellId CellAt(AiVector p) => World.Graph?.FindCell(p + new AiVector(0f, 0f, 1f)) ?? CellId.None;

    private bool Facts(int weapon, out WeaponFacts f) => World.Map.Weapons.TryGet(weapon, out f);

    /// <summary>One decide step's inputs: the events since the last, then the view, then time.</summary>
    public void Step(Tick tick, PerceivedView view, ReadOnlySpan<AiEvent> events)
    {
        ArgumentNullException.ThrowIfNull(view);
        // The teams the view renders hold for this step's events too: a newly seen
        // teammate's sight is a teammate's from its first event.
        if (view.Self.Team != Team)
            Swapped(view.Self.Team, tick);
        foreach (ref readonly ActorFacts f in view.Sighted)
        {
            if (Board.Of(f.Id, make: true) is { } seen && seen.Team != f.Team)
                Reclassified(seen, f.Team, tick);
        }

        _thingHits.Clear();
        foreach (AiEvent e in events)
            Apply(e);
        Cost?.Mark(StepPart.Events, events.Length);
        Observe(view);
        Cost?.Mark(StepPart.Observe, view.SightedCount);
        Advance(tick);
    }

    public void Apply(in AiEvent e)
    {
        // The bot is not one of the actors it remembers (its own scoreboard
        // row and kill-feed line are its HUD's, not an opponent's). A building
        // line it scored is still a building the feed shows it destroyed.
        if (e.Kind == AiEventKind.ActorTeam && e.Other == Bot)
        {
            if (e.Code != Team)
                Swapped(e.Code, e.Tick);
            return;
        }

        // The round's and the objectives' events are the game's, told alike to every client: none is about an actor to
        // remember, and the bot's own flag pick-up is one of them.
        if (AiEvent.IsGameEvent(e.Kind))
        {
            GameEvent(e);
            return;
        }

        if (e.Other == Bot && e.Kind is not (AiEventKind.Killed or AiEventKind.Damaged or AiEventKind.BuildingDestroyed))
            return;

        if (e.Kind == AiEventKind.ActorSpectating)
        {
            Spectating(e.Other, e.Code != 0);
            return;
        }

        // Nothing is learnt of someone watching, whatever comes (§4.1): the taps tell nothing, and this holds if one does.
        if (Board.Of(e.Other, make: false) is { Spectating: true })
            return;

        switch (e.Kind)
        {
            case AiEventKind.Holdings:
                HeldKinds = e.Code;
                break;
            case AiEventKind.ChokesKnown:
                _chokesKnown = true;
                break;
            case AiEventKind.StreaksSet:
                if (e.Code is AiEvent.StreaksOff or AiEvent.StreaksOn)
                    StreaksOn = e.Code == AiEvent.StreaksOn;
                else
                    StreakAsked = (StreakAsked.Seq + 1, e.Code);
                break;
            case AiEventKind.LineAnswer:
                LastLine = (e.Code, e.Position, e.Amount > 0f);
                break;
            case AiEventKind.SightGained:
                Gained(e);
                break;
            case AiEventKind.SightLost:
                Lost(e);
                break;
            case AiEventKind.SoundHeard:
                Heard(e);
                break;
            case AiEventKind.SeenFire:
                if (Board.Of(e.Other, make: true) is { } shooter)
                    Fired(shooter, e.Code2, Math.Max(1, e.Code), e.Tick);
                break;
            case AiEventKind.SeenReload:
                if (Board.Of(e.Other, make: true) is { } reloader)
                    Reload(reloader, e.Code2 >= 0 ? e.Code2 : reloader.WeaponSeen, (ReloadPhase)e.Code, (int)e.Amount, e.Tick);
                break;
            case AiEventKind.Damaged:
                Board.LastDamageDir = e.Position;
                Board.LastDamageTick = e.Tick;
                if (e.Other.IsValid && e.Other != Bot)
                    Board.LastAttackTick = e.Tick;
                if (Board.Of(e.Other, make: true) is { } attacker)
                {
                    if (!Foe(attacker))
                    {
                        // With friendly fire off a teammate cannot hurt the bot: the one that did is a Spy (stock's RealizeSpy).
                        if (!FriendlyFireOn)
                            attacker.UnmaskedAt = e.Tick;
                        FriendlyFire(attacker.Id, e.Tick);
                        break;
                    }

                    attacker.DamageTakenFrom += e.Amount;
                    if (attacker.EverSeen)
                        HabitsOf(attacker.Id).Engaged(Self.DistanceTo(attacker.LastSeenPos));
                }

                break;
            case AiEventKind.DealtDamage:
                // A format-12 recording's hit, replayed as it was made: the health it left, which no client shows.
                if (Board.Of(e.Other, make: true) is { } victim)
                {
                    victim.HealthEstimate = e.Code;
                    if (!Foe(victim))
                    {
                        // The bot's own hit on a teammate with friendly fire off: the game let it land, so it is a Spy.
                        if (!FriendlyFireOn)
                            victim.UnmaskedAt = e.Tick;
                        break;
                    }
                    Engaged(victim, e.Tick);
                }

                break;
            case AiEventKind.HitSeen:
                HitSeen(in e);
                break;
            case AiEventKind.KillFeed:
                if (e.Killer == Bot)
                    OwnKills = (e.Tick, OwnKills.Last);
                // A disguise the bot watched fall (ShownActors tells it under the alias): the body was a Spy's, so the name
                // it wore is no one's death; its drawn row goes, and the name is the real player's row again (review
                // r3-spy-3 finding 5: a dead "Bob" said the opposite of what the player saw).
                if (e.Other.IsAlias)
                {
                    Board.ForgetDrawn(e.Other);
                    break;
                }

                if (Board.Of(e.Other, make: true) is { } dead)
                {
                    TeamKillFeed(dead, e.Killer, e.Tick);
                    // It comes back at full health with a clip nobody knows (§5.2).
                    // Seen where it fell, a moment ago: one more time found there (§5.5).
                    if (Foe(dead) && dead.EverSeen && (e.Tick - dead.LastSeenTick) * World.TickSeconds < CampSeconds && World.Graph is { } graph)
                    {
                        CellId fell = graph.FindCell(dead.LastSeenPos + new AiVector(0f, 0f, 1f));
                        if (fell.IsValid)
                            HabitsOf(dead.Id).Camped(fell);
                    }

                    dead.Dead = true;
                    dead.DiedTick = e.Tick;
                    dead.Downed = false;
                    dead.InSight = false;
                    dead.HealthEstimate = 100;
                    dead.HurtByBotTick = default;
                    dead.Ammo.Reset();
                    dead.Where?.Clear();
                    dead.Confidence = 0f;
                    if (new ActorId(e.Code, e.Code2) == Bot && Foe(dead) && dead.GrudgeAt(e.Tick, World.TickSeconds) > 0f)
                    {
                        dead.Avenged(e.Tick, World.TickSeconds);
                        LastRevenge = (dead.Id, e.Tick);
                    }

                    NameDied(dead);
                }

                break;
            case AiEventKind.Killed:
                OwnDeaths = (e.Tick, OwnDeaths.Last);
                if (e.Other != Bot && Board.Of(e.Other, make: true) is { } killer)
                {
                    if (Foe(killer))
                        killer.AddGrudge(e.Tick, World.TickSeconds, 1f);
                    else
                        FriendlyFire(killer.Id, e.Tick);
                }

                Board.ForgetLife();
                break;
            case AiEventKind.ScoreboardRow:
                if (Board.Of(e.Other, make: true) is { } row)
                {
                    row.Frags = e.Code;
                    row.Deaths = e.Code2;
                    row.Rank = (int)e.Amount;
                    row.BoardTeam = (int)e.Position.X;
                    // A class the board shows changed for a player out of sight: he changed class, so the body drawn earlier
                    // no longer says what he is (an alias keeps what was drawn of it: the disguise is what the bot sees).
                    int boardClass = (int)e.Position.Y;
                    if (boardClass != 0 && boardClass != row.BoardClass && !row.Id.IsAlias && !row.InSight)
                        row.ClassSeen = 0;
                    row.BoardClass = boardClass;
                    Board.ScoredName(row.Id.Slot);
                }

                break;
            case AiEventKind.ItemSeen:
                Board.SeeItem(e.Code, e.Code2 != 0, e.Tick, Dt);
                break;
            case AiEventKind.ActorTeam:
                if (Board.Of(e.Other, make: true) is { } swapped)
                {
                    Reclassified(swapped, e.Code, e.Tick);
                    // The name changed sides: the bodies remembered under it out of sight are on its new side (review r3-spy
                    // finding 5); one in sight is what the bot sees.
                    if (!swapped.Id.IsAlias)
                    {
                        (int team, Tick at) = (e.Code, e.Tick);
                        Board.EachDrawnOutOfSight(swapped.Id.Slot, a => Reclassified(a, team, at));
                    }
                }

                break;
            case AiEventKind.MatchState:
                Board.SetTeamScore(e.Code, e.Code2);
                break;
            case AiEventKind.FriendlyFireSet:
                FriendlyFireOn = e.Code != 0;
                break;
            case AiEventKind.Nemesis:
                if (Board.Of(e.Other, make: true) is { } marked)
                {
                    marked.Nemesis = e.Code != 0;
                    Board.ScoredName(marked.Id.Slot);
                }

                break;
            case AiEventKind.Callout:
                Callout(e);
                break;
            case AiEventKind.Arrived:
                LastArrived = (e.Tick, e.Position);
                break;
            case AiEventKind.AllyDamaged:
                LastAllyHurt = (e.Other, e.Killer, e.Tick, e.Position);
                break;
            case AiEventKind.AllyDied:
                LastAllyDied = (e.Other, e.Killer, e.Tick, e.Position);
                AlliesLost++;
                if (Board.Of(e.Other, make: false) is { } fallen)
                {
                    fallen.Dead = true;
                    fallen.InSight = false;
                    NameDied(fallen);
                }

                break;
            case AiEventKind.Bumped:
                // Solid to the bot: an enemy, whatever its client draws (stock's CTFBot::Touch, tf_bot.cpp:1445-1465).
                // Only a body drawn as a teammate: a real enemy touched is no news, and his mark would call "Spy!" at him
                // if he were ever balanced onto the bot's team (review 2, G5).
                if (Board.Of(e.Other, make: true) is { } bumped && !Foe(bumped))
                    bumped.UnmaskedAt = e.Tick;
                break;
            case AiEventKind.BuildingDestroyed:
                _buildingsFed[_buildingsFedNext++ % _buildingsFed.Length] = (e.Code, e.Tick);
                BuildingsFedCount++;
                break;
            case AiEventKind.SeenDisguising:
                SeenDisguisings++;
                // A body drawn as a teammate that the bot watched put the disguise on (stock's RealizeSpy on TF_COND_DISGUISING
                // in sight, tf_bot_vision.cpp:419-423): a re-dress in plain sight keeps the mark it had, and an undressed Spy
                // seen dressing is one. Not in the second after the bot's own team change, when every drawing changes at once.
                if (Board.Of(e.Other, make: true) is { } dressing && !Foe(dressing)
                    && !(OwnSwap.Value > 0 && Math.Abs(e.Tick - OwnSwap) * Dt < SwapSettleSeconds))
                    dressing.UnmaskedAt = e.Tick;
                break;
            case AiEventKind.HeroDowned:
                if (Board.Of(e.Other, make: true) is { } hero)
                    hero.Downed = e.Code != 0;
                break;
            case AiEventKind.Order:
                // A teammate's order only (B.9: one who swapped away is not listened to).
                if (Board.Of(e.Other, make: true) is { } from && IsFriend(from))
                    LastOrder = ((OrderKind)e.Code, e.Other, e.Tick);
                break;
        }
    }

    // ------------------------------------------------------------------ the round and the objectives (format 14)

    /// <summary>
    /// A round, timer or objective event (lane r5evt): what the deciders read of them kept. A point captured is lost or
    /// taken by the bot's team as it stands when told; a bot on no game team counts neither.
    /// </summary>
    private void GameEvent(in AiEvent e)
    {
        switch (e.Kind)
        {
            case AiEventKind.RoundRestart or AiEventKind.GameOver:
                RoundEnd = null;
                break;
            case AiEventKind.RoundStarted or AiEventKind.RoundActive:
                RoundEnd = null;
                RoundTimer = (e.Tick, e.Amount, e.Velocity.X != 0f);
                break;
            case AiEventKind.SetupFinished or AiEventKind.TimerUpdated or AiEventKind.TimerTimeAdded or AiEventKind.TimerSecondsLeft:
                RoundTimer = (e.Tick, e.Amount, e.Velocity.X != 0f);
                break;
            case AiEventKind.RoundWon:
                RoundEnd = (e.Code, e.Tick);
                break;
            case AiEventKind.PointContested:
                Contests++;
                LastContest = (e.Code, (int)e.Position.X, e.Code2, e.Tick);
                break;
            case AiEventKind.PointCaptured when TeamRule.IsGameTeam(Team):
                if (e.Code2 == Team)
                {
                    PointsTaken++;
                    LastPointTaken = (e.Code, e.Tick);
                }
                else
                {
                    PointsLost++;
                    LastPointLost = (e.Code, e.Tick);
                }

                break;
        }
    }

    /// <summary>
    /// The round's end as the bot's HUD showed it (<see cref="AiEventKind.RoundWon"/>): the winning team (0 none) and when;
    /// null while a round runs (a round's start, restart or going live clears it, and the game's end: stock's
    /// <c>RoundHasBeenWon</c> is the win state only).
    /// </summary>
    public (int Winner, Tick When)? RoundEnd { get; private set; }

    /// <summary>
    /// The round timer as the bot's HUD last showed it with a timer event (format 14's timer-bearing kinds carry it in
    /// Amount, its pause in Velocity's X): when, its seconds left then (-1: no timer), and whether it stood paused; null
    /// before any.
    /// </summary>
    public (Tick Told, float SecondsLeft, bool Paused)? RoundTimer { get; private set; }

    /// <summary>
    /// Seconds left on the round timer at <paramref name="now"/>, counted down from what the bot was last shown: 0 with no
    /// timer (stock's <c>CTFBot::GetTimeLeftToCapture</c> answers 0 then, tf_bot.cpp:2275-2286), never below 0;
    /// infinite before the bot was shown any.
    /// </summary>
    public float RoundTimeLeft(Tick now)
        => RoundTimer is not { } t ? float.PositiveInfinity
           : t.SecondsLeft < 0f ? 0f
           : t.Paused ? t.SecondsLeft
           : MathF.Max(0f, t.SecondsLeft - (now - t.Told) * Dt);

    /// <summary>Captures begun the bot was told of, all told, and the last: the point, its owner, the team taking it, when.</summary>
    public int Contests { get; private set; }

    public (int Point, int Owner, int Capping, Tick When) LastContest { get; private set; }

    /// <summary>Points the bot's team lost (another team captured them), all told, and the last: which and when.</summary>
    public int PointsLost { get; private set; }

    public (int Point, Tick When) LastPointLost { get; private set; }

    /// <summary>Points the bot's team captured, all told, and the last: which and when.</summary>
    public int PointsTaken { get; private set; }

    public (int Point, Tick When) LastPointTaken { get; private set; }

    /// <summary>The last order a teammate gave in team chat (B.5, Q5): what, who, when; None before one.</summary>
    public (OrderKind Kind, ActorId From, Tick When) LastOrder { get; private set; }

    /// <summary>When and where the bot last reached the place its intent moved it to (<see cref="AiEventKind.Arrived"/>); tick 0 before.</summary>
    public (Tick When, AiVector Where) LastArrived { get; private set; }

    /// <summary>The last teammate the bot knew hurt (<see cref="AiEventKind.AllyDamaged"/>): who, by whom, when, where; None before one.</summary>
    public (ActorId Ally, ActorId Attacker, Tick When, AiVector Where) LastAllyHurt { get; private set; }

    /// <summary>The last teammate the bot knew killed (<see cref="AiEventKind.AllyDied"/>): who, by whom, when, where; None before one.</summary>
    public (ActorId Ally, ActorId Killer, Tick When, AiVector Where) LastAllyDied { get; private set; }

    /// <summary>How many teammates the bot has known to die this level (a morale's count, <see cref="AiEventKind.AllyDied"/>).</summary>
    public int AlliesLost { get; private set; }

    /// <summary>
    /// A real player's death reaches the bodies the bot remembers under his name out of sight (review r3-spy finding 5): the
    /// board answers his slot with the body last perceived under the name, which would otherwise live on where it was seen.
    /// One in sight is what the bot sees alive.
    /// </summary>
    private void NameDied(KnownActor dead)
    {
        if (dead.Id.IsAlias)
            return;
        Board.EachDrawnOutOfSight(dead.Id.Slot, a =>
        {
            a.Dead = true;
            a.Where?.Clear();
            a.Confidence = 0f;
        });
    }

    // The buildings the bot's feed named destroyed, the latest eight: a thing id and the tick.
    private readonly (int Thing, Tick When)[] _buildingsFed = new (int, Tick)[8];
    private int _buildingsFedNext;

    /// <summary>The buildings' lines the bot's kill feed showed, all told: a live counter.</summary>
    public int BuildingsFedCount { get; private set; }

    /// <summary>The buildings the bot's kill feed named destroyed (<see cref="AiEventKind.BuildingDestroyed"/>), the latest eight, by thing id and tick.</summary>
    public ReadOnlySpan<(int Thing, Tick When)> BuildingsFed => _buildingsFed;

    /// <summary>The disguises the bot was told it watched go on (<see cref="AiEventKind.SeenDisguising"/>): a live counter.</summary>
    public int SeenDisguisings { get; private set; }

    /// <summary>When the bot's own team last changed (B.9): its role and goal end there.</summary>
    public Tick OwnSwap { get; private set; }

    /// <summary>How long after the bot's own team change a drawing that changes in sight is the change of team, not a disguise put on.</summary>
    public const float SwapSettleSeconds = 1f;

    /// <summary>
    /// The bot itself was moved (B.9: roster balancing, a vote's scramble): its beliefs
    /// reset for the new friend list (every ammo estimate, every belief of where someone
    /// is, the sounds to look into); who it knows, their habits and its grudges stay.
    /// </summary>
    private void Swapped(int team, Tick tick)
    {
        bool had = TeamRule.IsGameTeam(Team);
        Team = team;
        if (!had)
            return;
        OwnSwap = tick;
        Board.ForgetLife();
        for (int s = 0; s < Board.Slots; s++)
            Board.Real(s).Where?.Clear();
    }

    /// <summary>
    /// Someone changed team (B.9's table): turned friend, what was tracked of them as an
    /// enemy goes (ammo, belief), habits and a dormant grudge stay; turned enemy, they are a
    /// target only after a recognition, their last seen place kept as it was.
    /// </summary>
    private void Reclassified(KnownActor a, int team, Tick tick)
    {
        bool wasFriend = IsFriend(a);
        a.Team = team;
        bool friend = IsFriend(a);
        // A team change (an autobalance, a swap) is a new standing: a mark from the old one never names a real teammate a Spy.
        if (friend != wasFriend)
            a.UnmaskedAt = default;
        if (friend && !wasFriend)
        {
            a.Ammo.Reset();
            a.Where?.Clear();
        }
        else if (wasFriend && !friend)
        {
            a.FoeSince = tick;
        }
    }

    /// <summary>
    /// A teammate's callout (B.4, B.9): taken only while its speaker is a friend, and
    /// dropped when it is about someone who has since become one. An enemy's place is
    /// somewhere to look, heard rather than seen; the rest are kept for the team's roles.
    /// </summary>
    private void Callout(in AiEvent e)
    {
        if (Board.Of(e.Other, make: false) is not { } speaker || !IsFriend(speaker))
        {
            CalloutsDropped++;
            return;
        }

        int subject = e.Code2 - 1;
        KnownActor? about = (uint)subject < (uint)Board.Slots && Board.Real(subject).Known ? Board.Real(subject) : null;
        if (about is not null && IsFriend(about))
        {
            CalloutsDropped++;
            return;
        }

        CalloutsHeard++;
        var heard = new HeardCallout(e.CalloutKind, e.Position, e.CalloutCount, e.Tick, e.Other);
        switch (heard.Kind)
        {
            case CalloutKind.Enemy:
                LastEnemyCall = heard;
                if (about is { InSight: false, Dead: false })
                {
                    about.EverHeard = true;
                    about.LastHeardPos = e.Position;
                    about.LastHeardTick = e.Tick;
                    about.Confidence = Math.Max(about.Confidence, e.Amount);
                    about.LastKnownCell = CellAt(e.Position);
                    Belief(about, about.LastKnownCell)?.Heard(about.LastKnownCell, CalloutSpread);
                }

                Board.Investigate(new Investigation(e.Position, e.Amount, e.Tick, SoundKind.Unknown, ActorId.None), e.Tick, Dt);
                break;
            case CalloutKind.Rally:
                LastRally = heard;
                break;
            case CalloutKind.Push:
                LastPush = heard;
                break;
            case CalloutKind.GoingAround:
                LastGoingAround = heard;
                break;
            case CalloutKind.Help:
                LastHelpCall = heard;
                break;
            case CalloutKind.Hazard:
                LastHazardCall = heard;
                break;
        }
    }

    /// <summary>How wide a called place is: a room's worth, not a point.</summary>
    public const float CalloutSpread = 256f;

    /// <summary>
    /// The kill feed as a team reads it (B.5): a teammate dying in sight to an enemy in
    /// sight is a chance to trade; an enemy dying to the bot or a teammate is the team's progress.
    /// </summary>
    private void TeamKillFeed(KnownActor dead, ActorId killer, Tick tick)
    {
        if (!TeamRule.IsGameTeam(Team))
            return;
        KnownActor? by = killer == Bot ? null : Board.Of(killer, make: false);
        if (!Foe(dead) && SawDie(dead, tick) && by is { InSight: true } && Foe(by))
            TradeChance = (by.Id, tick);
        if (Foe(dead) && (killer == Bot || by is not null && !Foe(by)))
            LastTeamKill = tick;
    }

    /// <summary>A body leaves sight as it falls: a teammate seen this lately before the kill feed was seen to die.</summary>
    public const float DeathSightSeconds = 0.5f;

    /// <summary>
    /// Whether the bot saw <paramref name="dead"/> die: in sight, or lost from sight within
    /// <see cref="DeathSightSeconds"/> of the kill feed. The game drops a body from sight the
    /// tick it dies, the same tick as or before the kill feed arrives (ss_ai_tdm's trade scene).
    /// </summary>
    private bool SawDie(KnownActor dead, Tick tick)
        => dead.InSight || (dead.EverSeen && (tick - dead.LastSeenTick) * World.TickSeconds <= DeathSightSeconds);

    /// <summary>The bot's own rally or push call: it hears its own words as its teammates will.</summary>
    public void Said(CalloutKind kind, AiVector place, Tick tick)
    {
        var said = new HeardCallout(kind, place, 0, tick, Bot);
        if (kind == CalloutKind.Rally)
            LastRally = said;
        else if (kind == CalloutKind.Push)
            LastPush = said;
    }

    /// <summary>
    /// Someone went to watch: forgotten like a dead player and more, position, belief,
    /// sounds to look into and scoreboard row, and what it was doing with them; a
    /// grudge goes dormant. Coming back they are new, the grudge awake (§4.1, ruling
    /// 2026-11-02: "bots should ignore spectators as well").
    /// </summary>
    private void Spectating(ActorId actor, bool watching)
    {
        if (Board.Of(actor, make: true) is not { } a)
            return;
        if (watching)
        {
            a.GoneToWatch();
            Board.ForgetSource(actor);
            TrackOf(actor) = default;
        }
        else
        {
            a.BackFromWatching();
        }
    }

    private void Gained(in AiEvent e)
    {
        if (Board.Of(e.Other, make: true) is not { } a)
            return;
        // Out of sight longer than the forget, a mark is gone: the disguise is a stranger again (KnownActor.UnmaskForgetSeconds).
        if (a.UnmaskedAt.Value > 0 && !a.InSight && (e.Tick - a.LastSeenTick) * Dt >= KnownActor.UnmaskForgetSeconds)
            a.UnmaskedAt = default;
        a.InSight = true;
        a.Dead = false;
        Seen(a, e.Position, e.Velocity, e.Tick);
        ref Track t = ref TrackOf(a.Id);
        t.ContactFrom = Self.DistanceTo(e.Position);
        t.ContactTick = e.Tick;
        t.ContactJudged = false;
        Board.Resolve(e.Position, 0f, a.Id);
    }

    private void Lost(in AiEvent e)
    {
        if (Board.Of(e.Other, make: false) is not { } a)
            return;
        a.InSight = false;
        a.LastSeenPos = e.Position;
        a.LastSeenVel = e.Velocity;
        a.LastSeenTick = e.Tick;
        a.LastKnownCell = CellAt(e.Position);
        if (!Foe(a))
            return;
        Belief(a, a.LastKnownCell)?.LostAt(a.LastKnownCell, e.Velocity);
        ref Track t = ref TrackOf(a.Id);
        OpponentHabits h = HabitsOf(a.Id);
        h.LostSight(t.Hurt && (e.Tick - t.HurtTick) * Dt <= HurtRetreatSeconds);
        if (a.Ammo.ReloadInProgress && !t.ReloadJudged)
        {
            h.WhileReloading(ReloadBehaviour.Retreated);
            t.ReloadJudged = true;
        }
    }

    private void Seen(KnownActor a, AiVector pos, AiVector vel, Tick tick)
    {
        a.EverSeen = true;
        a.LastSeenPos = pos;
        a.LastSeenVel = vel;
        a.LastSeenTick = tick;
        a.Confidence = 1f;
        CellId cell = CellAt(pos);
        if (!Foe(a))
        {
            a.LastKnownCell = cell;
            return;
        }

        ref Track t = ref TrackOf(a.Id);
        if (cell != a.LastKnownCell)
        {
            if (cell.IsValid)
                HabitsOf(a.Id).Visit(cell);
            t.CellSince = tick;
            t.Camped = false;
        }
        else if (cell.IsValid && !t.Camped && (tick - t.CellSince) * Dt >= CampSeconds)
        {
            HabitsOf(a.Id).Camped(cell);
            t.Camped = true;
        }

        a.LastKnownCell = cell;

        // A pickup it stood on is one of its favourites (once per visit).
        for (int i = 0; i < World.Map.Items.Length; i++)
        {
            if (World.Map.Items[i].Position.DistanceTo(pos) <= 48f)
            {
                if (t.AtItem != i + 1)
                    HabitsOf(a.Id).PickedUp(i);
                t.AtItem = i + 1;
                return;
            }
        }

        t.AtItem = 0;
    }

    /// <summary>A healed enemy's believed health rises at a heal beam's base rate (CWeaponMedigun's 24 a second, tf_weapon_medigun.cpp).</summary>
    public const float HealBeamPerSecond = 24f;

    /// <summary>An enemy unhurt by the bot and unseen this long is believed full again: he has had the time to find health.</summary>
    public const float HealthRecoverSeconds = 10f;

    /// <summary>An enemy seen this near a health pack's or a charger's spawn may have taken it.</summary>
    public const float PackReach = 64f;

    private int MaxHealthOf(KnownActor a) => World.Map.Bodies.Of(a.ClassBelieved).MaxHealth;

    /// <summary>
    /// The bot's hit showed <paramref name="amount"/> off <paramref name="a"/>: from his class's spawn health when the bot
    /// believed him full. A number that would take him to nothing while he lives says he was healed meanwhile: his full health
    /// less it.
    /// </summary>
    private void Lowered(KnownActor a, int amount, Tick tick)
    {
        int max = MaxHealthOf(a);
        int from = a.HurtByBotTick.Value > 0 ? a.HealthEstimate : max;
        int left = from - amount;
        a.HealthEstimate = left > 0 ? left : Math.Max(1, max - amount);
        a.HurtByBotTick = tick;
    }

    /// <summary>
    /// What raises the health the bot believes of an enemy it hurt, each step (<paramref name="seconds"/> long): his class's
    /// regeneration (a Medic's, doubled from 5 to 10 s after the bot's last hit, tf_player.cpp:1800-1812), a heal beam seen on
    /// him (<see cref="HealBeamPerSecond"/>), and a while unhurt and unseen (<see cref="HealthRecoverSeconds"/>): full again.
    /// </summary>
    private void Recover(KnownActor a, Tick now, float seconds)
    {
        if (a.HurtByBotTick.Value == 0 || a.Dead)
            return;
        int max = MaxHealthOf(a);
        float sinceHurt = (now - a.HurtByBotTick) * Dt;
        float unseen = a.InSight ? 0f : (now - a.LastSeenTick) * Dt;
        if (sinceHurt >= HealthRecoverSeconds && unseen >= HealthRecoverSeconds)
        {
            (a.HealthEstimate, a.HurtByBotTick, a.HealthCarry) = (max, default, 0f);
            return;
        }

        float gain = World.Map.Bodies.Of(a.ClassBelieved).RegenPerSecond * Math.Clamp(1f + (sinceHurt - 5f) / 5f, 1f, 2f) * seconds;
        if (a.HealedSeenTick == now)
            gain += HealBeamPerSecond * seconds;
        float total = a.HealthCarry + gain;
        int whole = (int)total;
        a.HealthCarry = total - whole;
        a.HealthEstimate = Math.Min(max, a.HealthEstimate + whole);
    }

    /// <summary>An enemy in sight at a health pack's or a charger's spawn may have taken it: a large pack or a charger fills him, a small one a fifth, a medium half (TF2's 20.5 %, 50 %, 100 %; HL2MP's kit 25).</summary>
    private void SeenAtHealth(KnownActor a, AiVector at)
    {
        if (a.HurtByBotTick.Value == 0)
            return;
        int max = MaxHealthOf(a);
        foreach (ItemSpawn i in World.Map.Items)
        {
            if (i.Position.DistanceTo(at) > PackReach)
                continue;
            int gain = i.Kind switch
            {
                ItemKind.HealthLarge or ItemKind.Charger => max,
                ItemKind.HealthMedium => max / 2,
                ItemKind.HealthSmall => (int)(max * 0.205f),
                ItemKind.Health => 25,
                _ => 0,
            };
            a.HealthEstimate = Math.Min(max, a.HealthEstimate + gain);
        }
    }

    /// <summary>The bot's own hit landed on <paramref name="victim"/>, an enemy: one more engagement, and its track hurt.</summary>
    private void Engaged(KnownActor victim, Tick tick)
    {
        victim.TimesEngaged++;
        TrackOf(victim.Id).HurtTick = tick;
        TrackOf(victim.Id).Hurt = true;
        if (victim.EverSeen)
            HabitsOf(victim.Id).Engaged(Self.DistanceTo(victim.LastSeenPos));
    }

    /// <summary>
    /// What the bot's client showed of its own hit (<see cref="AiEventKind.HitSeen"/>, lane r3hit). On a body it was shown:
    /// a teammate's set alight with friendly fire off is a Spy's (no teammate's body burns; no blood shows on a disguise, stock); an
    /// enemy's is an engagement, and its number comes off the health the bot believes he has, the only way it learns that
    /// health (a client shows an enemy's only to his healer and under the crosshair). An enemy out of sight is placed where
    /// it showed, sure (<see cref="PlacedByHit"/>). A hit on nobody seen is somewhere to look and to fire again
    /// (<see cref="LastBlindHit"/>); a building's is kept for the step (<see cref="ThingHits"/>).
    /// </summary>
    private void HitSeen(in AiEvent e)
    {
        HitCues cues = e.Cues;
        bool placed = (cues & HitCues.Placed) != 0;
        if ((cues & HitCues.Building) != 0)
        {
            if (placed)
                _thingHits.Add(new ThingHit(e.Code2, (int)e.Velocity.X, (int)e.Velocity.Y, (int)e.Velocity.Z, e.Position, e.Tick));
            return;
        }

        if (!e.Other.IsValid)
        {
            if (placed)
            {
                LastBlindHit = (e.Position, e.Tick);
                BlindHitsPlaced++;
                _blindHits[_blindHitNext] = LastBlindHit;
                _blindHitNext = (_blindHitNext + 1) % _blindHits.Length;
                // Someone took it there: a place to look into, as a cry of pain heard there is.
                Board.Investigate(new Investigation(e.Position, 1f, e.Tick, SoundKind.Pain, ActorId.None), e.Tick, Dt);
            }

            return;
        }

        if (Board.Of(e.Other, make: true) is not { } victim)
            return;
        if (!Foe(victim))
        {
            if ((cues & HitCues.Burned) != 0 && !FriendlyFireOn)
                victim.UnmaskedAt = e.Tick;
            return;
        }

        // The number, or HL2MP's known damage on a body the bot saw it mark.
        if ((cues & HitCues.Number) != 0 || ((cues & HitCues.Bled) != 0 && e.Amount > 0f))
            Lowered(victim, (int)e.Amount, e.Tick);
        Engaged(victim, e.Tick);
        if (placed && !victim.InSight)
            PlacedByHit(victim, e.Position, e.Tick);
    }

    /// <summary>
    /// An enemy out of sight placed by the bot's own hit: there now, his belief narrowed round it. The step's decay makes him
    /// sure again: his last perception is the hit (<see cref="KnownActor.LastPerceivedTick"/>).
    /// </summary>
    private void PlacedByHit(KnownActor a, AiVector at, Tick tick)
    {
        // The hit hurt him, so he lives: whatever the bot last knew (a kill feed's line follows a killing hit and says so again).
        a.Dead = false;
        BodiesPlacedByHit++;
        a.LastHitPos = at;
        a.LastHitTick = tick;
        a.LastKnownCell = CellAt(at);
        Belief(a, a.LastKnownCell)?.Heard(a.LastKnownCell, HitPlaceWidth);
    }

    private void Heard(in AiEvent e)
    {
        var kind = (SoundKind)e.Code;
        KnownActor? a = Board.Of(e.Other, make: e.Other.IsValid);
        if (a is not null)
        {
            a.EverHeard = true;
            a.LastHeardPos = e.Position;
            a.LastHeardTick = e.Tick;
            a.LastHeardKind = kind;
            if (!a.InSight)
            {
                a.Confidence = Math.Max(a.Confidence, 0.5f + 0.5f * e.Amount);
                a.LastKnownCell = CellAt(e.Position);
                // Heard: an enemy's mass collapses round the heard place, its error's width (§5.3.1).
                if (Foe(a))
                    Belief(a, a.LastKnownCell)?.Heard(a.LastKnownCell, MathF.Max(64f, Self.DistanceTo(e.Position) * 0.15f));
            }

            if (e.Code2 >= 0 && Foe(a))
            {
                switch (kind)
                {
                    case SoundKind.Gunfire:
                        Fired(a, e.Code2, 1, e.Tick);
                        break;
                    case SoundKind.Reload:
                        // A shell-by-shell weapon plays its reload sound once a shell.
                        bool shells = Facts(e.Code2, out WeaponFacts f) && f.ShellByShell;
                        Reload(a, e.Code2, shells ? ReloadPhase.Loop : ReloadPhase.Start, 1, e.Tick);
                        break;
                    case SoundKind.DryFire:
                        if (Facts(e.Code2, out WeaponFacts d))
                            a.Ammo.DryFire(d, e.Tick);
                        break;
                }
            }
        }

        // A teammate's own noise (steps, a reload, a pickup) is recognised for what it is;
        // its fight's (gunfire, a blast, pain) is still somewhere worth going.
        bool friendsNoise = a is not null && !Foe(a) && kind is SoundKind.Footstep or SoundKind.Reload or SoundKind.Pickup or SoundKind.DryFire or SoundKind.Door;

        // Unexplained: a sound whose source the bot does not see.
        if (!friendsNoise && (a is null || !a.InSight))
            Board.Investigate(new Investigation(e.Position, e.Amount, e.Tick, kind, e.Other), e.Tick, Dt);
    }

    /// <summary>
    /// A perceived shot: one heard and one seen at the same tick are the same
    /// shot, so a tick counts the most rounds either sense reported.
    /// </summary>
    private void Fired(KnownActor a, int weapon, int rounds, Tick tick)
    {
        if (!Foe(a))
        {
            if (weapon >= 0)
                a.WeaponSeen = weapon;
            return;
        }

        ref Track t = ref TrackOf(a.Id);
        int counted = t.ShotTick == tick ? t.ShotRounds : 0;
        int add = rounds - counted;
        if (add <= 0)
            return;
        t.ShotTick = tick;
        t.ShotRounds = rounds;
        if (weapon >= 0)
            a.WeaponSeen = weapon;
        if (Facts(weapon, out WeaponFacts f))
            a.Ammo.Shot(f, add, tick);
    }

    private void Reload(KnownActor a, int weapon, ReloadPhase phase, int rounds, Tick tick)
    {
        if (!Foe(a) || !Facts(weapon, out WeaponFacts f))
            return;
        ref Track t = ref TrackOf(a.Id);
        switch (phase)
        {
            case ReloadPhase.Start:
                if (a.Ammo.ReloadInProgress && a.Ammo.Weapon == weapon)
                    return;
                a.Ammo.ReloadStarted(f, tick, Dt);
                HabitsOf(a.Id).Reloaded(a.Ammo.LastReloadSpent);
                t.ReloadFrom = Self.DistanceTo(a.LastSeenPos);
                t.ReloadJudged = false;
                break;
            case ReloadPhase.Loop:
                bool started = a.Ammo.ReloadInProgress;
                a.Ammo.Shell(f, Math.Max(1, rounds), tick, Dt);
                if (!started)
                {
                    HabitsOf(a.Id).Reloaded(a.Ammo.LastReloadSpent);
                    t.ReloadFrom = Self.DistanceTo(a.LastSeenPos);
                    t.ReloadJudged = false;
                }

                break;
            default:
                if (a.Ammo.Weapon != weapon)
                    a.Ammo.SeeWeapon(f, tick);
                if (a.InSight && !t.ReloadJudged)
                {
                    float now = Self.DistanceTo(a.LastSeenPos);
                    HabitsOf(a.Id).WhileReloading(now < t.ReloadFrom - 32f ? ReloadBehaviour.Closed : ReloadBehaviour.Held);
                    t.ReloadJudged = true;
                }

                a.Ammo.ReloadFinished(tick);
                break;
        }
    }

    /// <summary>The tick's view: the bot's own state, and each sighted actor's place and weapon.</summary>
    public void Observe(PerceivedView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        Self = view.Self.Origin;
        Alive = view.Self.Alive;
        if (view.Self.Team != Team)
            Swapped(view.Self.Team, view.Tick);
        foreach (ref readonly ActorFacts f in view.Sighted)
        {
            if (Board.Of(f.Id, make: true) is not { } a)
                continue;
            if (a.Team != f.Team)
                Reclassified(a, f.Team, view.Tick);
            a.InSight = true;
            a.Dead = false;
            a.ClassSeen = f.Class;
            // A body drawn as a teammate under the bot's own name is a Spy, certain (the Spy research's first cue; plan
            // :636-656): a player who sees his own name over another's head knows.
            if (a.Id.IsAlias && a.Id.Slot == Bot.Slot && a.UnmaskedAt.Value == 0 && !Foe(a))
                a.UnmaskedAt = view.Tick;
            Seen(a, f.Origin, f.Velocity, view.Tick);
            if (f.WeaponSeen != a.WeaponSeen && f.WeaponSeen >= 0)
            {
                a.WeaponSeen = f.WeaponSeen;
                if (Foe(a) && Facts(f.WeaponSeen, out WeaponFacts w))
                    a.Ammo.SeeWeapon(w, view.Tick);
            }

            if (!Foe(a))
                continue;
            if ((f.Conditions & ActorConditions.Healed) != 0)
                a.HealedSeenTick = view.Tick;
            SeenAtHealth(a, f.Origin);
            ref Track t = ref TrackOf(a.Id);
            if (!t.ContactJudged && (view.Tick - t.ContactTick) * Dt >= ContactSeconds)
            {
                HabitsOf(a.Id).Contact(Self.DistanceTo(f.Origin) < t.ContactFrom - 32f);
                t.ContactJudged = true;
            }
        }
    }

    /// <summary>Time passes to <paramref name="now"/>: reloads end when due, estimates widen, confidence and habits decay.</summary>
    public void Advance(Tick now)
    {
        for (int s = 0; s < Board.Slots; s++)
        {
            KnownActor a = Board.Real(s);
            if (a.Known && a.Ammo.Known && Facts(a.Ammo.Weapon, out WeaponFacts f) && !a.InSight)
                a.Ammo.Advance(f, now, Dt, InHearing(a, now));
            else if (a.Known && a.Ammo.Known && Facts(a.Ammo.Weapon, out WeaponFacts g) && a.Ammo.ReloadInProgress)
                a.Ammo.Advance(g, now, Dt);
        }

        Cost?.Mark(StepPart.Ammo);
        if (_lastAdvance.Value > 0 && now > _lastAdvance)
        {
            float step = (now - _lastAdvance) * Dt;
            int hops = 0;
            for (int s = 0; s < Board.Slots; s++)
            {
                KnownActor a = Board.Real(s);
                if (a.Known && !a.InSight && !a.Dead && a.Where is { Active: true } where)
                    hops += where.Step(step, OpponentSpeed(a), TryHabits(a.Id, out OpponentHabits? h) ? h!.Route : []);
            }

            Cost?.Mark(StepPart.Predict, hops);
        }

        Board.Decay(now, Dt, _params);
        if (_lastAdvance.Value > 0 && now > _lastAdvance)
        {
            float seconds = (now - _lastAdvance) * Dt;
            for (int s = 0; s < Board.Slots; s++)
            {
                KnownActor a = Board.Real(s);
                if (a.Known && TryHabits(a.Id, out OpponentHabits? h))
                    h!.Decay(seconds, _params.HabitHalfLifeSeconds);
                if (a.Known)
                    Recover(a, now, seconds);
            }
        }

        _lastAdvance = now;
        Cost?.Mark(StepPart.Decay);
    }

    /// <summary>How long after hearing an opponent the bot takes its silence as evidence (§5.1).</summary>
    public const float HearingSeconds = 3f;

    /// <summary>Whether the bot would hear the opponent fire now: it heard or saw it within <see cref="HearingSeconds"/>.</summary>
    private bool InHearing(KnownActor a, Tick now) => (now - a.LastPerceivedTick) * Dt <= HearingSeconds;

    private struct Track
    {
        public Tick ShotTick;
        public int ShotRounds;
        public Tick HurtTick;
        public bool Hurt;
        public Tick CellSince;
        public bool Camped;
        public int AtItem;
        public float ContactFrom;
        public Tick ContactTick;
        public bool ContactJudged;
        public float ReloadFrom;
        public bool ReloadJudged;
    }
}
