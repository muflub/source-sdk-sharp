using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using Xunit;
using static SourceSharp.Tests.TestServices;

namespace SourceSharp.Tests;

/// <summary>
/// The three generic death hooks a mod builds on (plan_descent_death §4,
/// core): it hears of a death with the body it left (<see cref="IPlayerDeathHook"/>),
/// it can keep a dead player dead (<see cref="IRespawnGate"/>), and it can
/// keep a body past its lifetime and the sweep (<see cref="Corpses.Keep"/>).
/// </summary>
public class PlayerDeathTests
{
    private const string Model = "models/humans/group03/male_01.mdl";
    private const int PlayerIndex = 3;

    private static readonly EntityHandle Player = new(7u);
    private static readonly EntityHandle Attacker = new(8u);
    private static readonly EntityHandle Body = new(99u);
    private static readonly EntityHandle SecondBody = new(100u);
    private static readonly Vector DiedAt = new(10f, 20f, 30f);

    private sealed class ListHooks<T>(params T[] hooks) : IHooks<T> where T : class
    {
        public IReadOnlyList<T> All => hooks;
        public void Each(string what, Action<T> call) { foreach (var h in hooks) call(h); }
    }

    private sealed class Bodies(params ScriptedEntity[] bodies) : IEntityDirectory
    {
        public ScriptedEntity? Get(EntityHandle handle) => bodies.FirstOrDefault(b => b.Handle == handle);
        public ScriptedEntity? FindByName(string name) => null;
        public IEnumerable<ScriptedEntity> OfClass(string className) => Array.Empty<ScriptedEntity>();
        public bool IsRegistered(string className) => className == EntityNames.Hl2mpRagdoll;
        public IReadOnlyList<ScriptedClassInfo> DescribeClasses() => Array.Empty<ScriptedClassInfo>();
    }

    private static RecordingEngine Dying()
    {
        var engine = Fake();
        engine.Returns("EntityRender.GetModelName", Model);
        engine.Returns("Entities.GetOrigin", DiedAt);
        engine.Returns("Entities.GetAngles", default(Vector));
        engine.Returns("Entities.GetVelocity", default(Vector));
        engine.Returns("Entities.Create", Body);
        engine.Returns("Entities.IsValid", true);
        engine.Returns("Entities.GetIndex", PlayerIndex);
        // The player_death notice PlayerDeaths fires (stock order, before the
        // record). The scorer branch of DeathNotice.Fire: a real attacker
        // reads a userid and the active weapon; the event itself stops at a
        // zero handle, which is what the double answers by default.
        engine.Returns("Entities.IsPlayer", true);
        engine.Returns("Players.GetUserId", 0);
        engine.Returns("Players.GetActiveWeapon", string.Empty);
        engine.Returns("GameEvents.EventCreate", IntPtr.Zero);
        return engine;
    }

    private static SsRagdoll Ragdoll(RecordingEngine engine, EntityHandle handle)
    {
        var body = new SsRagdoll(engine) { Handle = handle };
        body.BindEngine(engine);
        body.State.BindLocal();
        return body;
    }

    // ---- IPlayerDeathHook --------------------------------------------------

    private sealed class Heard : IPlayerDeathHook
    {
        public PlayerDeath? Death;
        public int DeathsOnRecord = -1;
        public Func<int>? ReadDeaths;
        public void OnPlayerDied(PlayerDeath death)
        {
            Death = death;
            DeathsOnRecord = ReadDeaths?.Invoke() ?? -1;
        }
    }

