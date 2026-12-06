namespace SourceSharp.Ai;

/// <summary>How a bot remembers (plan_hl2mp_ai §5.1, §10): how fast confidence fades, how fast habits are forgotten.</summary>
public readonly record struct MemoryParams(float MemoryHalfLifeSeconds, float HabitHalfLifeSeconds)
{
    /// <summary>From skills: Alertness lengthens the memory (2 s at 0 to 12 s at 10); habits halve every two minutes.</summary>
    public static MemoryParams For(SkillProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        int i = profile.IndexOf("alertness");
        int alertness = i < 0 ? 0 : Math.Clamp(profile.Levels[i], 0, StandardSkills.Cap);
        return new MemoryParams(2f + alertness, HabitHalfLife);
    }

    public const float HabitHalfLife = 120f;
}

/// <summary>
/// One opponent as the bot remembers it (§5.1): where it was last seen and
/// heard and when, how sure the bot still is (decaying), its health as the bot
/// has seen it dealt, the weapon seen in its hands, the scoreboard's rank, and
/// the threat it posed.
/// </summary>
public sealed class KnownActor
{
    public ActorId Id { get; internal set; }

    public bool Known => Id.IsValid && !Spectating;

    /// <summary>Gone to watch (§4.1): nothing is known of it, but a grudge stays against its return.</summary>
    public bool Spectating { get; private set; }

    public AiVector LastSeenPos { get; internal set; }

    public AiVector LastSeenVel { get; internal set; }

    public Tick LastSeenTick { get; internal set; }

    public bool EverSeen { get; internal set; }

    /// <summary>Held in sight now (between SightGained and SightLost).</summary>
    public bool InSight { get; internal set; }

    public AiVector LastHeardPos { get; internal set; }

    public Tick LastHeardTick { get; internal set; }

    public SoundKind LastHeardKind { get; internal set; }

    public bool EverHeard { get; internal set; }

    /// <summary>
    /// Where and when the bot's own hit last showed it out of sight (lane r3hit: its number or its blood over a body the bot
    /// did not hold in sight); tick 0 for never. Fresh evidence, as a heard sound is, and nearer: the number floats over him.
    /// </summary>
    public AiVector LastHitPos { get; internal set; }

    public Tick LastHitTick { get; internal set; }

    /// <summary>How sure the bot is of where it is, 0..1: 1 at a perception, halving every memory half-life.</summary>
    public float Confidence { get; internal set; }

    /// <summary>
    /// Health as far as the bot knows (lane r3hit): its class's spawn health less the numbers its own hits showed, rising on
    /// what the bot sees heal it and back to full after a while unhurt and unseen (<see cref="BotMemory.HealthRecoverSeconds"/>);
    /// a format-12 recording's, the health its hit left.
    /// </summary>
    public int HealthEstimate { get; internal set; } = 100;

    /// <summary>When the bot's own hit last took the believed health down (<see cref="HealthEstimate"/>); tick 0 while it believes it full.</summary>
    public Tick HurtByBotTick { get; internal set; }

    /// <summary>When the bot last saw a heal beam on him (<see cref="ActorConditions.Healed"/>); tick 0 for never.</summary>
    public Tick HealedSeenTick { get; internal set; }

    /// <summary>The part of a point of health his recovery has made and not yet added (a step's regeneration is a fraction of one).</summary>
    internal float HealthCarry { get; set; }

    public int WeaponSeen { get; internal set; } = -1;

    public CellId LastKnownCell { get; internal set; }

    public int TimesEngaged { get; internal set; }

    public float DamageTakenFrom { get; internal set; }

    public int Frags { get; internal set; }

    public int Deaths { get; internal set; }

    /// <summary>Its scoreboard rank, 1 the leader; 0 before the bot's HUD showed it.</summary>
    public int Rank { get; internal set; }

    /// <summary>The team and class its scoreboard row shows (plan_bots_teams_tf2 C.2): 0 when the board shows none.</summary>
    public int BoardTeam { get; internal set; }

    public int BoardClass { get; internal set; }

    /// <summary>The class the bot's client last drew it as (<see cref="ActorFacts.Class"/>: a disguise's, when it wore one); 0 before it was seen, and for a game without classes.</summary>
    public int ClassSeen { get; internal set; }

