using System.Collections.Immutable;
using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.Server.Nav;
using SourceSharp.Ai.Server.Senses;
using SourceSharp.Shared;
using SourceSharp.Tests;
using Xunit;

namespace SourceSharp.Ai.Tests.Senses;

/// <summary>
/// The game's half of a bot's view (plan_bots_teams_tf2 C.3, P6 step 3): what the game's client
/// draws over a sighted player (and an actor it draws nothing of is not in the view), the things
/// that are not players a bot sees through its own eyes, as its client is shown them, and the
/// objectives the HUD shows, the same for every bot.
/// </summary>
public sealed class GameViewTests
{
    private sealed class Hud : IBotHud
    {
        public SelfState Read(EntityHandle bot) => new(default, default, default, 100, 0, 3, 17, 90, SelfFlags.Alive);
    }

    /// <summary>A game view a fact scripts.</summary>
    private sealed class View : IBotGameView
    {
        public Func<EntityHandle, ActorFacts, ActorFacts?> Draw { get; set; } = (_, f) => f;
        public Func<EntityHandle, ThingFacts, ThingFacts?> DrawThing { get; set; } = (_, f) => f;
        public List<ThingRead> All { get; } = new();
        public ObjectiveKnowledge? Objectives { get; set; }
        public bool OwnKillFeed => false;
        public GameHud? GameHudRead { get; set; }

        public SelfState Hud(EntityHandle bot, in SelfState read) => read;

        public GameHud? HudOf(EntityHandle bot) => GameHudRead;

        public bool Render(EntityHandle viewer, EntityHandle them, ref ActorFacts facts)
        {
            if (Draw(viewer, facts) is not { } drawn)
                return false;
            facts = drawn;
            return true;
        }

        public Func<EntityHandle, EntityHandle, ActorId, ActorId> Shown { get; set; } = (_, _, real) => real;

        public ActorId ShownAs(EntityHandle viewer, EntityHandle them, ActorId real) => Shown(viewer, them, real);

        public Func<EntityHandle, EntityHandle, bool> Solids { get; set; } = (_, _) => false;

        public bool Solid(EntityHandle viewer, EntityHandle them) => Solids(viewer, them);

        public Func<EntityHandle, bool> Smoke { get; set; } = _ => false;

        public bool Disguising(EntityHandle viewer, EntityHandle them) => Smoke(them);

        public void Things(List<ThingRead> into)
        {
            into.Clear();
            into.AddRange(All);
        }

        public bool RenderThing(EntityHandle viewer, ref ThingFacts facts)
        {
            if (DrawThing(viewer, facts) is not { } drawn)
                return false;
            facts = drawn;
            return true;
        }

        public bool Frozen(EntityHandle bot) => false;

        public HitFeedback HitShown(EntityHandle attacker, EntityHandle victim, bool critical) => HitFeedback.Shown;
    }

    /// <summary>HL2MP's game with a scripted view.</summary>
    private sealed class Game(IBotGameView view) : IBotGame
    {
        private readonly IBotGame _hl2mp = TestGames.Hl2mp();

        public IDecider Decider(BrainSetup setup) => _hl2mp.Decider(setup);
        public WeaponKnowledge Weapons() => _hl2mp.Weapons();
        public AbilityTable Abilities => default;
        public MapKnowledge Map(string mapName, MapEntities entities, WeaponKnowledge weapons) => _hl2mp.Map(mapName, entities, weapons);
        public KeyValuePair<string, string>[] UserInfo(AiRandom random, int team, int teams) => [];
        public string GrenadeWeapon => "";
        public bool Thrown(in WeaponType weapon) => false;
        public IBotGameView View => view;
    }

    private static readonly VisionParams Eyes = new(6000f, 90f, 0.3f, 0.5f);

    private readonly SenseWorld _w = new();
    private readonly View _view = new();
    private readonly SensedBot _bot;
    private readonly SenseWorld.Player _them;
    private readonly VisionPass _pass;
    private readonly SnapshotBuilder _builder;
    private readonly SnapshotRing _ring = new(4, VisionPass.Slots, 8);
    private int _tick;