    private static (PlayerDeaths Deaths, Players Players, Heard Hook) Deaths(RecordingEngine engine, bool withHook = true,
                                                                           IPlayerFlashlight? flashlight = null)
    {
        var corpses = new Corpses(new RecordingLog(), engine, engine, new Bodies(Ragdoll(engine, Body)));
        var players = new Players(new RecordingLog(), engine, engine, engine, NoButtons) { DropWeaponOnDeath = false };
        var hook = new Heard { ReadDeaths = () => players[Player].Deaths };
        var hooks = withHook ? new ListHooks<IPlayerDeathHook>(hook) : new ListHooks<IPlayerDeathHook>();
        return (new PlayerDeaths(new RecordingLog(), engine, corpses, players, engine, hooks,
                                 new DeathNotice(engine, engine, engine, new DamageInflictors()),
                                 engine, flashlight), players, hook);
    }

    // ---- IDeathCreditHook ----------------------------------------------------

    /// <summary>A credit hook that hands every death to one player.</summary>
    private sealed class CreditTo(EntityHandle to) : IDeathCreditHook
    {
        public EntityHandle Asked = EntityHandle.None;
        public EntityHandle Credit(EntityHandle player, EntityHandle attacker)
        {
            Asked = attacker;
            return to;
        }
    }

    /// <summary>A credit hook that throws.</summary>
    private sealed class Throws : IDeathCreditHook
    {
        public EntityHandle Credit(EntityHandle player, EntityHandle attacker) => throw new InvalidOperationException("broken mod");
    }

    private static readonly EntityHandle Third = new(9u);

    private static (PlayerDeaths Deaths, Players Players, Heard Hook) Credited(RecordingEngine engine, params IDeathCreditHook[] credits)
    {
        var corpses = new Corpses(new RecordingLog(), engine, engine, new Bodies(Ragdoll(engine, Body)));
        var players = new Players(new RecordingLog(), engine, engine, engine, NoButtons) { DropWeaponOnDeath = false };
        var hook = new Heard();
        var deaths = new PlayerDeaths(new RecordingLog(), engine, corpses, players, engine, new ListHooks<IPlayerDeathHook>(hook),
                                      new DeathNotice(engine, engine, engine, new DamageInflictors()), engine, null,
                                      new ListHooks<IDeathCreditHook>(credits));
        return (deaths, players, hook);
    }

    /// <summary>
    /// A credit hook's answer is the death's attacker for the frag, the notice and the death hooks; the death keeps the
    /// engine's attacker beside it (stock re-points only the scored copy, tf_player.cpp:11580).
    /// </summary>
    [Fact]
    public void A_credit_hooks_answer_is_the_frag_the_notice_and_the_death_hooks_attacker()
    {
        var engine = Dying();
        engine.Returns("GameEvents.EventCreate", new IntPtr(5))
              .Returns("GameEvents.EventFire", true)
              .ReturnsEachCall("Players.GetUserId", () => engine.Calls[^1].ArgAs<EntityHandle>(0) == Attacker ? 81 : 71);
        var credit = new CreditTo(Attacker);
        var (deaths, players, hook) = Credited(engine, credit);

        deaths.OnKilled(Player, EntityHandle.None);

        Assert.Equal(EntityHandle.None, credit.Asked);
        Assert.Equal(Attacker, hook.Death?.Attacker);
        Assert.Equal(EntityHandle.None, hook.Death?.FromEngine);
        Assert.Equal(1, players[Attacker].Kills);
        Assert.Contains(engine.AllOf("GameEvents.EventSetInt"), c => c.ArgAs<string>(1) == "attacker" && c.ArgAs<int>(2) == 81);
    }

    /// <summary>Two credit hooks compose in order: the second is handed the first's answer.</summary>
    [Fact]
    public void Two_credit_hooks_compose_in_order()
    {
        var first = new CreditTo(Third);
        var second = new CreditTo(Attacker);
        var (deaths, _, hook) = Credited(Dying(), first, second);

        deaths.OnKilled(Player, EntityHandle.None);

        Assert.Equal(Third, second.Asked);
        Assert.Equal(Attacker, hook.Death?.Attacker);
    }

