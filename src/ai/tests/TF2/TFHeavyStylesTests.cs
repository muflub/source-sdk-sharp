using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Heavy's round 2 (round2.md §5 "Heavy", §6): the Fat Scout (the GRU to
/// travel, the shotgun to fight, the minigun as a last resort, the run when surrounded), the Boxer (melee at light classes,
/// the Steak for an ambush, nothing asked of the hands under its lock), and every Heavy's counter (an airborne blast jumper
/// first).
/// </summary>
public sealed class TFHeavyStylesTests
{
    private const int Minigun = TFHeavyTests.Minigun, Shotgun = TFHeavyTests.Shotgun, Lunchbox = TFHeavyTests.Lunchbox, Fists = TFHeavyTests.Fists;

    private static readonly ActorId Enemy = new(5, 0x4000_0001), Other = new(6, 0x4000_0001);
    private static readonly AiVector Mid = new(2048f, 256f, 0f);
    private static readonly int StepsPerSecond = (int)MathF.Round(1f / (DecideSchedule.Period * 0.015f));

    private static TFKitItem Item(TFLoadoutSlot slot, int defindex, string itemClass, int kind, params TFOwnKitAttribute[] attributes)
        => new(slot, defindex, itemClass, kind, [.. attributes]);

    /// <summary>The Fat Scout's kit: the Tomislav, the Shotgun, the GRU.</summary>
    private static TFHud FatKit(params TFMeter[] meters)
        => new([
            Item(TFLoadoutSlot.Primary, TFHeavyClass.Tomislav, TFHeavyClass.MinigunClass, Minigun),
            Item(TFLoadoutSlot.Secondary, TFHeavyClass.HeavyShotgun, "tf_weapon_shotgun", Shotgun),
            Item(TFLoadoutSlot.Melee, TFHeavyClass.Gru, "tf_weapon_fists", Fists, new TFOwnKitAttribute("mult_player_movespeed_active", 1.3f)),
        ], [.. meters], []);

    /// <summary>The Boxer's kit: the Minigun, the Buffalo Steak (lunchbox mode 2), the Killing Gloves of Boxing; the HUD's <paramref name="meters"/>.</summary>
    private static TFHud BoxerKit(params TFMeter[] meters)
        => new([
            Item(TFLoadoutSlot.Primary, 15, TFHeavyClass.MinigunClass, Minigun),
            Item(TFLoadoutSlot.Secondary, TFHeavyClass.Steak, TFHeavyClass.LunchboxClass, Lunchbox, new TFOwnKitAttribute(TFHeavyClass.ModeAttribute, TFHeavyClass.ModeSteak)),
            Item(TFLoadoutSlot.Melee, TFHeavyClass.Kgb, "tf_weapon_fists", Fists),
        ], [.. meters], []);

    private static readonly TFMeter Locked = new(TFHeavyMeters.SteakLock, 1f);

    private static SelfState Heavy(AiVector at, int health = 125, int reserve = 200, int weapon = Minigun, int clip = -1)
        => TFHeavyTests.Heavy(at, health, reserve, weapon, clip);

    private static (ActorId, AiVector, AiVector, int) At(float distance) => (Enemy, Mid + new AiVector(distance, 0f, 0f), AiVector.Zero, TFField.Blue);

    private static ActorFacts Drawn(ActorId id, AiVector at, TFClass cls, ActorConditions conditions = ActorConditions.None)
        => new(id, at, AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue, (int)cls, conditions);

    private static bool Selects(in IntentCommand c, int kind) => c.Action.Kind == ActionKind.SelectWeapon && c.Action.WeaponSlot == EngineBotSelf.ByKind + kind;

    // ------------------------------------------------------------------ the Fat Scout

    /// <summary>With nobody seen for a while the Fat Scout takes his GRU out to travel; Standard keeps the minigun.</summary>
    [Fact]
    public void AFatScoutInALullTakesTheGru()
    {
        bool TakesFists(string archetype, TFHud kit)
        {
            TFField f = TFHeavyTests.Pinned(archetype, kit);
            return Enumerable.Range(0, 4 * StepsPerSecond).Select(_ => f.Step(Heavy(Mid), TFField.Ctf())).Any(c => Selects(c, Fists));
        }

        Assert.Equal((true, false), (TakesFists(TFHeavyClass.FatScout, FatKit()), TakesFists(TFHeavyClass.Standard, FatKit())));
    }

