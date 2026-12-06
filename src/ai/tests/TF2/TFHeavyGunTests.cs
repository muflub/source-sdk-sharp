using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using SourceSharp.Ai.Tests.Senses;
using SourceSharp.Abi;
using TF2.Server.Entities.Items;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Heavy's read of his own gun (review finding 3's measure): the HUD meter <c>heavy.aiming</c> from his own
/// TF_COND_AIMING, and the play's count of decides the gun was idle when the hands had asked for it spun.
/// </summary>
public sealed class TFHeavyGunTests
{
    private static readonly AiVector Mid = new(2048f, 256f, 0f);
    private static readonly ActorId Enemy = new(5, 0x4000_0001);

    private static List<TFMeter> Read(TFClass playerClass, bool aiming)
    {
        var bot = new EntityHandle(0x0001_0003u);
        ITFMapPlayers people = FakeEngine.Of<ITFMapPlayers>((m, a) => m.Name switch
        {
            "InCond" => aiming && (EntityHandle)a[0]! == bot && (TFCond)a[1]! == TFCond.Aiming,
            "MaxHealth" => (EntityHandle)a[0]! == bot ? 300 : 0,
            _ => throw FakeEngine.Unasked(m),
        });
        var into = new List<TFMeter>();
        new TFHeavyMeters(people).Read(bot, playerClass, into);
        return into;
    }

    /// <summary>A Heavy's HUD shows his own gun's spin as 1 or 0; another class's shows no such meter.</summary>
    [Fact]
    public void TheHeavysHudShowsHisOwnGunsSpin()
    {
        Assert.Equal([new TFMeter(TFHeavyMeters.Aiming, 1f), new TFMeter(TFHeavyMeters.SteakLock, 0f), new TFMeter(TFHeavyMeters.MaxHealth, 300f)],
                     Read(TFClass.HeavyWeapons, aiming: true));
        Assert.Equal(0f, Read(TFClass.HeavyWeapons, aiming: false)[0].Value);
        Assert.Empty(Read(TFClass.Soldier, aiming: true));
    }

