using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using TF2.Descent.Server;
using TF2.Descent.Server.Items;
using TF2.Descent.Server.Mode;
using TF2.Descent.Tests.Items.Ledger;

using Xunit;

namespace TF2.Descent.Tests;

/// <summary>
/// The message of the day greets a hero on his first level of the session
/// only (user 2026-11-15): every later load in the same session lets him
/// arrive with no panel. The session is the engine's user id, which a level
/// change keeps and a new connection replaces; a player who left and came
/// back is greeted again; other modes keep the core's greeting on every
/// level.
/// </summary>
public sealed class HeroWelcomeTests
{
    private sealed class ModeState(bool active) : IDescentModeState
    {
        public bool Active => active;
    }

    /// <summary>An engine whose player in any slot has the user id <see cref="User"/> holds at the ask.</summary>
    private sealed class Rig
    {
        public RecordingEngine Engine { get; } = RecordingEngine.Default();

        public int User { get; set; } = 5;

        public HeroWelcome Welcome { get; }

        public Rig(bool active = true, bool hosted = false)
        {
            Engine.Returns("Players.GetHandle", new EntityHandle(1u));
            Engine.ReturnsEachCall("Players.GetUserId", () => User);
            Welcome = new HeroWelcome(new ModeState(active), Engine, Ledger(hosted), new RecordingLog());
        }
    }

    private static readonly TF2.Descent.Rules.TF2DescentRules R = new();

    private sealed class NoHooks : IHooks<IItemLedgerHook>
    {
        public IReadOnlyList<IItemLedgerHook> All => [];
        public void Each(string what, Action<IItemLedgerHook> call) { }
    }

    private static IItemLedger Ledger(bool hosted) => hosted
        ? new HostedItemLedger(R, new NoHooks(), new FakeHostItems(R), new RecordingLog())
        : new InMemoryItemLedger(R, new NoHooks(), new StartingKit(R));

    private sealed class Arrivals(bool travelled) : IHopArrivals
    {
        public bool Travelled(int entIndex) => travelled;
    }

    private static (HostedWelcome Welcome, RecordingEngine Engine) Hosted(bool travelled, bool active = true)
    {
        var engine = RecordingEngine.Default();
        var panel = new MotdPanel(engine, DeclaredConVars.Holding<HostnameConVar>("town"), DeclaredConVars.Fresh<MotdUnloadOnDismissalConVar>());
        return (new HostedWelcome(new ModeState(active), new Arrivals(travelled), panel, new RecordingLog()), engine);
    }

    private static int InfoPanels(RecordingEngine engine) =>
        engine.AllOf("UserMessages.Send").Count(c => (string)c.Args[0]! == "VGUIMenu");

    [Fact]
    public void A_player_a_hot_reload_carried_is_not_greeted_again_on_the_next_level()
    {
        // The reloaded build's welcome knows nobody: without the carry, the next level would greet him as new.
        var rig = new Rig();
        ((IClientLifecycle)rig.Welcome).OnClientCarried(1);

        Assert.False(rig.Welcome.ShowsMotd(1));
        Assert.True(new Rig().Welcome.ShowsMotd(1));
    }

    [Fact]
    public void Hosted_the_activation_shows_no_motd_the_join_decides()
    {
        var rig = new Rig(hosted: true);

        Assert.False(rig.Welcome.ShowsMotd(1));
    }

    [Fact]
    public void Hosted_a_hero_who_joined_is_shown_the_motd_when_his_join_answers()
    {
        var (welcome, engine) = Hosted(travelled: false);

        welcome.OnHeroJoined(1, "76561190000000001");

        Assert.Equal(1, InfoPanels(engine));
    }

    [Fact]
    public void Hosted_a_hero_who_arrived_by_a_hop_is_shown_no_motd()
    {
        var (welcome, engine) = Hosted(travelled: true);

        welcome.OnHeroJoined(1, "76561190000000001");

        Assert.Equal(0, InfoPanels(engine));
    }