    /// <summary>The class the bot takes it for: as last drawn, else as its scoreboard row shows; 0 unknown.</summary>
    public int ClassBelieved => ClassSeen != 0 ? ClassSeen : BoardClass;

    public bool Dead { get; internal set; }

    /// <summary>The kill feed's tick of its last death (default: none heard), stamped at every death, the board's flag set or not.</summary>
    public Tick DiedTick { get; internal set; }

    /// <summary>
    /// The team it was last shown on (plan_bots_teams_tf2 B.3): its rendered team when
    /// sighted, the <c>player_team</c> event and the scoreboard's column otherwise; 0 none.
    /// Friend or foe is read from this each decide (<see cref="TeamRule.Friends"/>), never kept.
    /// </summary>
    public int Team { get; internal set; }

    /// <summary>When it last turned from a teammate into an enemy (B.9): it is a target once the bot has had time to recognise it so.</summary>
    public Tick FoeSince { get; internal set; }

    public AmmoEstimate Ammo { get; } = new();

    private float _grudge;
    private Tick _grudgeTick;

    /// <summary>How long a grudge takes to fade by half (§5.5).</summary>
    public const float GrudgeHalfLifeSeconds = 180f;

    /// <summary>The grudge a bot holds against it now: one for each time it killed the bot, fading. In memory only, as all of this is.</summary>
    public float GrudgeAt(Tick now, float tickSeconds)
        => _grudge <= 0f ? 0f : _grudge * MathF.Pow(0.5f, Math.Max(0, now - _grudgeTick) * tickSeconds / GrudgeHalfLifeSeconds);

    internal void AddGrudge(Tick now, float tickSeconds, float amount)
    {
        _grudge = GrudgeAt(now, tickSeconds) + amount;
        _grudgeTick = now;
    }

    /// <summary>Evened up: the bot killed it back, which halves the grudge.</summary>
    internal void Avenged(Tick now, float tickSeconds)
    {
        _grudge = GrudgeAt(now, tickSeconds) * 0.5f;
        _grudgeTick = now;
    }

    /// <summary>
    /// The bot's HUD marks it as the bot's nemesis (<see cref="AiEventKind.Nemesis"/>: TF2's domination,
    /// plan_bots_teams_tf2_part_g G.2.5): while it does, the bot's grudge against it weighs more (<see cref="TargetScore.Grudge"/>).
    /// </summary>
    public bool Nemesis { get; internal set; }

    /// <summary>
    /// When a cue last showed the bot that this one, drawn as a teammate, is not (a bump, a hit with friendly fire off: stock's
    /// <c>RealizeSpy</c>); tick 0 for never. Its row is a disguise's alias, so the mark dies with the disguise and the life.
    /// </summary>
    public Tick UnmaskedAt { get; internal set; }

    /// <summary>
    /// How long an unmasked Spy out of sight is still known for one: 5 s, the lane's rule (stock's bot outside MvM keeps a
    /// realised Spy until he dies, cloaks fully or changes disguise out of sight, tf_bot_vision.cpp:39-58). Seen again in the
    /// same dress after longer, he is a stranger to the bot, as the same name and class are to a player; the mark is gone.
    /// </summary>
    public const float UnmaskForgetSeconds = 5f;

    /// <summary>Whether a cue unmasked it and the bot still holds it in sight, or lost it under <see cref="UnmaskForgetSeconds"/> ago.</summary>
    public bool Unmasked(Tick now, float tickSeconds)
        => UnmaskedAt.Value > 0 && (InSight || (now - LastSeenTick) * tickSeconds < UnmaskForgetSeconds);

    /// <summary>It lies downed and can be revived (<see cref="AiEventKind.HeroDowned"/>): no threat until it gets up, dies or respawns.</summary>
    public bool Downed { get; internal set; }

    /// <summary>
    /// Where it is now while unseen (§5.3.1). Null with no nav graph, for a teammate, and until an
    /// enemy has a place on the graph to be believed at: the memory makes it then, not before.
    /// </summary>
    public PositionPredictor? Where { get; internal set; }