    public GameViewTests()
    {
        SenseWorld.Player bot = _w.Add(1, new AiVector(0, 0, 0));
        _them = _w.Add(2, new AiVector(500, 0, 0));
        _pass = new VisionPass(_w.Engine(), _w.Entities(), _w.Traces());
        _bot = new SensedBot(new ActorId(1, 1), bot.Handle, Eyes);
        _pass.Add(_bot.Id);
        var game = new Game(_view);
        _builder = new SnapshotBuilder(_w.Engine(), WeaponCatalog.Stock(), new Hud(), _w.Stance(), new FakeTeams(), game,
                                       new ThingSight(_w.Engine(), _w.Entities(), _w.Traces(), game), new ShownActors(game));
        var events = new List<AiEvent>();
        for (_tick = 1; _tick <= 60; _tick++)
            _pass.Run(new Tick(_tick), 0.015f, [_bot], _w.Living(_bot), events);
    }

    private PerceivedView Build()
    {
        int tick = _tick++;
        _pass.Run(new Tick(tick), 0.015f, [_bot], _w.Living(_bot), []);
        AiSnapshot snap = _ring.BeginWrite(new Tick(tick));
        _builder.Build(snap, [_bot], _pass, _ => ActorActivity.None);
        return snap.ViewFor(1)!;
    }

    private static ThingRead Rocket(int id, AiVector at, int team = 3)
        => new(new EntityHandle((uint)(0x0002_0000 | (100 + id))), new ThingFacts(id, ThingKind.Projectile, 1, at, new AiVector(-1100, 0, 0), team), 8f);

    [Fact]
    public void TheGameWritesWhatItsClientDrawsOverASightedPlayer()
    {
        // A disguise: the game says the bot's client draws them in team 2's colours as class 7.
        _view.Draw = (_, f) => f with { Team = 2, Class = 7, NameSlot = 1 };
        Assert.Single(Build().Sighted.ToArray(), f => f is { Team: 2, Class: 7, NameSlot: 1 });
    }

    /// <summary>
    /// Every sighted actor's target ID shows a name, its own slot's when the game draws no other (the Spy's fact 2): the
    /// field reads alike for everyone, so a value of it never sets a disguised Spy apart. Was 0 for all but a disguise.
    /// </summary>
    [Fact]
    public void EverySightedActorShowsItsOwnNameUnlessTheGameDrawsAnother()
    {
        ActorFacts f = Assert.Single(Build().Sighted.ToArray());
        Assert.True(f.NameSlot > 0);
        Assert.Equal(f.Id.Slot, f.NameSlot);
    }

    private Func<int, EntityHandle> PlayerOf => s => _pass.ReadOf(s)?.Player ?? EntityHandle.None;

    /// <summary>One sense tick's events as the bot is told them (AiSenses' order: the vision, the changes in sight, then each told).</summary>
    private List<AiEvent> Told()
    {
        var tick = new Tick(_tick++);
        var events = new List<AiEvent>();
        var changes = new List<AiEvent>();
        _pass.Run(tick, 0.015f, [_bot], _w.Living(_bot), events);
        _builder.Shown.Refresh(tick, [_bot], _pass, changes);
        return [.. events.Select(e => _builder.Shown.Told(e, PlayerOf)), .. changes];
    }