    /// <summary>
    /// The TF2 server's lists compose with the Heavy's reader in them: the side registers it beside the Medic's (a second
    /// reader claiming the chain's interface stopped the server's load), and every reader in the chain has an order of its own.
    /// </summary>
    [Fact]
    public void TheHeavysReaderComposesBesideTheOthers()
    {
        var services = new ServiceContainer();
        IReadOnlyList<Type> registered = SideServices.Register(services, Side.Server,
            [.. typeof(global::TF2.Server.Player.TFServerActorFacts).Assembly.GetTypes(), .. typeof(SourceSharp.Ai.Server.AiBots).Assembly.GetTypes(), .. typeof(TFHeavyMeters).Assembly.GetTypes()]);
        Type[] readers = [.. registered.Where(t => t.IsClass && !t.IsAbstract && typeof(ITFHudMeters).IsAssignableFrom(t)).Distinct()];
        Assert.Contains(typeof(TFHeavyMeters), readers);
        Assert.Contains(typeof(TFMedigunMeters), readers);
        static int Order(Type t) => System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t) is IOrderedHook o ? o.HookOrder : 0;
        Assert.Equal(readers.Length, readers.Select(Order).Distinct().Count());
    }

    /// <summary>The play's (wanted spun, wanted but idle) decides over 10 decides at a target 600 u off, the HUD showing the gun at <paramref name="aiming"/>.</summary>
    private static (long Wanted, long Idle) Counted(float aiming)
    {
        TFHud kit = TFHeavyTests.Kit();
        TFField f = TFHeavyTests.Field(new TFHud(kit.Kit, [new TFMeter(TFHeavyMeters.Aiming, aiming)], []));
        for (int i = 0; i < 10; i++)
            // No objectives: a fight, not the run for the flag (where a target past the band is not fought).
            f.Step(TFHeavyTests.Heavy(Mid), null, (Enemy, Mid + new AiVector(600f, 0f, 0f), AiVector.Zero, TFField.Blue));
        List<KeyValuePair<string, long>> c = f.Decider.ClassCounters();
        return (c.Single(k => k.Key == "heavy.wanted_spun").Value, c.Single(k => k.Key == "heavy.wanted_idle").Value);
    }

    /// <summary>
    /// With a target 600 u off and the hands firing, every wanted decide whose HUD shows the gun idle is counted as idle; with
    /// the gun spinning none is. Both count the same wanted decides.
    /// </summary>
    [Fact]
    public void AnIdleGunTheHandsWantedSpunIsCounted()
    {
        (long wanted, long idle) = Counted(0f);
        Assert.True(wanted > 0, $"wanted decides {wanted}");
        Assert.Equal((wanted, wanted, 0L), (idle, Counted(1f).Wanted, Counted(1f).Idle));
    }

    /// <summary>
    /// A teammate standing in the line to an enemy 500 u off: the friend gate lets the trigger go, and the Heavy keeps the
    /// minigun's spin (an AltFire hold) where the general play holds nothing; both are counted as held for the teammate.
    /// </summary>
    [Fact]
    public void ATeammateInTheLineKeepsTheSpin()
    {
        (ActionKind, FireStyle) Held(TFField f)
        {
            var mate = new ActorFacts(new ActorId(4, 1), Mid + new AiVector(250f, 0f, 0f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Red);
            var enemy = new ActorFacts(Enemy, Mid + new AiVector(500f, 0f, 0f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue);
            IntentCommand last = default;
            for (int i = 0; i < 3; i++)
                last = f.StepDrawn(TFHeavyTests.Heavy(Mid), null, mate, enemy);
            Assert.Equal("held fire (teammate)", f.Decider.Doing.Verdict);
            return (last.Action.Kind, last.Action.Style);
        }

        TFField heavy = TFHeavyTests.Field();
        // A Hold: the applier presses the spin alone, whatever the view (a Spray AltFire would be a shot that waits).
        Assert.Equal((ActionKind.AltFire, FireStyle.Hold), Held(heavy));
        Assert.Contains(heavy.Decider.ClassCounters(), c => c.Key == "heavy.friend_holds" && c.Value > 0);
        var general = new TFField(weapons: TFHeavyTests.Weapons, plays: (d, c) => c == TFClass.HeavyWeapons ? new GeneralPlayForFact(d) : null) { Hud = TFHeavyTests.Kit() };
        Assert.Equal(ActionKind.None, Held(general).Item1);
    }

    /// <summary>The general play under the Heavy's class, the control of the friend gate's fact.</summary>
    private sealed class GeneralPlayForFact(TFDecider d) : TFDecider.ClassPlay(d, TFClass.HeavyWeapons);

    /// <summary>
    /// The spun gun firing at one enemy, its target gone and another in sight: the first decide at the new target sends the spin
    /// (a Hold, which the applier keeps down while the new Fire waits for the eye), the next fires. The control: the same
    /// target fired at all along is never sent the spin.
    /// </summary>
    [Fact]
    public void ASwitchOfTargetSendsTheSpinThenFires()
    {
        var other = new ActorId(6, 0x4000_0001);
        TFField f = TFHeavyTests.Field();
        for (int i = 0; i < 4; i++)
            f.Step(TFHeavyTests.Heavy(Mid), null, (Enemy, Mid + new AiVector(500f, 0f, 0f), AiVector.Zero, TFField.Blue));
        var there = (other, Mid + new AiVector(-450f, 0f, 0f), AiVector.Zero, TFField.Blue);
        IntentCommand first = f.Step(TFHeavyTests.Heavy(Mid), null, there), next = f.Step(TFHeavyTests.Heavy(Mid), null, there);
        Assert.Equal((ActionKind.AltFire, FireStyle.Hold, other), (first.Action.Kind, first.Action.Style, first.Look.Actor));
        Assert.Equal(ActionKind.Fire, next.Action.Kind);
        Assert.Contains(f.Decider.ClassCounters(), c => c.Key == "heavy.switch_holds" && c.Value == 1);

        TFField same = TFHeavyTests.Field();
        List<IntentCommand> all = [.. Enumerable.Range(0, 8).Select(_ => same.Step(TFHeavyTests.Heavy(Mid), null, (Enemy, Mid + new AiVector(500f, 0f, 0f), AiVector.Zero, TFField.Blue)))];
        Assert.DoesNotContain(all.Skip(1), c => c.Action.Kind == ActionKind.AltFire);
    }
}