    /// <summary>A target in sight 700 u off: the Fat Scout on his GRU takes the shotgun out; one 1,500 u off, past his draw reach, he keeps the GRU and walks on.</summary>
    [Fact]
    public void AFatScoutMeetsATargetNearWithHisShotgun()
    {
        IntentCommand[] Met(float distance)
        {
            TFField f = TFHeavyTests.Pinned(TFHeavyClass.FatScout, FatKit());
            return [.. Enumerable.Range(0, 6).Select(_ => f.Step(Heavy(Mid, weapon: Fists, clip: 0, reserve: 0), null, At(distance)))];
        }

        Assert.Contains(Met(700f), c => Selects(c, Shotgun));
        Assert.DoesNotContain(Met(1500f), c => c.Action.Kind == ActionKind.SelectWeapon);
    }

    /// <summary>
    /// The minigun is the Fat Scout's last resort: with his shotgun dry (clip and reserve) in a fight, or cornered under 35 % of
    /// his health, he takes it out. The control: a loaded shotgun at full health stays in hand. The share is of his own HUD's
    /// maximum: 40 health of a maximum the GRU drained to 50 is whole, and the shotgun stays (review r3hvy M2).
    /// </summary>
    [Fact]
    public void TheMinigunIsTheFatScoutsLastResort()
    {
        bool TakesTheMinigun(int health, int clip, int reserve, float max = -1f)
        {
            TFField f = TFHeavyTests.Pinned(TFHeavyClass.FatScout, max > 0f ? FatKit(new TFMeter(TFHeavyMeters.MaxHealth, max)) : FatKit(),
                                            feel: TFFeelSwitches.All with { Retreat = false });
            return Enumerable.Range(0, 6).Select(_ => f.Step(Heavy(Mid, health: health, weapon: Shotgun, clip: clip, reserve: reserve), null, At(400f)))
                             .Any(c => Selects(c, Minigun));
        }

        Assert.Equal((true, true, false), (TakesTheMinigun(125, 0, 0), TakesTheMinigun(40, 6, 32), TakesTheMinigun(125, 6, 32)));
        Assert.Equal((false, true), (TakesTheMinigun(40, 6, 32, max: 50f), TakesTheMinigun(15, 6, 32, max: 50f)));
    }

    /// <summary>
    /// Both guns dry in a fight (the shotgun, then the minigun taken out as the last resort): the Fat Scout takes his gloves and
    /// keeps them, where he swapped back to an empty gun each second (review r3hvy L5).
    /// </summary>
    [Fact]
    public void AFatScoutWithBothGunsDryKeepsHisGloves()
    {
        TFField f = TFHeavyTests.Pinned(TFHeavyClass.FatScout, FatKit(), feel: TFFeelSwitches.All with { Retreat = false });
        Assert.Contains(Enumerable.Range(0, 3).Select(_ => f.Step(Heavy(Mid, weapon: Shotgun, clip: 0, reserve: 0), null, At(400f))), c => Selects(c, Minigun));
        Assert.Contains(Enumerable.Range(0, 2 * StepsPerSecond).Select(_ => f.Step(Heavy(Mid, weapon: Minigun, reserve: 0), null, At(400f))), c => Selects(c, Fists));
        List<IntentCommand> after = [.. Enumerable.Range(0, 3 * StepsPerSecond).Select(_ => f.Step(Heavy(Mid, weapon: Fists, clip: 0, reserve: 0), null, At(400f)))];
        Assert.DoesNotContain(after, c => c.Action.Kind == ActionKind.SelectWeapon);
    }