    /// <summary>
    /// The Spy's honesty fix (ShownActors): the sighting that tells the bot of a player names the actor the game says it
    /// takes them for; when that changes in sight (a disguise goes on), the bot loses the one and gains the other where
    /// the body stands; the view, a sound and the loss name the alias too. HL2MP's view changes nothing (the control).
    /// </summary>
    [Fact]
    public void ADrawingThatChangesInSightIsALossAndAGainAndEverythingNamesTheNewActor()
    {
        ActorId real = _pass.ActorIn(2), alias = InPersonsName(ActorId.Alias(2, 1));
        Assert.Equal(real, _builder.Shown.Told(AiEvent.SightGained(_bot.Id, new Tick(_tick), real, default, default, 1f), PlayerOf).Other);
        Assert.Empty(Told());   // the control: nothing changed, nothing told

        _view.Shown = (_, _, _) => Bare(alias);
        List<AiEvent> changed = Told();
        Assert.Equal([(AiEventKind.SightLost, real), (AiEventKind.SightGained, alias), (AiEventKind.SeenDisguising, alias)], changed.Select(e => (e.Kind, e.Other)));
        Assert.Equal(alias, Assert.Single(Build().Sighted.ToArray()).Id);
        Assert.Equal(alias, _builder.Shown.Told(AiEvent.SoundHeard(_bot.Id, new Tick(_tick), SoundKind.Footstep, default, 1f, real, -1), PlayerOf).Other);
        Assert.Equal(alias, _builder.Shown.Told(AiEvent.SightLost(_bot.Id, new Tick(_tick), real, default, default), PlayerOf).Other);
        Assert.Equal(ActorId.None, _builder.Shown.HeldFor(1, 2));
    }

    /// <summary>The player in slot 2 is a person (a human's actor): an alias in his name carries his mark, as ShownActors draws it.</summary>
    private static ActorId InPersonsName(ActorId alias) => alias with { Serial = alias.Serial | ActorDirectory.HumanSerialBit };

    private static ActorId Bare(ActorId shown) => shown with { Serial = shown.Serial & ~ActorDirectory.HumanSerialBit };

    /// <summary>
    /// Review r3-spy finding 2: an alias drawn under a person's name carries the person's mark (the role deal reads a person
    /// by it), and one drawn under a bot's name does not: the game's alias is the same, the name's player differs.
    /// </summary>
    [Fact]
    public void AnAliasInAPersonsNameCarriesTheMarkAndInABotsNameNot()
    {
        Assert.NotEqual(0, _pass.ActorIn(2).Serial & ActorDirectory.HumanSerialBit);
        Assert.Equal(0, _bot.Id.Serial & ActorDirectory.HumanSerialBit);
        TickAt(_tick++);
        _view.Shown = (_, _, _) => ActorId.Alias(2, 1);
        Assert.Equal(InPersonsName(ActorId.Alias(2, 1)), _builder.Shown.ShownAs(_bot.Player, _them.Handle, _pass.ActorIn(2)));
        _view.Shown = (_, _, _) => ActorId.Alias(_bot.Id.Slot, 1);
        Assert.Equal(ActorId.Alias(_bot.Id.Slot, 1), _builder.Shown.ShownAs(_bot.Player, _them.Handle, _pass.ActorIn(2)));
    }

    /// <summary>
    /// A disguise put on in sight is watched (stock's RealizeSpy on TF_COND_DISGUISING in sight): the turn into an alias, and
    /// from one alias into another (a re-dress), each tell the new actor seen disguising. The control: the turn back into the
    /// real player (the disguise dropped) tells none.
    /// </summary>
    [Fact]
    public void ADrawingTurnedInSightIntoAnotherIsSeenDisguisingAndTheDroppedOneIsNot()
    {
        ActorId real = _pass.ActorIn(2), first = InPersonsName(ActorId.Alias(2, 1)), second = InPersonsName(ActorId.Alias(2, 2));
        _builder.Shown.Told(AiEvent.SightGained(_bot.Id, new Tick(_tick), real, default, default, 1f), PlayerOf);
        _view.Shown = (_, _, _) => Bare(first);
        Assert.Single(Told(), e => e.Kind == AiEventKind.SeenDisguising && e.Other == first);
        _view.Shown = (_, _, _) => Bare(second);
        Assert.Single(Told(), e => e.Kind == AiEventKind.SeenDisguising && e.Other == second);
        _view.Shown = (_, _, r) => r;
        List<AiEvent> dropped = Told();
        Assert.Contains(dropped, e => e.Kind == AiEventKind.SightGained && e.Other == real);
        Assert.DoesNotContain(dropped, e => e.Kind == AiEventKind.SeenDisguising);
        Assert.Equal(2, _builder.Shown.Redresses);
    }

