using SourceSharp.Abi;
using SourceSharp.Shared;
using SourceSharp.Ai.Server.Nav;
using SourceSharp.Ai.Tests.ServerNav;
using SourceSharp.Ai.TF2.Nav;
using TF2.Server.Econ;
using TF2.Server.Player;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// A bot's routes follow its own kit (round 2's S2): an Atomizer Scout plans the third jump, a stock Scout the double jump, a
/// Baby Face's Blaster Scout the double jump while its own meter is under a dash's 75 boost (free at spawn, dear when full,
/// with a band against flicker); another player's reach, as one player knows it, stays its
/// class's. The items carry the shipped schema's attributes (items_game.txt: the Atomizer 450's <c>air_dash_count</c> 1, the
/// Baby Face's Blaster 772's <c>hype_resets_on_jump</c> 75).
/// </summary>
public class TFJumpKitTests
{
    private const int ScattergunKind = 1, PistolKind = 2, BatKind = 3, AtomizerKind = 7, BlasterKind = 9;

    private static TFOwnKitItem Item(TFLoadoutSlot slot, int defindex, string itemClass, int kind, params (string Class, float Value)[] attributes)
        => new(slot, defindex, itemClass, itemClass, kind, [.. attributes.Select(a => new TFOwnKitAttribute(a.Class, a.Value))]);

    private static readonly TFOwnKitItem Scattergun = Item(TFLoadoutSlot.Primary, 13, "tf_weapon_scattergun", ScattergunKind);
    private static readonly TFOwnKitItem Pistol = Item(TFLoadoutSlot.Secondary, 23, "tf_weapon_pistol", PistolKind);
    private static readonly TFOwnKitItem Bat = Item(TFLoadoutSlot.Melee, 0, "tf_weapon_bat", BatKind);

    private static readonly TFOwnKitItem Atomizer = Item(TFLoadoutSlot.Melee, 450, "tf_weapon_bat", AtomizerKind,
                                                         ("air_dash_count", 1f), ("mult_single_wep_deploy_time", 1.5f), ("mult_dmg_vs_players", 0.85f));

    private static readonly TFOwnKitItem Blaster = Item(TFLoadoutSlot.Primary, 772, "tf_weapon_pep_brawler_blaster", BlasterKind,
                                                        ("mult_player_movespeed", 0.9f), ("boost_on_damage", 1f), ("hype_resets_on_jump", 75f));

    private static readonly TFOwnKitItem[] Stock = [Scattergun, Pistol, Bat], BonkBoy = [Scattergun, Pistol, Atomizer], Bfb = [Blaster, Pistol, Bat];

    [Fact]
    public void AStockScoutDoubleJumps() => Assert.Equal(JumpReach.Double, TFJumpKit.ReachOf(TFClass.Scout, Stock));

    [Fact]
    public void AnAtomizerScoutAlsoTripleJumps()
    {
        Assert.Equal(JumpReach.Double | JumpReach.Triple, TFJumpKit.ReachOf(TFClass.Scout, BonkBoy));
        Assert.Equal((2, 1), (TFJumpKit.Dashes(BonkBoy), TFJumpKit.Dashes(Stock)));
    }

    [Fact]
    public void ABabyFacesBlasterScoutPlansTheDoubleJump() => Assert.Equal(JumpReach.Double, TFJumpKit.ReachOf(TFClass.Scout, Bfb));

    [Fact]
    public void TheNoDashAttributeTakesTheDoubleJumpAway()
        => Assert.Equal(JumpReach.None, TFJumpKit.ReachOf(TFClass.Scout, [Scattergun, Pistol, Item(TFLoadoutSlot.Melee, 0, "tf_weapon_bat", BatKind, ("set_scout_doublejump_disabled", 1f))]));

    /// <summary>A dash count on a worn item is no weapon's to hold: only a weapon in the hands adds dashes (stock reads the active weapon).</summary>
    [Fact]
    public void AWornItemsDashCountGivesNoThirdJump()
        => Assert.Equal(JumpReach.Double, TFJumpKit.ReachOf(TFClass.Scout, [Scattergun, Pistol, Bat, Item(TFLoadoutSlot.Misc, 9999, "tf_wearable", -1, ("air_dash_count", 1f))]));

    [Theory]
    [InlineData(TFClass.Soldier, JumpReach.Blast)]
    [InlineData(TFClass.HeavyWeapons, JumpReach.None)]
    public void AnotherClassReachesAsItsClassDoesWhateverItCarries(TFClass playerClass, JumpReach reach)
        => Assert.Equal(reach, TFJumpKit.ReachOf(playerClass, BonkBoy));

    // ---------------------------------------------------------------- the profile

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
        public IReadOnlyList<TFOwnKitItem> Kit { get; set; } = kit;

        public int Handed { get; set; }

