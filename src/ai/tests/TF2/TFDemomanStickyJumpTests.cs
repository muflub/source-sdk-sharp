using SourceSharp.Abi;
using SourceSharp.Ai.Server.Nav;
using SourceSharp.Ai.TF2.Jump;
using SourceSharp.Ai.TF2.Nav;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using SourceSharp.Ai.Tests.Nav;
using TF2.Server.Econ;
using TF2.Server.Player;
using TF2.Shared;
using Xunit;
using static SourceSharp.Ai.Tests.TF2.TFDemomanTests;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Demoman's sticky jump on routes, as his tree begins it (round 2's S3, wave 5's Demoman lane): his route's link from the
/// sticky book (never the rocket's), begun under the link rule with the sticky launcher in hand, none of his own stickies out
/// and over his health bar of max − 25 or with a pack by the landing (the class plan, demoman.md:357-358); at a link's start the stickies are taken out first. His routes reach the blast links
/// only with a sticky launcher in his kit, and the profile hands a Demoman the sticky set under his floor.
/// </summary>
public sealed class TFDemomanStickyJumpTests
{
    private static readonly AiVector At = new(300f, 256f, 0f);

    /// <summary>A book holding link 0, whose plan's blast costs <see cref="TFJumpAdvice.Cost"/>, carrying <paramref name="heals"/>.</summary>
    private static (JumpBook Book, NavLinks Links) Book(JumpHeal[]? heals = null)
    {
        var (g, ids) = Grids.Parse("..... .....");
        NavLinks links = NavLinks.Build(g, [new NavLink(ids[4, 0], ids[6, 0], NavLinkKind.Blast, 1f, TFJumpAdvice.Cost, 1f, 0)], new NavLinkCosts { RunSpeed = 280f });
        var book = new JumpBook(new JumpBookSettings());
        book.SetLinks(links, [TFJumpAdvice.Plan(id: NavLinks.Argument(0)) with { StartsStanding = true, Heals = [.. heals ?? []], JumpWays = [.. heals ?? []] }]);
        return (book, links);
    }

    /// <summary>A pack of <paramref name="kind"/> by the link's landing (the plan's touch is at x 1690), and its heal place.</summary>
    private static (ItemSpawn Pack, JumpHeal Heal) PackByLanding(ItemKind kind)
    {
        var pack = new ItemSpawn(0, kind == ItemKind.HealthMedium ? "item_healthkit_medium" : "item_healthkit_small", kind, new AiVector(1700f, 256f, 0f), 10f);
        return (pack, new JumpHeal(0, false, kind, 0, pack.Position, 10f));
    }

    /// <summary>A Demoman of the stock kit whose follower said he stands at link 0's start on his way to the blue flag: the book given as his sticky book, or as the rocket book; a pack of <paramref name="pack"/> by the landing.</summary>
    private static (TFField Field, JumpBook Book) Standing(bool sticky = true, TFHud? kit = null, ItemKind? pack = null)
    {
        (ItemSpawn Pack, JumpHeal Heal)? byLanding = pack is { } kind ? PackByLanding(kind) : null;
        var (book, links) = Book(byLanding is { } h ? [h.Heal] : null);
        var f = new TFField(tune: p => p with { GlanceRate = 0f }, weapons: Weapons, jumps: sticky ? null : book, stickyJumps: sticky ? book : null,
                            packs: byLanding is { } p2 ? [p2.Pack] : null) { Hud = kit ?? StockKit() };
        book.NoteRoute(f.Bot.Slot, new Tick(f.Tick), new NavLinkStep(0, links.Hash, TFField.BlueFlag, true));
        return (f, book);
    }

    private static bool BeginsStickyJump(TFField f, in IntentCommand intent)
        => intent.Action.Kind == ActionKind.Ability && f.Memory.World.Map.Abilities.TryGet(AbilityCall.Row(intent.Action.WeaponSlot), out AbilityRow row)
           && row.Name == TFDemomanClass.StickyJump;

    private static IntentCommand Step(TFField f, int weapon = Stickies, int health = 175, ThingFacts[]? things = null, AiVector? at = null)
        => f.StepSeeing(Self(at ?? At, weapon, clip: 8, health: health), TFField.Ctf(), things ?? []);