    /// <summary>
    /// Review r3-spy-2 finding 3: the name's slot changing hands (its person goes, a bot takes it) changes an alias only by
    /// its person mark, which is no new drawing: no loss, no gain, no disguising seen, and the view keeps the actor told.
    /// The control: another alias in the same name is a change.
    /// </summary>
    [Fact]
    public void AnAliasThatLosesOnlyItsPersonMarkIsNoChange()
    {
        // The Spy (slot 2) wears the name of slot 3's player, a person standing out of the way.
        SenseWorld.Player named = _w.Add(3, new AiVector(-3000f, 0f, 0f));
        ActorId real = _pass.ActorIn(2);
        _builder.Shown.Told(AiEvent.SightGained(_bot.Id, new Tick(_tick), real, default, default, 1f), PlayerOf);
        _view.Shown = (_, them, r) => them == _them.Handle ? ActorId.Alias(3, 1) : r;
        Changes(_tick++);
        ActorId held = _builder.Shown.HeldFor(1, 2);
        Assert.Equal(InPersonsName(ActorId.Alias(3, 1)), held);

        // Slot 3 changes hands: the quota's bot is in it now, so the alias loses its mark; nothing a player sees changed.
        var asBot = new SensedBot(new ActorId(3, 5), named.Handle, Eyes);
        List<AiEvent> told = Changes(_tick++, asBot);
        Assert.Equal(ActorId.Alias(3, 1), _builder.Shown.ShownAs(_bot.Player, _them.Handle, real));
        Assert.DoesNotContain(told, e => e.Kind is AiEventKind.SightLost or AiEventKind.SightGained or AiEventKind.SeenDisguising);
        Assert.Equal(held, _builder.Shown.HeldFor(1, 2));

        // The control: another disguise in the same name is a change.
        _view.Shown = (_, them, r) => them == _them.Handle ? ActorId.Alias(3, 2) : r;
        Assert.Contains(Changes(_tick++, asBot), e => e.Kind == AiEventKind.SightGained);
    }

    /// <summary>The changes Refresh tells at <paramref name="tick"/>, with <paramref name="others"/> among the living as bots.</summary>
    private List<AiEvent> Changes(int tick, params SensedBot[] others)
    {
        var changes = new List<AiEvent>();
        _pass.Run(new Tick(tick), 0.015f, [_bot], _w.Living([_bot, .. others]), []);
        _builder.Shown.Refresh(new Tick(tick), [_bot], _pass, changes);
        return changes;
    }

    /// <summary>
    /// A new level clears who was a person (the tick goes back): a slot's mark is the new level's player's. The control is
    /// the same refresh without the tick going back, which keeps it.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ANewLevelClearsThePersonMarks(bool newLevel, bool marked)
    {
        _view.Shown = (_, _, _) => ActorId.Alias(2, 1);
        TickAt(5000);                                               // slot 2 seen living as a person
        _them.Alive = false;                           // not living on the next refresh: nothing re-notes it
        Changes(newLevel ? 10 : 5001);
        Assert.Equal(marked, (_builder.Shown.ShownAs(_bot.Player, _them.Handle, _pass.ActorIn(2)).Serial & ActorDirectory.HumanSerialBit) != 0);
    }

    /// <summary>
    /// Review r3-spy-2 finding 5: a disguise held in sight that dies is told dead under the alias the bot took it for (the
    /// game's feed names the Spy, not the name he wore), and is held no more. The control: a real player held in sight who
    /// dies is left to the game's feed.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADisguiseHeldInSightThatDiesIsToldDeadUnderItsAlias(bool disguised)
    {
        ActorId real = _pass.ActorIn(2), alias = InPersonsName(ActorId.Alias(2, 1));
        _builder.Shown.NotePersons(_pass);
        if (disguised)
            _view.Shown = (_, _, _) => Bare(alias);
        _builder.Shown.Told(AiEvent.SightGained(_bot.Id, new Tick(_tick), real, default, default, 1f), PlayerOf);
        TickAt(_tick++);
        _them.Alive = false;
        List<AiEvent> told = Changes(_tick++);
        if (disguised)
        {
            Assert.Single(told, e => e.Kind == AiEventKind.KillFeed && e.Other == alias);
            Assert.Equal(ActorId.None, _builder.Shown.HeldFor(1, 2));
        }
        else
        {
            Assert.DoesNotContain(told, e => e.Kind == AiEventKind.KillFeed);
        }
    }