    /// <summary>A credit hook that throws is passed over (as the rules' damage chain): the death goes on, the next hook answers.</summary>
    [Fact]
    public void A_throwing_credit_hook_does_not_stop_the_death()
    {
        var next = new CreditTo(Attacker);
        var (deaths, players, hook) = Credited(Dying(), new Throws(), next);

        deaths.OnKilled(Player, EntityHandle.None);

        Assert.Equal(EntityHandle.None, next.Asked);
        Assert.Equal(Attacker, hook.Death?.Attacker);
        Assert.Equal(1, players[Player].Deaths);
    }

    // ---- the flashlight ------------------------------------------------------

    /// <summary>A flashlight that is lit or not, recording what it was told and when.</summary>
    private sealed class Light(bool on, Func<int> deathsOnRecord) : IPlayerFlashlight
    {
        public bool On = on;
        public int TurnedOff;
        public int DeathsWhenTurnedOff = -1;
        public bool IsOn(EntityHandle player) => On;
        public void TurnOn(EntityHandle player) => On = true;
        public void TurnOff(EntityHandle player)
        {
            TurnedOff++;
            DeathsWhenTurnedOff = deathsOnRecord();
            On = false;
        }
    }

    [Fact]
    public void A_death_puts_a_lit_flashlight_out_after_the_death_is_on_the_record()
    {
        var engine = Dying();
        Players? players = null;
        var light = new Light(true, () => players![Player].Deaths);
        var (deaths, p, _) = Deaths(engine, flashlight: light);
        players = p;

        deaths.OnKilled(Player, Attacker);

        Assert.Equal(1, light.TurnedOff);
        Assert.Equal(1, light.DeathsWhenTurnedOff);
    }

    [Fact]
    public void A_death_leaves_an_unlit_flashlight_alone()
    {
        var engine = Dying();
        var light = new Light(false, () => 0);
        var (deaths, _, _) = Deaths(engine, flashlight: light);

        deaths.OnKilled(Player, Attacker);

        Assert.Equal(0, light.TurnedOff);
    }

    [Fact]
    public void Without_death_hooks_the_death_is_recorded_and_the_body_made_as_before()
    {
        var engine = Dying();
        var (deaths, players, hook) = Deaths(engine, withHook: false);

        deaths.OnKilled(Player, Attacker);

        Assert.Equal(1, players[Player].Deaths);                       // on the record
        Assert.Equal(1, engine.CountOf("Entities.Create"));             // the body made
        Assert.Null(hook.Death);                                        // and no hook was there to hear it
    }

    [Fact]
    public void A_death_hook_hears_who_died_where_and_the_body_they_left()
    {
        var engine = Dying();
        var (deaths, _, hook) = Deaths(engine);

        deaths.OnKilled(Player, Attacker);

        Assert.Equal(new PlayerDeath(Player, PlayerIndex, Attacker, DiedAt, Body), hook.Death);
    }

    [Fact]
    public void The_hook_runs_after_the_death_is_on_the_record()
    {
        var engine = Dying();
        var (deaths, _, hook) = Deaths(engine);

        deaths.OnKilled(Player, Attacker);

        Assert.Equal(1, hook.DeathsOnRecord);
    }

    [Fact]
    public void Where_they_died_is_read_before_the_body_is_made()
    {
        var engine = Dying();
        var (deaths, _, _) = Deaths(engine);

        deaths.OnKilled(Player, Attacker);

        // TWO reads before the body is created: this service's, and the one
        // Corpses.Make takes for the body itself. One would mean this service
        // read the origin only after the body (and any map logic it ran).
        var members = engine.Calls.Select(c => c.Member).ToList();
        int create = members.IndexOf("Entities.Create");
        Assert.True(create > 0, "no body was created: the stimulus did not reach Make");
        Assert.Equal(2, members.Take(create).Count(m => m == "Entities.GetOrigin"));
    }