    /// <summary>At a sticky link's start with the stickies in hand, the one-shot is the sticky jump's row and names the link.</summary>
    [Fact]
    public void AtAStickyLinksStartHeBeginsTheStickyJump()
    {
        var (f, _) = Standing();
        IntentCommand jump = Step(f);
        Assert.True(BeginsStickyJump(f, jump), $"{jump.Action.Kind}: {f.Decider.Doing.Verdict}");
        Assert.Equal(0, NavLinks.LinkOf(AbilityCall.Argument(jump.Action.WeaponSlot)));
        Assert.Equal((1, 1L), (f.Decider.StickyJumpsBegun, f.Decider.ClassCounters().Single(p => p.Key == "demoman.sticky_jumps").Value));
    }

    /// <summary>With the pipes in hand at a link's start he takes the stickies out, and jumps once they are in hand.</summary>
    [Fact]
    public void WithThePipesInHandHeTakesTheStickiesOutFirst()
    {
        var (f, book) = Standing();
        IntentCommand first = Step(f, weapon: Pipes);
        Assert.False(BeginsStickyJump(f, first));
        Assert.Equal((ActionKind.SelectWeapon, SourceSharp.Ai.Server.EngineBotSelf.ByKind + Stickies), (first.Action.Kind, first.Action.WeaponSlot));
        Assert.Equal(1L, book.LinkRefusals(JumpLinkRefusal.Launcher));
        Assert.True(BeginsStickyJump(f, Step(f)));
    }

    /// <summary>
    /// Once begun, the hands stay off for the sticky's wait on the ground (<see cref="TFDemomanClass.StickyJumpBusySeconds"/>):
    /// 1.6 s on, still standing, an enemy in sight draws no shot; past it, one does.
    /// </summary>
    [Fact]
    public void TheHandsStayOffThroughTheStickysWait()
    {
        var (f, _) = Standing();
        Assert.True(BeginsStickyJump(f, Step(f)));
        ActorFacts enemy = Drawn(Enemy, At + new AiVector(500f, 0f, 0f), TFField.Blue);
        int decides = (int)MathF.Ceiling(1.6f / (DecideSchedule.Period * 0.015f));
        IntentCommand[] held = [.. Enumerable.Range(0, decides).Select(_ => f.StepSeeing(Self(At, Stickies, clip: 7), TFField.Ctf(), [], null, enemy))];
        Assert.DoesNotContain(held, i => i.Action.Kind == ActionKind.Fire);
        IntentCommand[] after = [.. Enumerable.Range(0, decides).Select(_ => f.StepSeeing(Self(At, Stickies, clip: 7), TFField.Ctf(), [], null, enemy))];
        Assert.Contains(after, i => i.Action.Kind is ActionKind.Fire or ActionKind.SelectWeapon);
    }

    /// <summary>
    /// A jump begun is under way through the sticky's wait on the ground: 1.6 s on, still at the link's start, no second sticky
    /// jump is begun (the rocket's 1.3 s would have ended it there).
    /// </summary>
    [Fact]
    public void NoSecondJumpIsBegunInTheStickysWait()
    {
        var (f, _) = Standing();
        Assert.True(BeginsStickyJump(f, Step(f)));
        int decides = (int)MathF.Ceiling(1.6f / (DecideSchedule.Period * 0.015f));
        for (int i = 0; i < decides; i++)
            Step(f);
        Assert.Equal(1, f.Decider.StickyJumpsBegun);
    }

    /// <summary>
    /// A respawn the game counts (the lives meter rising, a round's restart) ends his life, and a sticky of his still in the world
    /// after it is counted again at once: the jump is refused for it at the respawn's decide too (review r5-cls round 2,
    /// finding 3: the count is the view's, not the life's).
    /// </summary>
    [Fact]
    public void AStickyStillOutAtARespawnIsCountedAfterIt()
    {
        var (f, book) = Standing();
        ThingFacts[] trap = [Own(301, At + new AiVector(-600f, 0f, 0f))];
        f.Hud = new TFHud(StockKit().Kit, [.. StockKit().Meters, new TFMeter(SourceSharp.Ai.TF2.Senses.TFLifeMeters.Life, 1f)], []);
        Step(f, things: trap);
        f.Hud = new TFHud(StockKit().Kit, [.. StockKit().Meters, new TFMeter(SourceSharp.Ai.TF2.Senses.TFLifeMeters.Life, 2f)], []);
        Assert.False(BeginsStickyJump(f, Step(f, things: trap)));
        Assert.Equal((1L, 2L), (f.Decider.Respawns, book.LinkRefusals(JumpLinkRefusal.StickiesOut)));
    }