    /// <summary>
    /// The smoke round a held disguise is seen putting a disguise on (stock's RealizeSpy on TF_COND_DISGUISING in sight):
    /// told SeenDisguising while it goes on, at most once a half second. The controls: no smoke, none; the smoke round a
    /// body the bot takes for himself (not an alias), none.
    /// </summary>
    [Fact]
    public void TheSmokeRoundAHeldDisguiseIsSeenDisguising()
    {
        ActorId real = _pass.ActorIn(2), alias = InPersonsName(ActorId.Alias(2, 1));
        _builder.Shown.Told(AiEvent.SightGained(_bot.Id, new Tick(_tick), real, default, default, 1f), PlayerOf);
        _view.Smoke = _ => true;
        Assert.DoesNotContain(TickAt(_tick++), e => e.Kind == AiEventKind.SeenDisguising);   // himself: no news
        _view.Smoke = _ => false;
        _view.Shown = (_, _, _) => Bare(alias);
        TickAt(_tick++);                                                                      // the alias held (its own change told)
        Assert.DoesNotContain(TickAt(_tick++), e => e.Kind == AiEventKind.SeenDisguising);   // no smoke
        _view.Smoke = _ => true;
        Assert.Single(TickAt(_tick++), e => e.Kind == AiEventKind.SeenDisguising && e.Other == alias);
        Assert.Equal(1, _builder.Shown.Smokes);
    }

    [Fact]
    public void APlayerTheGameDrawsNothingOfIsNotInTheView()
    {
        Assert.Equal(1, Build().SightedCount);    // the control: drawn, seen
        _view.Draw = (_, _) => null;              // a cloak past what a renderer shows
        Assert.Equal(0, Build().SightedCount);
    }

    [Fact]
    public void TheObjectivesTheHudShowsReachEveryView()
    {
        var flags = new ObjectiveKnowledge([new Objective(5, ObjectiveKind.Carry, 2, 1 << 3, ObjectiveState.Home, new AiVector(1, 2, 3))], 9);
        _view.Objectives = flags;
        Assert.Same(flags, Build().Objectives);
    }

    private sealed class SomeHud : GameHud
    {
        public override byte[] Recorded() => [];
    }

    /// <summary>The game's own HUD read (plan_bots_teams_tf2 P7) reaches the bot's view as the game made it, and a step's copy keeps it.</summary>
    [Fact]
    public void TheGamesHudReachesTheViewAndItsCopy()
    {
        var hud = new SomeHud();
        _view.GameHudRead = hud;
        PerceivedView built = Build();
        var copy = new PerceivedView(8);
        copy.CopyFrom(built);
        Assert.Same(hud, built.GameHud);
        Assert.Same(hud, copy.GameHud);
        copy.Reset(built.Bot, built.Tick, built.Self);
        Assert.Null(copy.GameHud);
    }

    [Fact]
    public void AThingInSightIsInTheViewAsTheGameDrewIt()
    {
        _view.All.Add(Rocket(1, new AiVector(300, 0, 40)));
        ThingFacts seen = Assert.Single(Build().Things.ToArray());
        Assert.Equal((1, ThingKind.Projectile, 3), (seen.Id, seen.Kind, seen.Team));
        Assert.Equal(new AiVector(300, 0, 40), seen.Origin);
    }

    [Fact]
    public void AThingBehindAWallIsNotInTheView()
    {
        _view.All.Add(Rocket(1, new AiVector(300, 0, 40)));
        _w.Occluder(new AiVector(150, -100, -10), new AiVector(166, 100, 300), SenseWorld.Solid);
        Assert.Equal(0, Build().ThingCount);
    }