    [Fact]
    public void The_wipe_of_the_inventory_runs_after_the_hooks_have_read_it()
    {
        var engine = Dying();
        var corpses = new Corpses(new RecordingLog(), engine, engine, new Bodies(Ragdoll(engine, Body)));
        var players = new Players(new RecordingLog(), engine, engine, engine, NoButtons) { DropWeaponOnDeath = false };
        var hook = new StripReader(() => engine.CountOf("Players.RemoveAllItems"));
        var deaths = new PlayerDeaths(new RecordingLog(), engine, corpses, players, engine,
                                      new ListHooks<IPlayerDeathHook>(hook),
                                      new DeathNotice(engine, engine, engine, new DamageInflictors()), engine);

        deaths.OnKilled(Player, Attacker);

        // The death's drops (stock's ammo pack, tf_player.cpp:12161) read the
        // weapons and the ammo while they are still the player's; the stock
        // wipe (RemoveAllItems(true), :12658) then takes them.
        Assert.Equal(0, hook.StripsAtHook);
        Assert.Equal(1, engine.CountOf("Players.RemoveAllItems"));
    }

    private sealed class StripReader(Func<int> read) : IPlayerDeathHook
    {
        public int StripsAtHook = -1;
        public void OnPlayerDied(PlayerDeath death) => StripsAtHook = read();
    }

    // ---- IRespawnGate -------------------------------------------------------

    private sealed class Gate(bool allow) : IRespawnGate
    {
        public int Asked;
        public int AskedIndex = -1;
        public bool MayRespawn(EntityHandle player, int entIndex)
        {
            Asked++;
            AskedIndex = entIndex;
            return allow;
        }
    }

    private sealed class ThrowingGate : IRespawnGate
    {
        public bool MayRespawn(EntityHandle player, int entIndex) => throw new InvalidOperationException("broken mod");
    }

    /// <summary>
    /// Dead past the delay and asking to come back (every button held): the
    /// moment the stock cycle respawns. Returns how many respawns reached the
    /// engine.
    /// </summary>
    private static int RespawnsAfterTheDelay(params IRespawnGate[] gates)
    {
        var engine = Fake();
        engine.Returns("Entities.IsValid", true);
        engine.Returns("Entities.GetIndex", PlayerIndex);
        engine.Returns("Players.IsAlive", false);

        var players = new Players(new RecordingLog(), engine, engine, engine, NoButtons,
                                  gates.Length == 0 ? null : new ListHooks<IRespawnGate>(gates))
        {
            DropWeaponOnDeath = false,   // the weapon is not this file's subject
        };

        players.OnKilled(Player, EntityHandle.None, now: 0f);
        players.Think(1f, _ => true);                       // starts watching
        players.Think(players.RespawnDelay + 1f, _ => true); // past the delay, asking

        return engine.Calls.Count(c => c.Member == "Players.Respawn");
    }

    [Fact]
    public void Without_gates_a_dead_player_respawns_as_before()
    {
        Assert.Equal(1, RespawnsAfterTheDelay());
    }

    [Fact]
    public void A_gate_that_allows_lets_the_player_respawn()
    {
        var gate = new Gate(allow: true);

        Assert.Equal(1, RespawnsAfterTheDelay(gate));
        Assert.Equal(PlayerIndex, gate.AskedIndex);
    }

    [Fact]
    public void A_gate_that_refuses_keeps_the_player_dead_however_long_they_ask()
    {
        var gate = new Gate(allow: false);

        Assert.Equal(0, RespawnsAfterTheDelay(gate));
        Assert.True(gate.Asked > 0, "the gate was never asked: the stimulus did not reach it");
    }

    [Fact]
    public void Any_refusal_vetoes_even_when_another_gate_allows()
    {
        Assert.Equal(0, RespawnsAfterTheDelay(new Gate(allow: true), new Gate(allow: false)));
    }

    [Fact]
    public void A_gate_that_throws_does_not_trap_the_player()
    {
        Assert.Equal(1, RespawnsAfterTheDelay(new ThrowingGate()));
    }