    /// <summary>With one of his own stickies out (a trap the detonation would set off) he does not jump, and the refusal is counted.</summary>
    [Fact]
    public void WithHisOwnStickiesOutHeDoesNotJump()
    {
        var (f, book) = Standing();
        Assert.False(BeginsStickyJump(f, Step(f, things: [Own(301, At + new AiVector(-600f, 0f, 0f))])));
        Assert.Equal(1L, book.LinkRefusals(JumpLinkRefusal.StickiesOut));
    }

    /// <summary>
    /// His bar is max − 25, 150 (the class plan, demoman.md:357): at 151 he jumps though the sticky leaves him at 121, under the
    /// Soldier's floor rule's reach; at 150 he does not.
    /// </summary>
    [Fact]
    public void OverMaxLessTwentyFiveHeJumps()
    {
        var (over, _) = Standing();
        Assert.True(BeginsStickyJump(over, Step(over, health: 151)), over.Decider.Doing.Verdict);
        var (at, book) = Standing();
        Assert.False(BeginsStickyJump(at, Step(at, health: 150)));
        Assert.Equal(1L, book.LinkRefusals(JumpLinkRefusal.Health));
    }

    /// <summary>
    /// At 140 with no heal place by the landing he holds; the control, a Soldier at 140 at the same link in his rocket book (his
    /// floor of 90 left after the 30), begins it.
    /// </summary>
    [Fact]
    public void AtOneFortyWithoutAPackHeHolds()
    {
        var (f, book) = Standing();
        Assert.False(BeginsStickyJump(f, Step(f, health: 140)));
        Assert.Equal(1L, book.LinkRefusals(JumpLinkRefusal.Health));
        var (rocket, links) = Book();
        var soldier = new TFField(tune: p => p with { GlanceRate = 0f }, jumps: rocket);
        rocket.NoteRoute(soldier.Bot.Slot, new Tick(soldier.Tick), new NavLinkStep(0, links.Hash, TFField.BlueFlag, true));
        Assert.True(soldier.BeginsJump(soldier.Step(TFField.Self(At, health: 140), TFField.Ctf())), soldier.Decider.Doing.Verdict);
    }

    /// <summary>
    /// At 140 with a medium pack by the landing he jumps by health (he lands at 110 and the pack brings him over 150); a small
    /// pack, which brings him to 135, does not pay for it.
    /// </summary>
    [Fact]
    public void AtOneFortyWithAPackInReachHeJumps()
    {
        var (medium, _) = Standing(pack: ItemKind.HealthMedium);
        Assert.True(BeginsStickyJump(medium, Step(medium, health: 140)), medium.Decider.Doing.Verdict);
        Assert.Equal(1, medium.Decider.HealthJumps);
        var (small, book) = Standing(pack: ItemKind.HealthSmall);
        Assert.False(BeginsStickyJump(small, Step(small, health: 140)));
        Assert.Equal(1L, book.LinkRefusals(JumpLinkRefusal.Health));
    }

    /// <summary>
    /// A jump by health owes a visit to the pack, which the tree asks his own book about while the jump is under way: with only
    /// the sticky book (no rocket book) the decides through the jump's wait run, and the jump stays the one begun.
    /// </summary>
    [Fact]
    public void AJumpByHealthIsFollowedThroughHisOwnBook()
    {
        var (f, _) = Standing(pack: ItemKind.HealthMedium);
        Assert.True(BeginsStickyJump(f, Step(f, health: 140)));
        Assert.Null(f.Decider.Jumps);
        int decides = (int)MathF.Ceiling(3f / (DecideSchedule.Period * 0.015f));
        for (int i = 0; i < decides; i++)
            Step(f, health: 110);
        Assert.Equal(1, f.Decider.StickyJumpsBegun);
    }

    /// <summary>At a sticky link's start with one sticky loaded (the jump needs two) he reloads, where he stood refused for the clip.</summary>
    [Fact]
    public void WithOneLoadedAtALinksStartHeReloads()
    {
        var (f, book) = Standing();
        IntentCommand i = f.StepSeeing(Self(At, Stickies, clip: 1), TFField.Ctf(), []);
        Assert.Equal(ActionKind.Reload, i.Action.Kind);
        Assert.Equal(1L, book.LinkRefusals(JumpLinkRefusal.Clip));
    }