    /// <summary>
    /// A thing the game says the bot knows wherever it is (TF2: his own sticky, the user's ruling of 2026-11-26) is in his
    /// view behind a wall, behind him and outside his PVS; the same thing known to another player is not.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AThingKnownToTheBotIsInItsViewWhereverItIs(bool his)
    {
        ThingRead sticky = Rocket(1, new AiVector(-300, 0, 40)) with { KnownTo = his ? _bot.Player.EntryIndex : _bot.Player.EntryIndex + 1 };
        _view.All.Add(sticky);
        _w.Occluder(new AiVector(-166, -100, -10), new AiVector(-150, 100, 300), SenseWorld.Solid);
        _w.Pvs = (_, _, _) => false;
        Assert.Equal(his ? 1 : 0, Build().ThingCount);
    }

    [Fact]
    public void AThingBehindTheBotIsNotInTheView()
    {
        _view.All.Add(Rocket(1, new AiVector(-300, 0, 40)));
        Assert.Equal(0, Build().ThingCount);
    }

    [Fact]
    public void AThingOutsideThePvsIsNotInTheView()
    {
        _view.All.Add(Rocket(1, new AiVector(300, 0, 40)));
        _w.Pvs = (_, _, _) => false;
        Assert.Equal(0, Build().ThingCount);
    }

    [Fact]
    public void WhatTheBotsClientIsShownOfAThingIsWhatItHolds()
    {
        _view.All.Add(new ThingRead(new EntityHandle(0x0002_0070u), new ThingFacts(9, ThingKind.Building, 2, new AiVector(300, 0, 0), default, 3, 4, 2, 180), 24f));
        _view.DrawThing = (_, f) => f with { Health = -1 };   // its target ID shows no health to the other team
        Assert.Equal((2, -1), Build().Things.ToArray() is [{ } b] ? (b.Level, b.Health) : (0, 0));
        _view.DrawThing = (_, _) => null;
        Assert.Equal(0, Build().ThingCount);
    }

    /// <summary>A sky of stickies costs a tick no more than <see cref="ThingSight.TracesPerTick"/> sight lines: the rest are seen as their lines are traced.</summary>
    [Fact]
    public void ThingSightLinesAreTracedWithinATicksBudget()
    {
        int many = ThingSight.TracesPerTick + 4;
        for (int i = 0; i < many; i++)
            _view.All.Add(Rocket(i + 1, new AiVector(300, i * 4 - 40, 40)));
        int before = _w.Lines;
        int first = Build().ThingCount;
        int traced = _w.Lines - before;
        Assert.Equal(ThingSight.TracesPerTick, first);
        Assert.True(traced <= ThingSight.TracesPerTick + 8, $"{traced} lines in the first tick (the players' pass included)");
        Assert.Equal(many, Build().ThingCount);
    }

    [Fact]
    public void AViewsCopyCarriesItsThingsAndObjectives()
    {
        var view = new PerceivedView(4, 2);
        var objectives = new ObjectiveKnowledge([]);
        view.Reset(new ActorId(1, 1), new Tick(3), default);
        Assert.True(view.AddThing(new ThingFacts(1, ThingKind.Projectile, 1, default, default, 2)));
        Assert.True(view.AddThing(new ThingFacts(2, ThingKind.Building, 1, default, default, 3)));
        Assert.False(view.AddThing(new ThingFacts(3, ThingKind.Building, 1, default, default, 3)));
        view.SetObjectives(objectives);
        var copy = new PerceivedView(4, 2);
        copy.CopyFrom(view);
        Assert.Equal(view.Things.ToArray(), copy.Things.ToArray());
        Assert.Same(objectives, copy.Objectives);
    }