    /// <summary>
    /// Cornered (under 35 % of his own maximum, a target 400 u off) with his minigun shown dry and his shotgun loaded, the Fat
    /// Scout keeps the shotgun: the last resort falls back to it, not to the gloves (review r3hvy-2 F1).
    /// </summary>
    [Fact]
    public void ACorneredFatScoutWithADryMinigunKeepsHisLoadedShotgun()
    {
        TFField f = TFHeavyTests.Pinned(TFHeavyClass.FatScout, FatKit(), feel: TFFeelSwitches.All with { Retreat = false });
        // The minigun in hand and dry: the HUD shows it so.
        for (int i = 0; i < 2; i++)
            f.Step(Heavy(Mid, weapon: Minigun, reserve: 0), null);
        List<IntentCommand> cornered = [.. Enumerable.Range(0, 2 * StepsPerSecond).Select(_ => f.Step(Heavy(Mid, health: 30, weapon: Shotgun, clip: 6, reserve: 32), null, At(400f)))];
        Assert.DoesNotContain(cornered, c => c.Action.Kind == ActionKind.SelectWeapon);
        Assert.Contains(cornered, c => c.Action.Kind == ActionKind.Fire);
    }

    /// <summary>
    /// A shotgun the HUD showed dry is taken out again in a lull 15 s on (a pack may have filled it), and not before: the dry
    /// flag no longer lasts the life.
    /// </summary>
    [Fact]
    public void ADryShotgunIsReadAgainInALull()
    {
        TFField f = TFHeavyTests.Pinned(TFHeavyClass.FatScout, FatKit());
        for (int i = 0; i < 2; i++)
            f.Step(Heavy(Mid, weapon: Shotgun, clip: 0, reserve: 0), null);
        List<IntentCommand> early = [.. Enumerable.Range(0, 10 * StepsPerSecond).Select(_ => f.Step(Heavy(Mid, weapon: Fists, clip: 0, reserve: 0), null))];
        Assert.DoesNotContain(early, c => Selects(c, Shotgun));
        List<IntentCommand> later = [.. Enumerable.Range(0, 8 * StepsPerSecond).Select(_ => f.Step(Heavy(Mid, weapon: Fists, clip: 0, reserve: 0), null))];
        Assert.Contains(later, c => Selects(c, Shotgun));
    }

    /// <summary>
    /// Two enemies in sight within 900 u on his way to the enemy's flag: the Fat Scout takes his GRU out and runs, for the health
    /// pack behind him (x 512, his side); facing one enemy he fights on with his shotgun.
    /// </summary>
    [Fact]
    public void ASurroundedFatScoutRunsOnHisGru()
    {
        (string Verdict, bool Fists, AiVector Goal) Seen(params ActorFacts[] enemies)
        {
            TFField f = TFHeavyTests.Pinned(TFHeavyClass.FatScout, FatKit());
            List<IntentCommand> all = [.. Enumerable.Range(0, 6).Select(_ => f.StepDrawn(Heavy(Mid, weapon: Shotgun, clip: 6, reserve: 32), TFField.Ctf(), enemies))];
            return (f.Decider.Doing.Verdict, all.Any(c => Selects(c, Fists)), f.Decider.Doing.Goal);
        }

        ActorFacts a = Drawn(Enemy, Mid + new AiVector(500f, 0f, 0f), TFClass.Soldier), b = Drawn(Other, Mid + new AiVector(600f, 64f, 0f), TFClass.Pyro);
        (string verdict, bool fists, AiVector goal) = Seen(a, b);
        Assert.Equal(("surrounded: running", true), (verdict, fists));
        // The field's health pack on his side (TFField's first pack).
        Assert.True(goal.DistanceTo(new AiVector(512f, 64f, 0f)) < 1f, $"goal {goal}");
        (string alone, bool fistsAlone, _) = Seen(a);
        Assert.NotEqual("surrounded: running", alone);
        Assert.False(fistsAlone);
    }

