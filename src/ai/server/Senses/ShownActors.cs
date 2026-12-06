using SourceSharp.Abi;

namespace SourceSharp.Ai.Server.Senses;

/// <summary>
/// Who each bot takes each player it perceives for (plan_bots_teams_tf2 C.3, the Spy's honesty fix): the game's
/// <see cref="IBotGameView.ShownAs"/>, held per pair of bot and player from the sighting that told the bot of them,
/// so every event about that player and every view of them names the same actor until the bot loses sight of them.
/// A disguised Spy is an alias to his enemies; the real player's row in their memory learns nothing of him while he
/// wears it. When what the game draws changes in sight (the disguise drops, or another goes on), the bot loses the
/// one actor and gains the other at that place, as a player sees one body turn into another. Out of sight nothing
/// links them. A game that draws everyone as themselves (HL2MP) changes no event and no view.
/// </summary>
[SideService(Side.Server)]
public sealed class ShownActors(IBotGame game)
{
    private readonly ActorId[] _held = new ActorId[VisionPass.Slots * VisionPass.Slots];

    /// <summary>Lost-and-gained pairs made because what the game drew changed in sight: <c>ai.shown.changes</c>.</summary>
    public int Changes { get; private set; }

    private static int Pair(int botSlot, int slot) => botSlot * VisionPass.Slots + slot;

    // Whether the player last seen living in each slot was a person (a human's actor, ActorDirectory.HumanSerialBit), kept
    // while he is dead or gone: an alias drawn under his name carries his mark, as his own actor does.
    private readonly bool[] _person = new bool[VisionPass.Slots];

    /// <summary>
    /// The actor <paramref name="viewer"/> takes <paramref name="them"/> (actor <paramref name="real"/>) for: the game's
    /// <see cref="IBotGameView.ShownAs"/>, and an alias drawn under a person's name carries the person's mark (review r3-spy
    /// finding 2: the role deal read a human's name as a bot's while a Spy wore it, the serial telling the alias apart).
    /// </summary>
    public ActorId ShownAs(EntityHandle viewer, EntityHandle them, ActorId real)
    {
        ActorId shown = game.View.ShownAs(viewer, them, real);
        return shown == real || (uint)shown.Slot >= VisionPass.Slots || !_person[shown.Slot]
            ? shown
            : shown with { Serial = shown.Serial | ActorDirectory.HumanSerialBit };
    }

    /// <summary>
    /// Whether <paramref name="now"/> is the drawing <paramref name="held"/> was: the same actor, or the same alias but for
    /// the person mark (review r3-spy-2 finding 3: the name's slot changing hands, a human leaving or a quota bot taking his
    /// slot, changes nothing a player sees on the disguise, and the bot keeps the actor it was told).
    /// </summary>
    public static bool SameDrawing(ActorId now, ActorId held)
        => now == held || (now.Serial < 0 && held.Serial < 0 && now.Slot == held.Slot
                           && (now.Serial | ActorDirectory.HumanSerialBit) == (held.Serial | ActorDirectory.HumanSerialBit));

    /// <summary>Notes who is a person from <paramref name="vision"/>'s living actors: before anyone is shown this tick.</summary>
    public void NotePersons(VisionPass vision)
    {
        for (int s = 1; s < VisionPass.Slots; s++)
        {
            if (vision.ActorIn(s) is { IsValid: true } a)
                _person[s] = (a.Serial & ActorDirectory.HumanSerialBit) != 0;
        }
    }

    private readonly Tick[] _bumpAt = new Tick[VisionPass.Slots * VisionPass.Slots];
    private readonly Tick[] _smokeAt = new Tick[VisionPass.Slots * VisionPass.Slots];

    /// <summary>The smoke seen round a disguise: told as SeenDisguising, at most once in this long for one pair.</summary>
    public int Smokes { get; private set; }
    private Tick _lastRefresh;

    /// <summary>A touch is told again at most this often for one pair (half a second).</summary>
    public const int BumpEveryTicks = 33;

    /// <summary>
    /// Two hulls touch: their 48 u boxes meet across (two half widths, with 1 u for a step's rounding) and overlap in height.
    /// A body standing clear of another is no touch (review 2, G6: a 52 u box called a Spy 4 u away bumped).
    /// </summary>
    public const float TouchAcross = 49f, TouchHeight = 72f;

    /// <summary>Disguises seen put on: a held player's drawing turned in sight into another's (<see cref="AiEventKind.SeenDisguising"/>).</summary>
    public int Redresses { get; private set; }

    /// <summary>Disguises held in sight that left the living: told dead under the actor the bot took them for.</summary>
    public int DrawnDeaths { get; private set; }

    /// <summary>Touches told: two bodies a solid pair, in contact.</summary>
    public int Bumps { get; private set; }

    /// <summary>Whether bodies standing at <paramref name="a"/> and <paramref name="b"/> touch (their hulls meet).</summary>
    public static bool Touching(AiVector a, AiVector b)
        => MathF.Abs(a.X - b.X) <= TouchAcross && MathF.Abs(a.Y - b.Y) <= TouchAcross && MathF.Abs(a.Z - b.Z) < TouchHeight;

    /// <summary>The actor bot <paramref name="botSlot"/> was told of for the player in <paramref name="slot"/>, while it holds them in sight; none otherwise.</summary>
    public ActorId HeldFor(int botSlot, int slot)
        => (uint)botSlot < VisionPass.Slots && (uint)slot < VisionPass.Slots ? _held[Pair(botSlot, slot)] : ActorId.None;