    /// <summary>The Scottish Resistance's kit: in view, armed in 1.6 s.</summary>
    private static TFHud ScottishKit()
        => new([Item(TFLoadoutSlot.Primary, 19, "tf_weapon_grenadelauncher", Pipes),
                Item(TFLoadoutSlot.Secondary, 130, "tf_weapon_pipebomblauncher", Stickies, new TFOwnKitAttribute("set_detonate_mode", 1f),
                     new TFOwnKitAttribute("sticky_arm_time", 0.8f)),
                Item(TFLoadoutSlot.Melee, 1, "tf_weapon_bottle", Bottle)], [], []);

    /// <summary>
    /// With the Scottish Resistance (its sticky unarmed at the jump's command, review r5-dem finding 1) he begins no sticky jump at
    /// a link's start, nor takes the launcher out for one; the stock kit's control begins it.
    /// </summary>
    [Fact]
    public void WithTheScottishResistanceHeBeginsNoStickyJump()
    {
        var (f, book) = Standing(kit: ScottishKit());
        Assert.False(BeginsStickyJump(f, Step(f, weapon: Pipes)));
        Assert.Equal((0, 0L), (f.Decider.StickyJumpsBegun, book.LinkRefusals(JumpLinkRefusal.Launcher)));
        var (stock, _) = Standing();
        Assert.True(BeginsStickyJump(stock, Step(stock)));
    }