        public int Reads { get; private set; }

        public IReadOnlyList<TFOwnKitItem> KitOf(int entIndex)
        {
            Reads++;
            return Kit;
        }

        public int Version(int entIndex) => Handed;
    }

    private static readonly EntityHandle Bot = new(0x0001_0004u);

    private static TFNavProfile Profile(TFClass playerClass, Kits? kits, ITFOwnHype? hype = null, ILog? log = null)
        => new(new Facts(playerClass), null!, null!, new SourceSharp.Ai.TF2.Jump.TFBlastLinks(), kits: kits, hype: hype, log: log);

    /// <summary>The bot's own meter, as a fact sets it.</summary>
    private sealed class Hype(float meter) : ITFOwnHype
    {
        public float Meter { get; set; } = meter;

        public float HypeOf(int entIndex) => Meter;
    }

    /// <summary>The Baby Face's Blaster's dash costs its 75; a stock kit's nothing.</summary>
    [Fact]
    public void TheKitSaysWhatADashCostsInBoost() => Assert.Equal((75, 0), (TFJumpKit.HypePerDash(Bfb), TFJumpKit.HypePerDash(Stock)));

    /// <summary>
    /// The double jump is planned under a dash's cost (75) and not at it; once stopped it comes back only under the cost less
    /// the band (60), so a meter at the edge does not flip it.
    /// </summary>
    [Theory]
    [InlineData(true, 74.9f, true)]
    [InlineData(true, 75f, false)]
    [InlineData(false, 70f, false)]
    [InlineData(false, 60f, false)]
    [InlineData(false, 59.9f, true)]
    public void TheDoubleJumpFollowsTheMeterWithABand(bool doubling, float hype, bool doubles)
        => Assert.Equal(doubles, TFJumpKit.DoublesOnHype(doubling, hype, 75));

    /// <summary>
    /// A Baby Face's Blaster Scout's own routes: the double jump at spawn (an empty meter), none with a full meter, still none
    /// as the meter falls to 70 (the band holds it), and the double jump again under 60. A stock Scout's at any meter.
    /// </summary>
    [Fact]
    public void ABabyFacesBlasterScoutPlansTheDoubleJumpByItsOwnMeter()
    {
        var hype = new Hype(0f);
        TFNavProfile profile = Profile(TFClass.Scout, new Kits(Bfb), hype);
        var seen = new List<JumpReach>();
        foreach (float meter in new[] { 0f, 100f, 80f, 70f, 74f, 55f })
        {
            hype.Meter = meter;
            seen.Add(profile.Reach(Bot));
        }

        Assert.Equal([JumpReach.Double, JumpReach.None, JumpReach.None, JumpReach.None, JumpReach.None, JumpReach.Double], seen);
        Assert.Equal(JumpReach.Double, Profile(TFClass.Scout, new Kits(Stock), new Hype(100f)).Reach(Bot));
    }

    /// <summary>A line at the first read and at each change of the reach, none while it holds: the live check reads them.</summary>
    [Fact]
    public void EachChangeOfTheReachWritesALine()
    {
        var hype = new Hype(0f);
        var log = new Lines();
        TFNavProfile profile = Profile(TFClass.Scout, new Kits(Bfb), hype, log);
        foreach (float meter in new[] { 0f, 10f, 100f, 90f, 40f })
        {
            hype.Meter = meter;
            profile.Reach(Bot);
        }

        Assert.Equal(["[SourceSharp/Ai] player 4 plans the double jump: hype 0, a dash costs 75\n",
                      "[SourceSharp/Ai] player 4 plans no double jump: hype 100, a dash costs 75\n",
                      "[SourceSharp/Ai] player 4 plans the double jump: hype 40, a dash costs 75\n"],
                     log.Messages);
    }

    private sealed class Lines : ILog
    {
        public List<string> Messages { get; } = new();

        public void Msg(string message) => Messages.Add(message);

        public void Warning(string message) => Messages.Add(message);
    }

    /// <summary>The meter the profile reads is the Scout meters' (registered as the hype seam), and the profile takes it.</summary>
    [Fact]
    public void TheProfileReadsTheScoutMetersHype()
    {
        var services = new ServiceContainer();
        IReadOnlyList<Type> registered = SideServices.Register(services, Side.Server,
            [.. typeof(global::TF2.Server.Player.TFServerActorFacts).Assembly.GetTypes(), .. typeof(SourceSharp.Ai.TF2.TFBotGame).Assembly.GetTypes()]);
        Assert.Contains(typeof(ITFOwnHype), registered);
        Assert.True(typeof(ITFOwnHype).IsAssignableFrom(typeof(SourceSharp.Ai.TF2.Trees.TFScoutMeters)));
        Assert.Contains(typeof(TFNavProfile).GetConstructors().Single().GetParameters(), p => p.ParameterType == typeof(ITFOwnHype));
        Assert.Contains(typeof(TFNavProfile).GetConstructors().Single().GetParameters(), p => p.ParameterType == typeof(ILog));
    }

    [Fact]
    public void TheProfileReadsTheBotsOwnKit()
    {
        Assert.Equal(JumpReach.Double | JumpReach.Triple, Profile(TFClass.Scout, new Kits(BonkBoy)).Reach(Bot));
        Assert.Equal(JumpReach.Double, Profile(TFClass.Scout, new Kits(Bfb)).Reach(Bot));
        Assert.Equal(JumpReach.Double, Profile(TFClass.Scout, new Kits(Stock)).Reach(Bot));
    }

    /// <summary>No kit service, or a kit not yet handed: the class's reach, as before the hook.</summary>
    [Fact]
    public void WithNoKitTheReachIsTheClasss()
    {
        Assert.Equal(JumpReach.Double, Profile(TFClass.Scout, null).Reach(Bot));
        Assert.Equal(JumpReach.Double, Profile(TFClass.Scout, new Kits([])).Reach(Bot));
    }

    /// <summary>The kit is read once per kit handed: a drive step asks every tick, and a new kit (a resupply) is read again.</summary>
    [Fact]
    public void TheKitIsReadAgainOnlyWhenANewOneIsHanded()
    {
        var kits = new Kits(Stock);
        TFNavProfile profile = Profile(TFClass.Scout, kits);
        for (int i = 0; i < 5; i++)
            Assert.Equal(JumpReach.Double, profile.Reach(Bot));
        Assert.Equal(1, kits.Reads);
        kits.Kit = BonkBoy;
        Assert.Equal(JumpReach.Double, profile.Reach(Bot));
        kits.Handed++;
        Assert.Equal(JumpReach.Double | JumpReach.Triple, profile.Reach(Bot));
        Assert.Equal(2, kits.Reads);
    }

    /// <summary>What one player knows of another's reach is the class's: the class view does not read a kit.</summary>
    [Fact]
    public void TheClassViewIsUnchanged() => Assert.Equal(JumpReach.Double, TFNavProfile.ReachOf(TFClass.Scout));

    // ---------------------------------------------------------------- the routes, over TF2's numbers

    /// <summary>A floor, a ledge 90 u up (a double jump) and one 120 u up (a triple jump), derived by TF2's numbers.</summary>
    private static (DerivedNav D, int Floor, int Mid, int High) Course()
    {
        var s = new FakeNavSource();
        int floor = s.Add(0, 0, 0);
        int mid = s.Add(0, 1, 90);
        int high = s.Add(1, 0, 120);
        s.JumpLink(floor, mid);
        s.JumpLink(floor, high);
        return (NavGraphFromNav3d.Derive(s, TFNavProfile.ModNumbers, NavEdgeCosts.Default, []), floor, mid, high);
    }

    private static bool Routes(DerivedNav d, int from, int to, IReadOnlyList<TFOwnKitItem> kit, float? hype = null)
    {
        var field = new FlowField();
        var state = new NavObstacleState(d.Graph.ObstacleCount) { Reach = Profile(TFClass.Scout, new Kits(kit), hype is { } h ? new Hype(h) : null).Reach(Bot) };
        field.Build(d.Graph, new CellId(d.CellOfLeaf[to]), ClearanceClass.Crouch, state);
        return float.IsFinite(field.CostAt(d.CellOfLeaf[from]));
    }

    [Fact]
    public void AnAtomizerScoutsRoutesTakeTheTripleJumpAStockScoutsDoNot()
    {
        var (d, floor, _, high) = Course();
        Assert.Equal((true, false), (Routes(d, floor, high, BonkBoy), Routes(d, floor, high, Stock)));
    }

    [Fact]
    public void ABabyFacesBlasterScoutsRoutesTakeTheDoubleJumpAndNoTriple()
    {
        var (d, floor, mid, high) = Course();
        Assert.Equal((true, true, false), (Routes(d, floor, mid, Stock), Routes(d, floor, mid, Bfb), Routes(d, floor, high, Bfb)));
    }

    /// <summary>A Baby Face's Blaster Scout with a full meter routes round the 90 u ledge; at spawn (empty) it takes it.</summary>
    [Fact]
    public void AFullMetersBabyFacesBlasterScoutRoutesWithoutTheDoubleJump()
    {
        var (d, floor, mid, _) = Course();
        Assert.Equal((false, true), (Routes(d, floor, mid, Bfb, 100f), Routes(d, floor, mid, Bfb, 0f)));
    }

    [Fact]
    public void TF2sNumbersReachTheGroundJumpAndTwoDashes()
        => Assert.Equal(142.2f, MathF.Round(TFNavProfile.ModNumbers.MaxTripleJumpRise, 1));
}
