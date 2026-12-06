using SourceSharp.Abi;
using SourceSharp.Ai.TF2.Jump;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Paratrooper (round 2 §5; the subclass guide's): fires from its jumps' air, opens the chute over a target, picks
/// Scouts and Medics from range, keeps off Heavies; and the tallies every Soldier keeps for the harness.
/// </summary>
public sealed class TFSoldierParaTests
{
    private static readonly ActorId Enemy = new(5, 0x4000_0001), Other = new(6, 0x4000_0001);
    private const int Attack = (int)InputButtons.Attack, JumpKey = (int)InputButtons.Jump;

    /// <summary>The B.A.S.E. Jumper as the HUD has it live: a wielded secondary with a weapon kind of its own.</summary>
    private const int Parachute = 11;

    private static TFKitItem Item(TFLoadoutSlot slot, int defindex, string itemClass, int kind, params TFOwnKitAttribute[] attributes)
        => new(slot, defindex, itemClass, kind, [.. attributes]);

    private static readonly TFKitItem AirStrike = Item(TFLoadoutSlot.Primary, 1104, "tf_weapon_rocketlauncher_airstrike", TFField.Launcher),
                                      BaseJumper = Item(TFLoadoutSlot.Secondary, 1101, "tf_weapon_parachute", Parachute, new TFOwnKitAttribute("parachute_attribute", 1f)),
                                      Shovel = Item(TFLoadoutSlot.Melee, 6, "tf_weapon_shovel", TFField.Shovel);

    private static (TFField Field, TFJumpAdvice Book) Make(ulong seed, string archetype)
    {
        var book = new TFJumpAdvice();
        return (new TFField(seed: seed, tune: p => p with { GlanceRate = 0f }, jumps: book, pin: (TFClass.Soldier, archetype)) { Hud = new TFHud([AirStrike, BaseJumper, Shovel], [], []) }, book);
    }

    private static bool Begins(TFField f)
    {
        f.Step(TFField.Self(new AiVector(300f, 256f, 0f), velocity: new AiVector(240f, 0f, 0f)), TFField.Ctf());
        return f.Decider.RocketJumps == 1;
    }

    /// <summary>
    /// A Soldier playing <paramref name="archetype"/> with the Paratrooper's kit, its book answering every stretch with the
    /// default plan, the jump begun: pinned to the archetype, the first seed whose bot (its seed's role and way) runs east
    /// at the plan's start.
    /// </summary>
    private static (TFField Field, TFJumpAdvice Book) Jumped(string archetype)
    {
        foreach (int s in Enumerable.Range(1, 2000))
        {
            (TFField f, TFJumpAdvice book) = Make((ulong)s, archetype);
            if (Begins(f))
                return (f, book);
        }

        throw new InvalidOperationException($"no {archetype} seed begins the jump");
    }

    /// <summary>A bot pinned to <paramref name="archetype"/> (the Paratrooper is pin-only), not jumped.</summary>
    private static (TFField Field, TFJumpAdvice Book) As(string archetype) => Make(7, archetype);

    private static readonly AiVector Down = new(240f, 0f, -300f);

    /// <summary>In the jump's air past the apex at <paramref name="at"/>, an enemy Scout in sight at <paramref name="enemy"/> when given.</summary>
    private static void InTheAir(TFField f, AiVector at, AiVector? enemy)
    {
        if (f.Decider.Jumps is TFJumpAdvice book && book.Flight is null)
            book.Flight = new AirFlight(f.Bot, f.Decider.LastJump!);
        SelfState self = TFField.Self(at, velocity: Down) with { Flags = SelfFlags.Alive };
        if (enemy is { } e)
            f.StepDrawn(self, TFField.Ctf(), new ActorFacts(Enemy, e, default, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue, (int)TFClass.Scout));
        else
            f.Step(self, TFField.Ctf());
    }

    private static readonly AiVector Aloft = new(900f, 256f, 300f), BelowIt = new(1300f, 256f, 0f), LevelWithIt = new(1300f, 256f, 300f);

    /// <summary>A Paratrooper in its jump's air with a Scout in sight below holds the trigger, its look on him.</summary>
    [Fact]
    public void AParatrooperFiresFromTheAirAtATargetBelow()
    {
        (TFField f, TFJumpAdvice book) = Jumped(TFSoldierClass.Paratrooper);
        InTheAir(f, Aloft, BelowIt);
        AirAsk ask = Assert.IsType<AirAsk>(book.Hands[^1]);
        Assert.Equal(Attack, ask.Hold & Attack);
        Assert.True(ask.LookAt is { } p && p.Z < Aloft.Z - 200f && !ask.Planned, $"{ask.LookAt} {ask.Planned}");
    }

    /// <summary>The stock Soldier with the same kit in the same air asks no fire (the control).</summary>
    [Fact]
    public void AStockSoldierAsksNoFireInTheAir()
    {
        (TFField f, TFJumpAdvice book) = Jumped(TFSoldierClass.Stock);
        InTheAir(f, Aloft, BelowIt);
        Assert.True(book.Hands.Count == 0 || book.Hands[^1] is null || (book.Hands[^1]!.Hold & Attack) == 0);
    }

    /// <summary>A target level with the bot is no target below: no air fire.</summary>
    [Fact]
    public void AParatrooperDoesNotFireFromTheAirAtATargetLevelWithIt()
    {
        (TFField f, TFJumpAdvice book) = Jumped(TFSoldierClass.Paratrooper);
        InTheAir(f, Aloft, LevelWithIt);
        Assert.True(book.Hands.Count == 0 || book.Hands[^1] is null || (book.Hands[^1]!.Hold & Attack) == 0);
    }

    /// <summary>Over a level jump the chute opens past the apex with a target below; with none it stays shut (the general rule).</summary>
    [Fact]
    public void AParatrooperOpensTheChuteOverATargetOnALevelJump()
    {
        (TFField f, TFJumpAdvice book) = Jumped(TFSoldierClass.Paratrooper);
        InTheAir(f, Aloft, BelowIt);
        Assert.Equal(JumpKey, Assert.IsType<AirAsk>(book.Hands[^1]).Press & JumpKey);

        (TFField g, TFJumpAdvice none) = Jumped(TFSoldierClass.Paratrooper);
        InTheAir(g, Aloft, null);
        Assert.All(none.Hands, a => Assert.True(a is null || (a.Press & JumpKey) == 0));
    }

    // ------------------------------------------------------------------ on the ground

    private static readonly AiVector Mid = new(2048f, 256f, 0f);

    private static ActorFacts Foe(ActorId id, float x, TFClass cls, float y = 256f)
        => new(id, new AiVector(x, y, 0f), default, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue, (int)cls);

    /// <summary>The target of a bot of <paramref name="archetype"/> with a <paramref name="far"/> 1,000 u off and a <paramref name="near"/> 700 u off in sight.</summary>
    private static ActorId Target(string archetype, TFClass far, TFClass near)
    {
        (TFField f, _) = As(archetype);
        for (int n = 0; n < 3; n++)
            f.StepDrawn(TFField.Self(Mid, clip: 4), TFField.Ctf(), Foe(Enemy, 3048f, far), Foe(Other, 2748f, near, 300f));
        return f.Decider.Doing.Target;
    }

    /// <summary>A Scout 1,000 u off and a Soldier 700 u off: the Paratrooper picks the Scout; the stock Soldier the nearer Soldier.</summary>
    [Fact]
    public void AParatrooperPicksAFarScoutOverANearerSoldier()
        => Assert.Equal((Enemy, Other), (Target(TFSoldierClass.Paratrooper, TFClass.Scout, TFClass.Soldier), Target(TFSoldierClass.Stock, TFClass.Scout, TFClass.Soldier)));

    /// <summary>A Soldier 1,000 u off and a Heavy 700 u off: the Paratrooper keeps off the Heavy for the Soldier; the stock Soldier takes the nearer Heavy.</summary>
    [Fact]
    public void AParatrooperPassesANearerHeavyForASoldier()
        => Assert.Equal((Enemy, Other), (Target(TFSoldierClass.Paratrooper, TFClass.Soldier, TFClass.HeavyWeapons), Target(TFSoldierClass.Stock, TFClass.Soldier, TFClass.HeavyWeapons)));

    /// <summary>A Heavy in sight 800 u off: the Paratrooper backs off him; a Soldier at the same range is held at (its band, 600 to 1,400).</summary>
    [Fact]
    public void AParatrooperBacksOffAHeavyNear()
    {
        string Verdict(TFClass cls)
        {
            (TFField f, _) = As(TFSoldierClass.Paratrooper);
            for (int n = 0; n < 3; n++)
                f.StepDrawn(TFField.Self(Mid, clip: 4), null, Foe(Enemy, 2848f, cls));
            return f.Decider.Doing.Verdict;
        }

        Assert.Equal(("backing off", "holding range"), (Verdict(TFClass.HeavyWeapons), Verdict(TFClass.Soldier)));
    }

    /// <summary>
    /// A Paratrooper (no gun: its secondary is the B.A.S.E. Jumper) with an enemy at point blank (100 u at 75 health: a blast of
    /// about 73 would not leave him alive by the margin) takes its shovel out, never the parachute as if it were a shotgun (the
    /// review's C4).
    /// </summary>
    [Fact]
    public void AtPointBlankAParatrooperTakesItsShovelNotItsParachute()
    {
        (TFField f, _) = As(TFSoldierClass.Paratrooper);
        IntentCommand i = default;
        for (int n = 0; n < 6 && i.Action.Kind != ActionKind.SelectWeapon; n++)
            i = f.StepDrawn(TFField.Self(Mid, health: 75, clip: 4), TFField.Ctf(), Foe(Enemy, 2148f, TFClass.Soldier));
        Assert.Equal((ActionKind.SelectWeapon, SourceSharp.Ai.Server.EngineBotSelf.ByKind + TFField.Shovel), (i.Action.Kind, i.Action.WeaponSlot));
    }

    private static long Counter(TFField f, string name) => f.Decider.ClassCounters().Single(c => c.Key == name).Value;

    /// <summary>A death is tallied once by the enemy last fought, however many decides the bot lies dead; a second life's death again.</summary>
    [Fact]
    public void ADeathIsTalliedOnceByTheEnemyLastFought()
    {
        (TFField f, _) = As(TFSoldierClass.Stock);
        SelfState dead = TFField.Self(Mid) with { Flags = SelfFlags.None };
        f.StepDrawn(TFField.Self(Mid, clip: 4), TFField.Ctf(), Foe(Enemy, 2848f, TFClass.Scout));
        f.StepDrawn(TFField.Self(Mid, clip: 4), TFField.Ctf(), Foe(Enemy, 2848f, TFClass.Scout));
        for (int n = 0; n < 5; n++)
            f.Step(dead, TFField.Ctf());
        Assert.Equal(1L, Counter(f, "soldier.deaths_facing_scout"));
        f.StepDrawn(TFField.Self(Mid, clip: 4), TFField.Ctf(), Foe(Enemy, 2848f, TFClass.Scout));
        for (int n = 0; n < 5; n++)
            f.Step(dead, TFField.Ctf());
        Assert.Equal(2L, Counter(f, "soldier.deaths_facing_scout"));
    }

    /// <summary>The tallies: decides with a target in sight, and those spent above it by 64 u or more.</summary>
    [Fact]
    public void TheDecidesAboveTheTargetAreTallied()
    {
        (TFField f, _) = As(TFSoldierClass.Stock);
        for (int n = 0; n < 3; n++)
            f.StepDrawn(TFField.Self(Mid with { Z = 200f }, clip: 4), TFField.Ctf(), Foe(Enemy, 2848f, TFClass.Soldier));
        f.StepDrawn(TFField.Self(Mid, clip: 4), TFField.Ctf(), Foe(Enemy, 2848f, TFClass.Soldier));
        Assert.Equal((4L, 3L), (Counter(f, "soldier.target_decides"), Counter(f, "soldier.above_decides")));
    }
}