    /// <summary>
    /// The GRU's drain takes his maximum and his health with it (the field's Heavy has 125): at 46 health, his HUD's maximum
    /// drained to 50, he is not hurt and does not go to heal, with the skills' retreat rule on; at 46 of an undrained 125, or
    /// 30 of a drained 50, he goes.
    /// </summary>
    [Fact]
    public void ADrainedMaximumSendsTheFatScoutToNoHeal()
    {
        string Branch(int health, float max)
        {
            TFField f = TFHeavyTests.Pinned(TFHeavyClass.FatScout, FatKit(new TFMeter(TFHeavyMeters.MaxHealth, max)));
            for (int i = 0; i < 3; i++)
                f.Step(Heavy(Mid, health: health, weapon: Fists, clip: 0, reserve: 0), null);
            return f.Branch;
        }

        Assert.NotEqual(TFDecider.Survive, Branch(46, 50f));
        Assert.Equal((TFDecider.Survive, TFDecider.Survive), (Branch(46, 125f), Branch(30, 50f)));
    }

    /// <summary>
    /// With his shotgun the Fat Scout never steps away from a target 200 u off (east of him), where a Standard Heavy holding his
    /// shotgun backs off by the launcher's band (320 u); 600 u off the Fat Scout closes.
    /// </summary>
    [Fact]
    public void TheFatScoutsShotgunNeverBacksOff()
    {
        (List<IntentCommand> Moves, string Verdict) Fight(string archetype, float distance)
        {
            TFField f = TFHeavyTests.Pinned(archetype, FatKit());
            List<IntentCommand> all = [.. Enumerable.Range(0, 6).Select(_ => f.Step(Heavy(Mid, weapon: Shotgun, clip: 6, reserve: 32), null, At(distance)))];
            return (all, f.Decider.Doing.Verdict);
        }

        static bool Away(IntentCommand c) => c.Move.Kind != MoveKind.Hold && c.Move.Direction.X < -0.3f;
        Assert.DoesNotContain(Fight(TFHeavyClass.FatScout, 200f).Moves, Away);
        Assert.Contains(Fight(TFHeavyClass.Standard, 200f).Moves, Away);
        Assert.Equal("closing", Fight(TFHeavyClass.FatScout, 600f).Verdict);
    }

    // ------------------------------------------------------------------ the Boxer

    /// <summary>The Boxer with the minigun out takes his fists to a Scout 600 u off; for a Soldier there he keeps the minigun.</summary>
    [Fact]
    public void TheBoxerSwingsAtALightClass()
    {
        bool TakesFists(TFClass cls)
        {
            TFField f = TFHeavyTests.Pinned(TFHeavyClass.Boxer, BoxerKit());
            return Enumerable.Range(0, 6).Select(_ => f.StepDrawn(Heavy(Mid), null, Drawn(Enemy, Mid + new AiVector(600f, 0f, 0f), cls))).Any(c => Selects(c, Fists));
        }

        Assert.Equal((true, false), (TakesFists(TFClass.Scout), TakesFists(TFClass.Soldier)));
    }

    /// <summary>
    /// The Boxer with a dry minigun and a Soldier 600 u off (no swing at that range for a Soldier): he takes his fists and keeps
    /// them, where he took the empty minigun back each second (review r3hvy L5).
    /// </summary>
    [Fact]
    public void ABoxerWithADryMinigunKeepsHisFists()
    {
        TFField f = TFHeavyTests.Pinned(TFHeavyClass.Boxer, BoxerKit());
        ActorFacts soldier = Drawn(Enemy, Mid + new AiVector(600f, 0f, 0f), TFClass.Soldier);
        Assert.Contains(Enumerable.Range(0, 2 * StepsPerSecond).Select(_ => f.StepDrawn(Heavy(Mid, weapon: Minigun, reserve: 0), null, soldier)), c => Selects(c, Fists));
        List<IntentCommand> after = [.. Enumerable.Range(0, 3 * StepsPerSecond).Select(_ => f.StepDrawn(Heavy(Mid, weapon: Fists, clip: 0, reserve: 0), null, soldier))];
        Assert.DoesNotContain(after, c => Selects(c, Minigun));
    }