    /// <summary>
    /// Stickies he left out far from him, the objective's trap and anyone (review r5-dem, finding 2) are detonated at a sticky link's
    /// start once armed, and the next decide, none out, begins the jump; before they arm, they refuse it.
    /// </summary>
    [Fact]
    public void LeftoverStickiesAreDetonatedAndThenHeJumps()
    {
        var (f, book) = Standing();
        ThingFacts[] leftover = [Own(301, At + new AiVector(1500f, 0f, 0f))];
        Assert.False(Detonates(f, Step(f, things: leftover)));
        Assert.Equal(1L, book.LinkRefusals(JumpLinkRefusal.StickiesOut));
        bool detonated = false;
        for (int n = 0; n < 20 && !detonated; n++)
            detonated = Detonates(f, Step(f, things: leftover));
        Assert.True(detonated, f.Decider.Doing.Verdict);
        Assert.Equal(1L, f.Decider.ClassCounters().Single(p => p.Key == "demoman.sticky_jump_clears").Value);
        Assert.True(BeginsStickyJump(f, Step(f)), f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// A sticky jump cut short before its detonation leaves its sticky at the takeoff (review r5-dem round 2, finding 6): with no link
    /// ahead any more, it is not set off within its blast of him, and is once he is 500 u off. The control: a sticky of his out
    /// with no jump begun, 500 u off and no link ahead, stays.
    /// </summary>
    [Fact]
    public void AJumpsStaleStickyGoesOnceHeIsOutOfItsBlast()
    {
        // Away from his own flag (the trap's objective): a sticky by it is a trap's, and stays.
        AiVector takeoff = TFField.RedFlag + new AiVector(1200f, 0f, 0f), off = takeoff + new AiVector(500f, 0f, 0f);
        var (book, links) = Book();
        var f = new TFField(tune: p => p with { GlanceRate = 0f }, weapons: Weapons, stickyJumps: book) { Hud = StockKit() };
        book.NoteRoute(f.Bot.Slot, new Tick(f.Tick), new NavLinkStep(0, links.Hash, TFField.BlueFlag, true));
        Assert.True(BeginsStickyJump(f, Step(f, at: takeoff)));
        // The follower's next word: the link still on the way to the flag, but he is not at its start (he walks round).
        book.NoteRoute(f.Bot.Slot, new Tick(f.Tick), new NavLinkStep(0, links.Hash, TFField.BlueFlag, false));
        ThingFacts[] stale = [Own(301, takeoff + new AiVector(40f, 0f, 0f))];
        int decides = (int)MathF.Ceiling(3f / (DecideSchedule.Period * 0.015f));
        for (int n = 0; n < decides; n++)
            Assert.False(Detonates(f, Step(f, things: stale, at: takeoff)), "within its blast of him");
        bool went = false;
        for (int n = 0; n < 4 && !went; n++)
            went = Detonates(f, Step(f, things: stale, at: off));
        Assert.True(went, f.Decider.Doing.Verdict);
        Assert.Equal(1L, f.Decider.ClassCounters().Single(p => p.Key == "demoman.sticky_jump_clears").Value);

        var control = new TFField(tune: p => p with { GlanceRate = 0f }, weapons: Weapons, stickyJumps: Book().Book) { Hud = StockKit() };
        for (int n = 0; n < decides; n++)
            Assert.False(Detonates(control, Step(control, things: stale, at: off)));
    }

    /// <summary>
    /// A sticky jump whose sticky went (none of his out after it) leaves nothing to clear: a sticky of his out later, far from
    /// him and with no link ahead, stays (round 2, finding 6's flag ends with the jump's sticky).
    /// </summary>
    [Fact]
    public void AfterAJumpWhoseStickyWentALaterStickyStays()
    {
        AiVector takeoff = TFField.RedFlag + new AiVector(1200f, 0f, 0f), off = takeoff + new AiVector(500f, 0f, 0f);
        var (book, links) = Book();
        var f = new TFField(tune: p => p with { GlanceRate = 0f }, weapons: Weapons, stickyJumps: book) { Hud = StockKit() };
        book.NoteRoute(f.Bot.Slot, new Tick(f.Tick), new NavLinkStep(0, links.Hash, TFField.BlueFlag, true));
        Assert.True(BeginsStickyJump(f, Step(f, at: takeoff)));
        book.NoteRoute(f.Bot.Slot, new Tick(f.Tick), new NavLinkStep(0, links.Hash, TFField.BlueFlag, false));
        int decides = (int)MathF.Ceiling(3f / (DecideSchedule.Period * 0.015f));
        for (int n = 0; n < decides; n++)
            Step(f, at: off);
        ThingFacts[] later = [Own(302, takeoff + new AiVector(40f, 0f, 0f))];
        for (int n = 0; n < decides; n++)
            Assert.False(Detonates(f, Step(f, things: later, at: off)));
    }

    /// <summary>
    /// A trap's stickies (out by his own flag at home, the trap's objective; he stands 1,100 u off them) are not set off for the
    /// jump: armed, they still refuse it.
    /// </summary>
    [Fact]
    public void ATrapsStickiesAreNotDetonatedForTheJump()
    {
        var (f, book) = Standing();
        AiVector off = TFField.RedFlag + new AiVector(1200f, 0f, 0f);
        ThingFacts[] trap = [Own(301, TFField.RedFlag + new AiVector(100f, 0f, 0f))];
        for (int n = 0; n < 20; n++)
            Assert.False(Detonates(f, Step(f, things: trap, at: off)));
        Assert.Equal(0L, f.Decider.ClassCounters().Single(p => p.Key == "demoman.sticky_jump_clears").Value);
        Assert.True(book.LinkRefusals(JumpLinkRefusal.StickiesOut) >= 20, book.LinkRefusals(JumpLinkRefusal.StickiesOut).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>A link in the rocket book is no Demoman's: given only that, he begins nothing.</summary>
    [Fact]
    public void TheRocketBooksLinkIsNotHis()
    {
        var (f, _) = Standing(sticky: false);
        Assert.False(BeginsStickyJump(f, Step(f)));
        Assert.Equal(0, f.Decider.StickyJumpsBegun);
    }

    /// <summary>A Soldier given both books, the link in the sticky one only, begins no rocket jump at it: his links are the rocket book's.</summary>
    [Fact]
    public void ASoldierDoesNotTakeTheStickyBooksLink()
    {
        var (book, links) = Book();
        var f = new TFField(tune: p => p with { GlanceRate = 0f }, jumps: new JumpBook(new JumpBookSettings()), stickyJumps: book);
        book.NoteRoute(f.Bot.Slot, new Tick(f.Tick), new NavLinkStep(0, links.Hash, TFField.BlueFlag, true));
        Assert.False(f.BeginsJump(f.Step(TFField.Self(At), TFField.Ctf())));
        Assert.Equal(0, f.Decider.RocketJumps);
    }

    private static TFOwnKitItem Kit(TFLoadoutSlot slot, int defindex, string itemClass, int kind) => new(slot, defindex, itemClass, itemClass, kind, []);

    /// <summary>
    /// A Demoman's routes reach the blast links with a sticky launcher in his kit (the Quickiebomb's, armed sooner, too), and none
    /// without (a knight's) or with the Scottish Resistance's, armed 0.8 s later than the jump's recipe allows (review r5-dem, finding 1).
    /// </summary>
    [Fact]
    public void ADemomansReachIsHisStickyLaunchers()
    {
        TFOwnKitItem[] hybrid = [Kit(TFLoadoutSlot.Primary, 19, "tf_weapon_grenadelauncher", 1), Kit(TFLoadoutSlot.Secondary, 20, TFDemomanKit.StickyLauncher, 2)];
        TFOwnKitItem[] quickie = [Kit(TFLoadoutSlot.Primary, 1151, "tf_weapon_grenadelauncher", 1),
                                  Kit(TFLoadoutSlot.Secondary, 1150, TFDemomanKit.StickyLauncher, 2) with { Attributes = [new TFOwnKitAttribute("sticky_arm_time", -0.2f)] }];
        TFOwnKitItem[] knight = [Kit(TFLoadoutSlot.Secondary, 131, "tf_wearable_demoshield", -1), Kit(TFLoadoutSlot.Melee, 132, "tf_weapon_sword", 3)];
        TFOwnKitItem[] scottish = [Kit(TFLoadoutSlot.Primary, 19, "tf_weapon_grenadelauncher", 1),
                                   Kit(TFLoadoutSlot.Secondary, 130, TFDemomanKit.StickyLauncher, 2) with { Attributes = [new TFOwnKitAttribute("sticky_arm_time", 0.8f)] }];
        Assert.Equal((JumpReach.Blast, JumpReach.Blast, JumpReach.None, JumpReach.None),
                     (TFJumpKit.ReachOf(TFClass.Demoman, hybrid), TFJumpKit.ReachOf(TFClass.Demoman, quickie), TFJumpKit.ReachOf(TFClass.Demoman, knight),
                      TFJumpKit.ReachOf(TFClass.Demoman, scottish)));
    }

    private sealed class Facts(TFClass playerClass) : ITFActorFacts
    {
        public bool TryRead(int playerIndex, out TFActorFacts facts)
        {
            facts = new TFActorFacts(playerClass, TFTeam.Red, TFClass.Civilian, TFTeam.Unassigned, 0, 0f, 0, false, false, false, false, false, false);
            return true;
        }
    }

    private sealed class Kits(IReadOnlyList<TFOwnKitItem> kit) : ITFOwnKit
    {
        public int Version(int entIndex) => 1;

        public IReadOnlyList<TFOwnKitItem> KitOf(int entIndex) => kit;
    }

    /// <summary>A set of one link whose blast costs <paramref name="cost"/>.</summary>
    private static JumpLinkSet Set(float cost)
    {
        var (g, ids) = Grids.Parse("..... .....");
        var recipe = new JumpRecipe(new Vector(144f, 16f, 0f), new Vector(208f, 16f, 0f), 0f, 60f, 180f, -62, true);
        return JumpLinkSet.Of(g, [new JumpLink(ids[4, 0], ids[6, 0], recipe, JumpFamily.Up, 1f, 2f, 1.5f, cost, null)], new NavLinkCosts { RunSpeed = 280f });
    }

    /// <summary>
    /// The profile hands a Demoman with a sticky launcher the sticky set, budgeted by his bar of 150: over it, all his health
    /// (160); at or under it, what he has over the bar (140: −10, so only a link a pack pays for); a Soldier the rocket set
    /// over his floor of 90.
    /// </summary>
    [Fact]
    public void TheProfileHandsADemomanTheStickyLinksByHisBar()
    {
        var bot = new EntityHandle(0x0001_0004u);
        JumpLinkSet rocket = Set(30f), sticky = Set(70f);
        var published = new TFBlastLinks { Set = rocket, StickySet = sticky };
        TFOwnKitItem[] hybrid = [Kit(TFLoadoutSlot.Secondary, 20, TFDemomanKit.StickyLauncher, 2)];
        NavLinkAllowance Allowance(TFClass c, int health)
        {
            IEngineEntities entities = SourceSharp.Ai.Tests.Senses.FakeEngine.Of<IEngineEntities>((m, _) => m.Name == nameof(IEngineEntities.GetHealth)
                ? health : throw SourceSharp.Ai.Tests.Senses.FakeEngine.Unasked(m));
            return new TFNavProfile(new Facts(c), null!, entities, published, kits: c == TFClass.Demoman ? new Kits(hybrid) : null).LinksFor(bot);
        }

        NavLinkAllowance over = Allowance(TFClass.Demoman, 160), under = Allowance(TFClass.Demoman, 140), soldier = Allowance(TFClass.Soldier, 150);
        Assert.Same(sticky.Links, over.Links);
        Assert.Equal((160f, 140f - TFDemomanClass.JumpHealthFloor), (over.Health, under.Health));
        Assert.Same(rocket.Links, soldier.Links);
        Assert.Equal(150f - TFDecider.RocketJumpHealthFloor, soldier.Health);
    }
}