    [Fact]
    public void A_hops_mark_reads_back_its_time_and_target()
    {
        Assert.Equal((1_765_000_000_000L, "01M95H641HXV02W6D1G3NSX93K"), HostLink.DecodeHopMark(HostLink.EncodeHopMark(1_765_000_000_000, "01M95H641HXV02W6D1G3NSX93K")));
    }

    [Fact]
    public void A_join_uses_the_hops_mark_only_on_its_target()
    {
        Assert.Equal((true, false, true),
            (HostLink.UsesHopMark("lvl", "lvl"), HostLink.UsesHopMark("lvl", "hub"), HostLink.UsesHopMark("", "hub")));
    }

    [Fact]
    public void A_hops_mark_makes_a_join_a_travel_only_within_its_window()
    {
        const long at = 1_765_000_000_000;

        Assert.Equal((false, true, true, false, false),
            (HostLink.IsHopArrival(null, at), HostLink.IsHopArrival(at, at), HostLink.IsHopArrival(at, at + HostLink.HopArrivalWindowMs),
             HostLink.IsHopArrival(at, at + HostLink.HopArrivalWindowMs + 1), HostLink.IsHopArrival(at + 1, at)));
    }

    [Fact]
    public void A_heros_first_level_of_the_session_shows_the_motd()
    {
        var rig = new Rig();

        Assert.True(rig.Welcome.ShowsMotd(1));
    }

    [Fact]
    public void A_later_level_in_the_same_session_shows_no_motd()
    {
        var rig = new Rig();
        rig.Welcome.ShowsMotd(1); // the town

        Assert.False(rig.Welcome.ShowsMotd(1)); // depth 1, by the cage
        Assert.False(rig.Welcome.ShowsMotd(1)); // back to town by a portal
    }

    [Fact]
    public void Another_player_joining_later_is_greeted_on_his_own_first_level()
    {
        var rig = new Rig();
        rig.Welcome.ShowsMotd(1);

        rig.User = 6;

        Assert.True(rig.Welcome.ShowsMotd(2));
    }

    /// <summary>A reconnect is a new connection: the same slot, a new user id.</summary>
    [Fact]
    public void A_player_who_left_and_rejoined_is_greeted_again()
    {
        var rig = new Rig();
        rig.Welcome.ShowsMotd(1);

        rig.User = 7;

        Assert.True(rig.Welcome.ShowsMotd(1));
    }

    [Fact]
    public void The_greeting_is_asked_of_the_slots_own_player()
    {
        var rig = new Rig();

        rig.Welcome.ShowsMotd(3);

        Assert.Equal(3, rig.Engine.AllOf("Players.GetHandle").Single().Arg(0));
        Assert.Equal(new EntityHandle(1u), rig.Engine.AllOf("Players.GetUserId").Single().Arg(0));
    }

    [Fact]
    public void A_slot_with_no_user_id_is_greeted()
    {
        var rig = new Rig { User = 0 };
        rig.Welcome.ShowsMotd(1);

        Assert.True(rig.Welcome.ShowsMotd(1));
    }

    [Fact]
    public void Under_another_mode_every_level_shows_the_motd()
    {
        var rig = new Rig(active: false);

        Assert.True(rig.Welcome.ShowsMotd(1));
        Assert.True(rig.Welcome.ShowsMotd(1));
    }

    [Fact]
    public void The_registration_puts_the_welcome_in_the_cores_motd_chain()
    {
        var services = new ServiceContainer();
        services.AddInstance<IDescentModeState>(new ModeState(true));
        services.AddInstance<IEnginePlayers>(RecordingEngine.Default());
        services.AddInstance<ILog>(new RecordingLog());
        services.AddInstance<IItemLedger>(Ledger(hosted: false));
        SideServices.Register(services, Side.Server, [typeof(HeroWelcome)]);

        Assert.IsType<HeroWelcome>(Assert.Single(services.ResolveAll<IMotdGate>()));
    }
}