    /// <summary>
    /// Where the bot believes it is while unseen (§5.3.1): the likeliest cell of its belief over
    /// <paramref name="graph"/> (the one <see cref="Where"/> spreads on), else where it was last
    /// seen or heard, whichever is the later.
    /// </summary>
    public AiVector BelievedAt(NavGraph? graph)
    {
        if (Where is { Active: true } w && graph is not null && w.ArgMax.IsValid)
            return graph.Cell(w.ArgMax).Centre;
        if (LastHitTick > LastSeenTick && LastHitTick >= LastHeardTick)
            return LastHitPos;
        return LastHeardTick > LastSeenTick ? LastHeardPos : LastSeenPos;
    }

    /// <summary>The last perception of any kind.</summary>
    public Tick LastPerceivedTick
    {
        get
        {
            Tick last = LastSeenTick > LastHeardTick ? LastSeenTick : LastHeardTick;
            return LastHitTick > last ? LastHitTick : last;
        }
    }

    /// <summary>It went to watch: everything goes as for a stranger, but who it is and any grudge.</summary>
    internal void GoneToWatch()
    {
        (ActorId id, float grudge, Tick grudgeTick) = (Id, _grudge, _grudgeTick);
        Clear();
        (Id, _grudge, _grudgeTick) = (id, grudge, grudgeTick);
        Spectating = true;
    }

    /// <summary>Back in the game: a new player to the bot, whose grudge is awake again.</summary>
    internal void BackFromWatching() => Spectating = false;

    internal void Clear()
    {
        Id = ActorId.None;
        Spectating = false;
        LastSeenPos = LastSeenVel = LastHeardPos = LastHitPos = default;
        LastSeenTick = LastHeardTick = LastHitTick = HurtByBotTick = HealedSeenTick = default;
        HealthCarry = 0f;
        EverSeen = EverHeard = InSight = Dead = Nemesis = Downed = false;
        UnmaskedAt = default;
        _grudge = 0f;
        LastHeardKind = SoundKind.Unknown;
        Confidence = 0f;
        HealthEstimate = 100;
        WeaponSeen = -1;
        ClassSeen = 0;
        LastKnownCell = CellId.None;
        TimesEngaged = 0;
        DamageTakenFrom = 0f;
        Frags = Deaths = Rank = Team = BoardTeam = BoardClass = 0;
        FoeSince = default;
        Ammo.Reset();
        Where?.Clear();
    }
}

/// <summary>Something heard and not explained by a sighted actor (§5.1): ranked by loudness and recency.</summary>
public readonly record struct Investigation(AiVector Position, float Loudness, Tick Tick, SoundKind Kind, ActorId Source);

/// <summary>What the bot believes of one static item spawn (§5.1).</summary>
public struct ItemBelief
{
    /// <summary>Seen there (true), seen gone (false), or never looked at (null).</summary>
    public bool? Present;

    public Tick SeenTick;

    /// <summary>When the bot expects it back, after seeing it gone.</summary>
    public Tick ExpectedBack;

    /// <summary>The respawn interval: the game's rule, refined by reappearances seen.</summary>
    public float RespawnSeconds;
}

/// <summary>
/// One bot's memory (§5.1): known actors by slot (with their ammo
/// estimates), the investigations, the items, and the bot's own state.
/// Fixed size: everything is allocated when the bot is made. Habits live in
/// <see cref="OpponentHabits"/>, which outlive a life and a level (§5.2).
/// </summary>
public sealed class Blackboard
{
    /// <summary>The investigations kept (§5.1: 8).</summary>
    public const int InvestigationCapacity = 8;

    private readonly KnownActor[] _actors;

    // An alias's rows (ActorId.Alias: a disguised Spy as his enemies see him), apart from the real players': what a bot
    // learns of a disguise never lands on the real player's row, nor the real player's on the disguise's (the Spy's honesty
    // fix, plan_bots_teams_tf2 C.3). A pool, one row an alias, used from the front: two Spies who borrow one name are two
    // bodies in sight and get a row each (round 1's review 2, G7: one row a slot was made again each time the other was named).
    private readonly KnownActor[] _aliases;
    private int _aliasesUsed;
    private readonly Investigation[] _investigations = new Investigation[InvestigationCapacity];
    private ItemBelief[] _items = [];