    /// <summary>
    /// The wiring: the HUD's game rows are asked by the bot's HUD, a player's drawing by the snapshot builder, a thing's by the
    /// thing sight and by the hit sense (a building the bot's hit showed: lane r3hit), and nothing else asks.
    /// </summary>
    [Fact]
    public void TheHudAndTheBuilderAskTheGameWhatItDraws()
    {
        System.Reflection.Assembly[] binding = [typeof(VisionPass).Assembly];
        Assert.Equal([typeof(EngineBotHud).FullName!], IlCallCensus.Callers(m => m.DeclaringType == typeof(IBotGameView) && m.Name == nameof(IBotGameView.Hud), binding));
        Assert.Equal([typeof(SnapshotBuilder).FullName!], IlCallCensus.Callers(m => m.DeclaringType == typeof(IBotGameView) && m.Name == nameof(IBotGameView.Render), binding));
        Assert.Equal([typeof(HitSense).FullName!, typeof(ThingSight).FullName!],
                     IlCallCensus.Callers(m => m.DeclaringType == typeof(IBotGameView) && m.Name == nameof(IBotGameView.RenderThing), binding));
    }

    /// <summary>The vision and the changes at <paramref name="tick"/>, the vision's events told first (AiSenses' order).</summary>
    private List<AiEvent> TickAt(int tick)
    {
        var events = new List<AiEvent>();
        var changes = new List<AiEvent>();
        _pass.Run(new Tick(tick), 0.015f, [_bot], _w.Living(_bot), events);
        foreach (AiEvent e in events)
            _builder.Shown.Told(e, PlayerOf);
        _builder.Shown.Refresh(new Tick(tick), [_bot], _pass, changes);
        return changes;
    }

    /// <summary>The changes alone at <paramref name="tick"/>, over the vision as it last ran.</summary>
    private List<AiEvent> RefreshAt(int tick)
    {
        var changes = new List<AiEvent>();
        _builder.Shown.Refresh(new Tick(tick), [_bot], _pass, changes);
        return changes;
    }

    /// <summary>
    /// A new level starts the tick count again (review 2, G1): a pair that touched late in the last level is told its next
    /// touch on the new one, once its sighting is told again. Before, the last level's stamp held it back for as long.
    /// </summary>
    [Fact]
    public void ATouchIsToldAgainOnANewLevel()
    {
        _view.Solids = (_, _) => true;
        _them.Origin = new AiVector(40f, 0f, 0f);
        TickAt(_tick++);   // the vision reads them at the touch
        ActorId real = _pass.ActorIn(2);
        _builder.Shown.Told(AiEvent.SightGained(_bot.Id, new Tick(5000), real, default, default, 1f), PlayerOf);
        Assert.Single(RefreshAt(5000), e => e.Kind == AiEventKind.Bumped);
        Assert.DoesNotContain(RefreshAt(5001), e => e.Kind == AiEventKind.Bumped);   // the control: within the half second, not again
        // The next level: its tick count from the start; the sighting told again.
        RefreshAt(10);
        _builder.Shown.Told(AiEvent.SightGained(_bot.Id, new Tick(10), real, default, default, 1f), PlayerOf);
        Assert.Single(RefreshAt(11), e => e.Kind == AiEventKind.Bumped);
    }

    /// <summary>
    /// The producer of the bump cue (review 2, G4): a held player whose hull touches the bot's and whom the game calls solid
    /// is told Bumped, under the actor the bot takes him for. The HL2MP control: a view that calls nobody solid tells none.
    /// </summary>
    [Fact]
    public void ARefreshTellsATouchOnlyOfABodyTheGameCallsSolid()
    {
        _them.Origin = new AiVector(40f, 0f, 0f);
        ActorId real = _pass.ActorIn(2), alias = InPersonsName(ActorId.Alias(2, 1));
        _view.Shown = (_, _, _) => Bare(alias);
        _builder.Shown.NotePersons(_pass);   // as each sense tick does before anything is told
        _builder.Shown.Told(AiEvent.SightGained(_bot.Id, new Tick(_tick), real, default, default, 1f), PlayerOf);
        Assert.DoesNotContain(TickAt(_tick++), e => e.Kind == AiEventKind.Bumped);
        _view.Solids = (_, _) => true;
        Assert.Equal(alias, Assert.Single(TickAt(_tick++), e => e.Kind == AiEventKind.Bumped).Other);
    }
}