    /// <summary>The Boxer's steps with a target of <paramref name="cls"/> seen 700 u off and lost, then two quiet seconds.</summary>
    private static List<IntentCommand> LostThenQuiet(TFClass cls, TFHud kit, string archetype = TFHeavyClass.Boxer)
    {
        TFField f = TFHeavyTests.Pinned(archetype, kit);
        for (int i = 0; i < 2; i++)
            f.StepDrawn(Heavy(Mid, weapon: Fists, clip: 0, reserve: 0), null, Drawn(Enemy, Mid + new AiVector(700f, 0f, 0f), cls));
        return [.. Enumerable.Range(0, 2 * StepsPerSecond).Select(_ => f.Step(Heavy(Mid, weapon: Fists, clip: 0, reserve: 0), null))];
    }

    /// <summary>
    /// A Scout seen 700 u off and lost: once nobody has been in sight for 1.5 s the Boxer takes the Steak out for the ambush.
    /// Not for a Heavy believed there, and Standard with the same kit never eats a Steak.
    /// </summary>
    [Fact]
    public void TheBoxerEatsTheSteakForALightClassBelievedNear()
    {
        Assert.Contains(LostThenQuiet(TFClass.Scout, BoxerKit()), c => Selects(c, Lunchbox));
        Assert.DoesNotContain(LostThenQuiet(TFClass.HeavyWeapons, BoxerKit()), c => Selects(c, Lunchbox));
        Assert.DoesNotContain(LostThenQuiet(TFClass.Scout, BoxerKit(), TFHeavyClass.Standard), c => Selects(c, Lunchbox));
    }

    /// <summary>
    /// The Steak out with the Scout believed 500 u off (inside the 600 u that calls a Sandvich's eat off): the Boxer presses the
    /// eat (a tapped Fire) all the same, the ambush being the Steak's point (EatSafe's Steak arm, review r3hvy L4).
    /// </summary>
    [Fact]
    public void TheBoxerEatsTheSteakWithTheLightClassNear()
    {
        TFField f = TFHeavyTests.Pinned(TFHeavyClass.Boxer, BoxerKit());
        for (int i = 0; i < 2; i++)
            f.StepDrawn(Heavy(Mid, weapon: Fists, clip: 0, reserve: 0), null, Drawn(Enemy, Mid + new AiVector(500f, 0f, 0f), TFClass.Scout));
        List<IntentCommand> quiet = [.. Enumerable.Range(0, 2 * StepsPerSecond).Select(_ => f.Step(Heavy(Mid, weapon: Fists, clip: 0, reserve: 0), null))];
        Assert.Contains(quiet, c => Selects(c, Lunchbox));
        List<IntentCommand> eat = [.. Enumerable.Range(0, 3).Select(_ => f.Step(Heavy(Mid, weapon: Lunchbox, clip: -1, reserve: 1), null))];
        Assert.Contains(eat, c => (c.Action.Kind, c.Action.Style) == (ActionKind.Fire, FireStyle.Tap));
    }

    /// <summary>
    /// Under the Steak's lock (his own HUD) the Boxer asks the hands for no other weapon, a Soldier 900 u off in sight; without
    /// it he takes the minigun out for that Soldier.
    /// </summary>
    [Fact]
    public void UnderTheSteaksLockTheBoxerAsksForNoOtherWeapon()
    {
        List<IntentCommand> Seen(TFHud kit)
        {
            TFField f = TFHeavyTests.Pinned(TFHeavyClass.Boxer, kit);
            return [.. Enumerable.Range(0, 2 * StepsPerSecond).Select(_ => f.StepDrawn(Heavy(Mid, weapon: Fists, clip: 0, reserve: 0), null,
                                                                                         Drawn(Enemy, Mid + new AiVector(900f, 0f, 0f), TFClass.Soldier)))];
        }

        Assert.DoesNotContain(Seen(BoxerKit(Locked)), c => c.Action.Kind == ActionKind.SelectWeapon);
        Assert.Contains(Seen(BoxerKit()), c => Selects(c, Minigun));
    }