    public Blackboard(int slots)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slots);
        _actors = new KnownActor[slots];
        _aliases = new KnownActor[slots];
        for (int i = 0; i < slots; i++)
        {
            _actors[i] = new KnownActor();
            _aliases[i] = new KnownActor();
        }
    }

    public int Slots => _actors.Length;

    /// <summary>The slot of the bot whose board this is (-1 for none): a body drawn under its own name is never that name's row.</summary>
    internal int OwnSlot { get; init; } = -1;

    /// <summary>
    /// The row of the name in <paramref name="slot"/> as the bot knows it: the body last perceived under that name. That is
    /// the real player's row, unless a body drawn under his name (a disguise, an alias) was seen or heard after him; then it
    /// is that body's, so a sighted disguise's actor is the row of the name it shows, as a real teammate's is (the round 1
    /// hand-back's open leak: <c>f.Id != Actor(f.Id.Slot).Id</c> told an alias apart). Both in sight at once, the real one:
    /// two bodies under one name is a thing a player sees too. A game that draws everyone as themselves has only real rows.
    /// </summary>
    public KnownActor Actor(int slot)
    {
        KnownActor real = _actors[slot];
        // The bot's own name on another body is no teammate of its own (review r3-spy finding 1: the loops that skip the bot
        // by its id counted it twice); BotMemory marks that body unmasked on sight.
        if (_aliasesUsed == 0 || slot == OwnSlot)
            return real;
        // A real player in sight is perceived every tick, so a body under his name in sight with him is never perceived
        // after him: both in sight, the real one.
        KnownActor shown = real;
        for (int i = 0; i < _aliasesUsed; i++)
        {
            KnownActor a = _aliases[i];
            if (a.Id.Slot == slot && a.Known && a.LastPerceivedTick > shown.LastPerceivedTick)
                shown = a;
        }

        return shown;
    }

    /// <summary>The real player's row in <paramref name="slot"/>, whatever was drawn under his name since: the memory's own bookkeeping.</summary>
    internal KnownActor Real(int slot) => _actors[slot];

    /// <summary>
    /// The <paramref name="i"/>th (0 to <see cref="Slots"/> - 1) row of a body drawn under another's name, when a cue unmasked
    /// it and the bot still knows it for one (<see cref="KnownActor.Unmasked"/>); null otherwise. Only an unmasked one: whether
    /// a disguise is in a slot is nothing a brain may ask (round 1's review 2, G8), nor how many it has met (review r3-spy
    /// point 8: no count is public).
    /// </summary>
    public KnownActor? UnmaskedDrawn(int i, Tick now, float tickSeconds)
        => (uint)i < (uint)_aliasesUsed && _aliases[i] is { Known: true } a && a.Unmasked(now, tickSeconds) ? a : null;

    /// <summary>The pool index of alias <paramref name="id"/>'s row, -1 for none: the memory's tracking beside it.</summary>
    internal int DrawnIndexOf(ActorId id)
    {
        for (int i = 0; i < _aliasesUsed; i++)
        {
            if (_aliases[i].Id == id)
                return i;
        }

        return -1;
    }

    /// <summary>The actor held for <paramref name="id"/>, made (or replaced, for another life) when <paramref name="make"/>.</summary>
    public KnownActor? Of(ActorId id, bool make)
    {
        if (!id.IsValid || (uint)id.Slot >= (uint)_actors.Length)
            return null;
        if (id.IsAlias)
            return DrawnOf(id, make);
        KnownActor a = _actors[id.Slot];
        if (a.Id == id)
            return a;
        if (!make)
            return null;
        a.Clear();
        a.Id = id;
        return a;
    }

    private KnownActor? DrawnOf(ActorId id, bool make)
    {
        int at = DrawnIndexOf(id);
        if (at >= 0)
            return _aliases[at];
        if (!make)
            return null;
        // A free row, else the one perceived longest ago and out of sight, else the one perceived longest ago.
        if (_aliasesUsed < _aliases.Length)
            at = _aliasesUsed++;
        else
        {
            at = 0;
            for (int i = 1; i < _aliases.Length; i++)
            {
                KnownActor b = _aliases[i], best = _aliases[at];
                if ((best.InSight && !b.InSight) || (best.InSight == b.InSight && b.LastPerceivedTick < best.LastPerceivedTick))
                    at = i;
            }
        }

        KnownActor a = _aliases[at];
        a.Clear();
        a.Id = id;
        Scored(a, _actors[id.Slot]);
        return a;
    }

    /// <summary>
    /// What the scoreboard and the HUD show of the name in <paramref name="slot"/> (its row's team, class, frags, deaths, rank
    /// and the nemesis mark), copied from the real player's row to every body drawn under that name: the name's, which a
    /// disguise shows as a real teammate's row does.
    /// </summary>
    internal void ScoredName(int slot)
    {
        for (int i = 0; i < _aliasesUsed; i++)
        {
            if (_aliases[i].Id.Slot == slot)
                Scored(_aliases[i], _actors[slot]);
        }
    }

    /// <summary>Drops the row of alias <paramref name="id"/>: a disguise known for a Spy's body, which no name's row should answer for.</summary>
    internal void ForgetDrawn(ActorId id)
    {
        int at = DrawnIndexOf(id);
        if (at >= 0)
            _aliases[at].Clear();
    }

    /// <summary>Each body drawn under the name in <paramref name="slot"/> that the bot does not hold in sight now.</summary>
    internal void EachDrawnOutOfSight(int slot, Action<KnownActor> act)
    {
        for (int i = 0; i < _aliasesUsed; i++)
        {
            if (_aliases[i].Id.Slot == slot && _aliases[i].Known && !_aliases[i].InSight)
                act(_aliases[i]);
        }
    }

    private static void Scored(KnownActor to, KnownActor from)
    {
        if (!from.Id.IsValid)
            return;
        (to.Frags, to.Deaths, to.Rank, to.BoardTeam, to.BoardClass, to.Nemesis) = (from.Frags, from.Deaths, from.Rank, from.BoardTeam, from.BoardClass, from.Nemesis);
    }

    public int InvestigationCount { get; private set; }

    public ReadOnlySpan<Investigation> Investigations => _investigations.AsSpan(0, InvestigationCount);

    public ReadOnlySpan<ItemBelief> Items => _items;

    /// <summary>The bot's own last damage direction (from its HUD's indicator).</summary>
    public AiVector LastDamageDir { get; internal set; }

    public Tick LastDamageTick { get; internal set; }

    /// <summary>
    /// When someone else last hurt the bot: a hit whose attacker its HUD names and who is not
    /// itself. Its own blast and the world's hurt (a fall) move <see cref="LastDamageTick"/> only.
    /// </summary>
    public Tick LastAttackTick { get; internal set; }

    private readonly int[] _teamScores = new int[TeamRule.LastGameTeam + 1];

    /// <summary>The score the bot's HUD shows for <paramref name="team"/> (plan_bots_teams_tf2 B.2); 0 for none.</summary>
    public int TeamScore(int team) => (uint)team < (uint)_teamScores.Length ? _teamScores[team] : 0;

    internal void SetTeamScore(int team, int score)
    {
        if ((uint)team < (uint)_teamScores.Length)
            _teamScores[team] = score;
    }

    /// <summary>Whether some team's score is above <paramref name="team"/>'s: it is not leading (B.5's "losing").</summary>
    public bool Behind(int team)
    {
        int mine = TeamScore(team);
        for (int t = TeamRule.FirstGameTeam; t <= TeamRule.LastGameTeam; t++)
        {
            if (t != team && _teamScores[t] > mine)
                return true;
        }

        return false;
    }

    /// <summary>Sizes the items to the map's spawns, each at the game's respawn rule.</summary>
    public void KnowItems(MapKnowledge map)
    {
        ArgumentNullException.ThrowIfNull(map);
        _items = new ItemBelief[map.Items.Length];
        for (int i = 0; i < _items.Length; i++)
            _items[i] = new ItemBelief { RespawnSeconds = map.Items[i].RespawnSeconds };
    }

    /// <summary>The bot looked at an item spawn: present or gone; a gone item is expected back after its interval; one back sooner refines it.</summary>
    public void SeeItem(int index, bool present, Tick tick, float tickSeconds)
    {
        if ((uint)index >= (uint)_items.Length)
            return;
        ref ItemBelief b = ref _items[index];
        if (present && b.Present == false && tick > b.SeenTick)
        {
            // It came back: the interval is at most what this shows, never less than half the rule.
            float back = (tick - b.SeenTick) * tickSeconds;
            if (back < b.RespawnSeconds)
                b.RespawnSeconds = Math.Max(b.RespawnSeconds * 0.5f, back);
        }

        if (!present && b.Present != false)
            b.ExpectedBack = tick + VisionParams.Ticks(b.RespawnSeconds, tickSeconds);
        if (b.Present != present || present)
            b.SeenTick = tick;
        b.Present = present;
    }

    /// <summary>
    /// Adds a heard sound to investigate; the least worth investigating goes
    /// when full (§5.1: loudness × recency).
    /// </summary>
    public void Investigate(in Investigation item, Tick now, float tickSeconds)
    {
        if (InvestigationCount < _investigations.Length)
        {
            _investigations[InvestigationCount++] = item;
            return;
        }

        int worst = 0;
        float worstScore = float.MaxValue;
        for (int i = 0; i < InvestigationCount; i++)
        {
            float s = Worth(_investigations[i], now, tickSeconds);
            if (s < worstScore)
                (worst, worstScore) = (i, s);
        }

        if (Worth(item, now, tickSeconds) > worstScore)
            _investigations[worst] = item;
    }

    /// <summary>Loudness × recency (halving every 5 s).</summary>
    public static float Worth(in Investigation i, Tick now, float tickSeconds)
        => i.Loudness * MathF.Pow(2f, -((now - i.Tick) * tickSeconds) / 5f);

    /// <summary>The investigation most worth going to, if any.</summary>
    public bool TryBestInvestigation(Tick now, float tickSeconds, out Investigation best)
    {
        best = default;
        float top = -1f;
        foreach (Investigation i in Investigations)
        {
            float w = Worth(i, now, tickSeconds);
            if (w > top)
                (top, best) = (w, i);
        }

        return top >= 0f;
    }

    /// <summary>Drops investigations near <paramref name="at"/> (the bot went and looked) or explained by a sighted <paramref name="source"/>.</summary>
    public void Resolve(AiVector at, float radius, ActorId source)
    {
        int n = 0;
        for (int i = 0; i < InvestigationCount; i++)
        {
            Investigation v = _investigations[i];
            bool done = v.Position.DistanceTo(at) <= radius || (source.IsValid && v.Source == source);
            if (!done)
                _investigations[n++] = v;
        }

        InvestigationCount = n;
    }

    /// <summary>Drops every investigation of a sound from <paramref name="source"/>.</summary>
    public void ForgetSource(ActorId source)
    {
        int n = 0;
        for (int i = 0; i < InvestigationCount; i++)
        {
            Investigation v = _investigations[i];
            if (v.Source != source)
                _investigations[n++] = v;
        }

        InvestigationCount = n;
    }

    /// <summary>Confidence fades (§5.1): <c>c ← c · 2^(−Δt / halfLife)</c> since its last perception.</summary>
    public static float Decayed(float confidence, float seconds, float halfLife)
        => halfLife <= 0f ? 0f : confidence * MathF.Pow(2f, -seconds / halfLife);

    /// <summary>Every known actor's confidence at <paramref name="now"/>, from its last perception.</summary>
    public void Decay(Tick now, float tickSeconds, in MemoryParams p)
    {
        Decay(_actors, now, tickSeconds, in p);
        Decay(_aliases, now, tickSeconds, in p);
    }

    private static void Decay(KnownActor[] rows, Tick now, float tickSeconds, in MemoryParams p)
    {
        foreach (KnownActor a in rows)
        {
            if (!a.Known || a.InSight)
                continue;
            // Known only from the scoreboard or the kill feed: no place to be sure of. A hit's place is one (lane r3hit).
            a.Confidence = a.EverSeen || a.EverHeard || a.LastHitTick.Value > 0 ? Decayed(1f, (now - a.LastPerceivedTick) * tickSeconds, p.MemoryHalfLifeSeconds) : 0f;
        }
    }

    /// <summary>The bot died (§5.2, the life tier): its investigations and every ammo estimate go; who it knew stays.</summary>
    public void ForgetLife()
    {
        InvestigationCount = 0;
        foreach (KnownActor a in _actors)
        {
            a.Ammo.Reset();
            a.InSight = false;
        }

        // A disguise seen in a life past is nobody the bot can point to again.
        foreach (KnownActor a in _aliases)
            a.Clear();
        _aliasesUsed = 0;
    }

    /// <summary>A new map (§5.2, the round tier): everything but the habits.</summary>
    public void ForgetMap()
    {
        ForgetLife();
        foreach (KnownActor a in _actors)
            a.Clear();
        _items = [];
        Array.Clear(_teamScores);
    }
}