    // ---- the replace --------------------------------------------------------
    // Stock's m_hRagdoll rule (tf_player.cpp:15659-15666): the next death is
    // what retires the last one's body. There is no lifetime on the server —
    // the visible bound is the client's fade — so these are the only server
    // removals short of the cap and a round reset.

    [Fact]
    public void The_next_death_removes_the_players_earlier_body()
    {
        var engine = Dying();
        var corpses = new Corpses(new RecordingLog(), engine, engine,
                                  new Bodies(Ragdoll(engine, Body), Ragdoll(engine, SecondBody)));

        Assert.Equal(Body, corpses.Make(Player));

        engine.Returns("Entities.Create", SecondBody);
        Assert.Equal(SecondBody, corpses.Make(Player));

        bool removed = engine.Calls.Any(c => c.Member == "Entities.Remove" && Equals(c.Arg(0), Body));
        Assert.True(removed, "the new death takes the body the last one left");
    }

    [Fact]
    public void A_player_dying_twice_is_holding_one_body()
    {
        var engine = Dying();
        var corpses = new Corpses(new RecordingLog(), engine, engine,
                                  new Bodies(Ragdoll(engine, Body), Ragdoll(engine, SecondBody)));

        Assert.Equal(Body, corpses.Make(Player));

        engine.Returns("Entities.Create", SecondBody);
        corpses.Make(Player);

        Assert.Equal(1, corpses.Count);
    }

    [Fact]
    public void The_replace_leaves_an_already_gone_body_to_the_forget()
    {
        var engine = Dying();
        var corpses = new Corpses(new RecordingLog(), engine, engine,
                                  new Bodies(Ragdoll(engine, Body), Ragdoll(engine, SecondBody)));

        Assert.Equal(Body, corpses.Make(Player));

        // The first body's entity went (a round reset, a level change) between
        // the deaths: the replace has nothing to remove, and the cap's forget
        // is what drops the handle.
        engine.Returns("Entities.IsValid", false);
        engine.Returns("Entities.Create", SecondBody);
        corpses.Make(Player);

        bool removed = engine.Calls.Any(c => c.Member == "Entities.Remove" && Equals(c.Arg(0), Body));
        Assert.False(removed, "an already-gone body is not removed again");
        Assert.Equal(1, corpses.Count);
    }

    [Fact]
    public void A_kept_body_is_out_of_the_replace()
    {
        var engine = Dying();
        var corpses = new Corpses(new RecordingLog(), engine, engine,
                                  new Bodies(Ragdoll(engine, Body), Ragdoll(engine, SecondBody)));

        Assert.Equal(Body, corpses.Make(Player));
        Assert.True(corpses.Keep(Body));

        engine.Returns("Entities.Create", SecondBody);
        corpses.Make(Player);

        bool removed = engine.Calls.Any(c => c.Member == "Entities.Remove" && Equals(c.Arg(0), Body));
        Assert.False(removed, "a kept body stands however often its player dies again");
        Assert.Equal(1, corpses.Count);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_kept_body_is_out_of_the_sweep(bool keep, bool firstRemoved)
    {
        var engine = Dying();
        var corpses = new Corpses(new RecordingLog(), engine, engine, new Bodies(Ragdoll(engine, Body), Ragdoll(engine, SecondBody)))
        {
            Limit = 1,
        };

        Assert.Equal(Body, corpses.Make(Player));
        if (keep)
            Assert.True(corpses.Keep(Body));

        engine.Returns("Entities.Create", SecondBody);
        Assert.Equal(SecondBody, corpses.Make(Player));

        bool removed = engine.Calls.Any(c => c.Member == "Entities.Remove" && Equals(c.Arg(0), Body));
        Assert.Equal(firstRemoved, removed);
    }

    [Fact]
    public void Keeping_a_body_this_service_does_not_hold_is_refused()
    {
        var engine = Dying();
        var corpses = new Corpses(new RecordingLog(), engine, engine, new Bodies());

        Assert.False(corpses.Keep(Body));
    }
}