    /// <summary>
    /// Under the Steak the Boxer goes to heal only under 25 % of his health, with the skills' retreat rule on as in play
    /// (review r3hvy L2): at 30 % in a lull he stays; without the lock he goes; at 20 % under the lock he goes too.
    /// </summary>
    [Fact]
    public void UnderTheSteakTheBoxerRetreatsLater()
    {
        string Branch(TFHud kit, int health = 38)
        {
            TFField f = TFHeavyTests.Pinned(TFHeavyClass.Boxer, kit);
            for (int i = 0; i < 3; i++)
                f.Step(Heavy(Mid, health: health, weapon: Fists, clip: 0, reserve: 0), null);
            return f.Branch;
        }

        Assert.NotEqual(TFDecider.Survive, Branch(BoxerKit(Locked)));
        Assert.Equal((TFDecider.Survive, TFDecider.Survive), (Branch(BoxerKit()), Branch(BoxerKit(Locked), health: 25)));
    }

    // ------------------------------------------------------------------ the counters (round2.md §6)

    /// <summary>The first target of a Standard Heavy (or the general play's, <paramref name="general"/>) with <paramref name="sighted"/> in sight.</summary>
    private static ActorId FirstTarget(bool general, ObjectiveKnowledge? objectives, params ActorFacts[] sighted)
    {
        TFField f = general
            ? new TFField(weapons: TFHeavyTests.Weapons, plays: (d, c) => c == TFClass.HeavyWeapons ? new GeneralPlayForFact(d) : null) { Hud = TFHeavyTests.Kit() }
            : TFHeavyTests.Field();
        f.StepDrawn(Heavy(Mid), objectives, sighted);
        return f.Decider.Doing.Target;
    }

    /// <summary>
    /// Of two Soldiers ahead in his view, one grounded 800 u off and one thrown into the air by a blast a little further, the
    /// Heavy with the minigun takes the one in the air (hitscan meets him at once; the shared ConditionBonus asks the class's
    /// AirborneBonus); the general play takes the nearer, and so does the Heavy with his fists out, or with neither in the air.
    /// </summary>
    [Fact]
    public void EveryHeavyTakesTheBlastJumperInTheAir()
    {
        ActorFacts grounded = Drawn(Other, Mid + new AiVector(800f, -60f, 0f), TFClass.Soldier);
        ActorFacts flying = Drawn(Enemy, Mid + new AiVector(870f, 60f, 0f), TFClass.Soldier, ActorConditions.BlastAirborne);
        Assert.Equal((Enemy, Other, Other),
                     (FirstTarget(false, null, grounded, flying), FirstTarget(true, null, grounded, flying), FirstTarget(false, null, grounded, flying with { Conditions = ActorConditions.None })));
        TFField fists = TFHeavyTests.Field();
        fists.StepDrawn(Heavy(Mid, weapon: Fists, clip: 0, reserve: 0), null, grounded, flying);
        Assert.Equal(Other, fists.Decider.Doing.Target);
    }

    // ------------------------------------------------------------------ the draw

    /// <summary>The Fat Scout's and the Boxer's kits are the guide's (Tomislav, shotgun, GRU; minigun, Steak, KGB), and both draw at a low weight beside Standard's.</summary>
    [Fact]
    public void TheNewStylesNameTheirKitsAtALowWeight()
    {
        TFArchetypeTable t = TFHeavyClass.Archetypes();
        int[] Kit(string name) => [.. new[] { TFLoadoutSlot.Primary, TFLoadoutSlot.Secondary, TFLoadoutSlot.Melee }.Select(s => t.Named(name)!.Prefer(s)[0])];
        Assert.Equal([424, 11, 239], Kit(TFHeavyClass.FatScout));
        Assert.Equal([15, 311, 43], Kit(TFHeavyClass.Boxer));
        Assert.True(t.Named(TFHeavyClass.FatScout)!.Weight < t.Named(TFHeavyClass.Standard)!.Weight / 4f);
        Assert.True(t.Named(TFHeavyClass.Boxer)!.Weight < t.Named(TFHeavyClass.Standard)!.Weight / 4f);
    }

    /// <summary>The general play under the Heavy's class, the control of the counters.</summary>
    private sealed class GeneralPlayForFact(TFDecider d) : TFDecider.ClassPlay(d, TFClass.HeavyWeapons);
}