    /// <summary>
    /// For each bot, each player it holds in sight whose drawing changed since it was told of them: a
    /// <see cref="AiEventKind.SightLost"/> of the old actor and a <see cref="AiEventKind.SightGained"/> of the new one, into
    /// <paramref name="changes"/>, already as told (not to be passed through <see cref="Told"/>). Runs after the vision and
    /// before its events are told; a pair the vision gained or lost this tick is not among them.
    /// </summary>
    public void Refresh(Tick tick, ReadOnlySpan<SensedBot> bots, VisionPass vision, List<AiEvent> changes)
    {
        // A new level starts its tick count again (AiSenses.OnLevelInitPostEntity): a stamp of the last level's would hold a
        // pair's next touch back for as long as that level ran, and a held actor is the last level's (review 2, G1).
        if (tick < _lastRefresh)
        {
            Array.Clear(_bumpAt);
            Array.Clear(_smokeAt);
            Array.Clear(_held);
            Array.Clear(_person);
        }

        _lastRefresh = tick;
        NotePersons(vision);
        foreach (ref readonly SensedBot b in bots)
        {
            if (vision.SightOf(b.Id.Slot) is not { } sight)
                continue;
            for (int t = 1; t < VisionPass.Slots; t++)
            {
                int pair = Pair(b.Id.Slot, t);
                ActorId held = _held[pair];
                if (held.Serial < 0 && t != b.Id.Slot && vision.ReadOf(t) is null)
                {
                    // A disguise held in sight is among the living no more: the bot watched that body fall (a dead Spy's body
                    // is the Spy's, not his disguise's), and the kill feed names the Spy, not the name he wore. The body under
                    // that name is dead (review r3-spy-2 finding 5: "Bob" lived on where the Spy fell).
                    changes.Add(AiEvent.KillFeed(b.Id, tick, held, ActorId.None));
                    _held[pair] = ActorId.None;
                    DrawnDeaths++;
                    continue;
                }

                if (!held.IsValid || t == b.Id.Slot || !sight.Sees(t) || vision.ReadOf(t) is not { } them)
                    continue;
                if (vision.ReadOf(b.Id.Slot) is { } me && Touching(me.Origin, them.Origin) && tick >= _bumpAt[pair] && game.View.Solid(b.Player, them.Player))
                {
                    changes.Add(AiEvent.Bumped(b.Id, tick, held, them.Origin));
                    _bumpAt[pair] = tick + BumpEveryTicks;
                    Bumps++;
                }

                ActorId real = sight.TargetOf(t), now = ShownAs(b.Player, them.Player, real);
                // The smoke round a body the bot takes for someone it is not (stock's RealizeSpy on TF_COND_DISGUISING in
                // sight, tf_bot_vision.cpp:419-423): seen while the disguise goes on, not only when it is done (review r3-spy
                // point 8). A real enemy dressing is an enemy already; a real teammate's smoke tells nothing.
                if (SameDrawing(now, held) && held != real && tick >= _smokeAt[pair] && game.View.Disguising(b.Player, them.Player))
                {
                    changes.Add(AiEvent.SeenDisguising(b.Id, tick, held, them.Origin));
                    _smokeAt[pair] = tick + BumpEveryTicks;
                    Smokes++;
                }

                if (SameDrawing(now, held))
                    continue;
                changes.Add(AiEvent.SightLost(b.Id, tick, held, them.Origin, them.Velocity));
                changes.Add(AiEvent.SightGained(b.Id, tick, now, them.Origin, them.Velocity, sight.FractionOf(t)));
                // Turned in sight into someone it is not (a disguise put on, or another over the last): the bot watched the
                // smoke, so the new drawing is known for a disguise (round 1's review 2, G7: a re-dress in sight shed the mark).
                if (now != real)
                {
                    changes.Add(AiEvent.SeenDisguising(b.Id, tick, now, them.Origin));
                    Redresses++;
                }

                _held[pair] = now;
                Changes++;
            }
        }
    }

    /// <summary>
    /// <paramref name="e"/> as its bot is told it: an event about a player perceived (a sighting, a shot or a reload seen,
    /// a sound, the bot's own hit) names the actor the bot takes them for. <paramref name="playerOf"/> answers a slot's
    /// player (the bot's own among them), none when gone.
    /// </summary>
    public AiEvent Told(in AiEvent e, Func<int, EntityHandle> playerOf)
    {
        if (e.Kind is not (AiEventKind.SightGained or AiEventKind.SightLost or AiEventKind.SeenFire or AiEventKind.SeenReload
                           or AiEventKind.SoundHeard or AiEventKind.DealtDamage or AiEventKind.HitSeen or AiEventKind.Damaged)
            || !e.Other.IsValid || (uint)e.Bot.Slot >= VisionPass.Slots || (uint)e.Other.Slot >= VisionPass.Slots)
            return e;
        int pair = Pair(e.Bot.Slot, e.Other.Slot);
        ActorId held = _held[pair];
        switch (e.Kind)
        {
            case AiEventKind.SightGained:
                _held[pair] = Live(e, playerOf);
                return e with { Other = _held[pair] };
            case AiEventKind.SightLost:
                _held[pair] = ActorId.None;
                return held.IsValid ? e with { Other = held } : e;
            default:
                return e with { Other = held.IsValid ? held : Live(e, playerOf) };
        }
    }

    private ActorId Live(in AiEvent e, Func<int, EntityHandle> playerOf)
    {
        EntityHandle viewer = playerOf(e.Bot.Slot), them = playerOf(e.Other.Slot);
        return viewer == EntityHandle.None || them == EntityHandle.None ? e.Other : ShownAs(viewer, them, e.Other);
    }

    /// <summary>A bot left: what it held goes.</summary>
    public void Forget(int botSlot)
    {
        if ((uint)botSlot < VisionPass.Slots)
            Array.Clear(_held, Pair(botSlot, 0), VisionPass.Slots);
    }
}
