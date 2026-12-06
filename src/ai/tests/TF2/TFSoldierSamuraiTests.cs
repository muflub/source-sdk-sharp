using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Soldierai (round 2 §5): the katana up close, against a katana, kept out until it kills or the toll is affordable, and
/// the Concheror for its heal on hit.
/// </summary>
public sealed class TFSoldierSamuraiTests
{
    private static readonly ActorId Enemy = new(5, 0x4000_0001);
    private static readonly AiVector Mid = new(2048f, 256f, 0f);
    private const int Katana = 9, Conch = 50;

    private static readonly WeaponKnowledge Weapons = new([
        .. TFField.Weapons.All,
        new WeaponFacts(Katana, TFDecider.KatanaClass, 0, 0.8f, 0f, false, false, 0f),
        new WeaponFacts(Conch, "tf_weapon_buff_item", 0, 0.5f, 0f, false, false, 0f),
    ]);

    private static TFKitItem Item(TFLoadoutSlot slot, int defindex, string itemClass, int kind, params TFOwnKitAttribute[] attributes)
        => new(slot, defindex, itemClass, kind, [.. attributes]);

    private static readonly TFKitItem BlackBox = Item(TFLoadoutSlot.Primary, 228, "tf_weapon_rocketlauncher", TFField.Launcher),
                                      Concheror = Item(TFLoadoutSlot.Secondary, TFDecider.ConcherorDefindex, "tf_weapon_buff_item", Conch),
                                      HalfZatoichi = Item(TFLoadoutSlot.Melee, 357, TFDecider.KatanaClass, Katana, new TFOwnKitAttribute(TFDecider.HonorBoundAttribute, 1f));

    private static ulong SeedOf(string archetype)
        => (ulong)Enumerable.Range(1, 20000).First(s => TFSoldierClass.Archetypes().Draw((ulong)s)!.Name == archetype);

    private static TFField As(string archetype, float rage = 0f)
        => new(seed: SeedOf(archetype), weapons: Weapons, tune: p => p with { GlanceRate = 0f })
        {
            Hud = new TFHud([BlackBox, Concheror, HalfZatoichi], [new TFMeter(TFSoldierMeters.Rage, rage)], []),
        };

    private static bool Selects(in IntentCommand i, int kind) => i.Action.Kind == ActionKind.SelectWeapon && i.Action.WeaponSlot == EngineBotSelf.ByKind + kind;

    private static ActorFacts Foe(float distance, int weapon = TFField.Launcher)
        => new(Enemy, Mid + new AiVector(distance, 0f, 0f), default, weapon, ActorActivity.None, 1f, TFField.Blue, (int)TFClass.Soldier);

    /// <summary>The decides until the first weapon select, or the last decide.</summary>
    private static IntentCommand FirstSelect(TFField f, SelfState self, params ActorFacts[] sighted)
    {
        IntentCommand i = default;
        for (int n = 0; n < 12 && i.Action.Kind != ActionKind.SelectWeapon; n++)
            i = f.StepDrawn(self, TFField.Ctf(), sighted);
        return i;
    }

    /// <summary>A target 190 u off, the launcher loaded: the Soldierai draws the katana; the stock Soldier does not (past its own blast).</summary>
    [Fact]
    public void TheSoldieraiDrawsTheKatanaUpClose()
    {
        Assert.True(Selects(FirstSelect(As(TFSoldierClass.Soldierai), TFField.Self(Mid, clip: 3), Foe(190f)), Katana));
        Assert.False(Selects(FirstSelect(As(TFSoldierClass.Stock), TFField.Self(Mid, clip: 3), Foe(190f)), Katana));
    }

    /// <summary>An enemy 500 u off with a katana in his hands: the katana comes out to meet him; one with a launcher at 500 u gets rockets.</summary>
    [Fact]
    public void AKatanaIsAnsweredWithTheKatana()
    {
        Assert.True(Selects(FirstSelect(As(TFSoldierClass.Soldierai), TFField.Self(Mid, clip: 3), Foe(500f, Katana)), Katana));
        Assert.False(Selects(FirstSelect(As(TFSoldierClass.Soldierai), TFField.Self(Mid, clip: 3), Foe(500f)), Katana));
    }

    /// <summary>The blade out with no kill and the target gone to 900 u: with 120 health it stays out (the toll and the floor); with 180 the launcher comes back.</summary>
    [Fact]
    public void TheBladeStaysOutUnpaidUnlessTheTollIsAffordable()
    {
        IntentCommand Out(int health)
        {
            var f = As(TFSoldierClass.Soldierai);
            FirstSelect(f, TFField.Self(Mid, clip: 3, health: health), Foe(190f));
            return FirstSelect(f, TFField.Self(Mid, clip: 3, health: health, weapon: Katana), Foe(900f));
        }

        Assert.Equal(ActionKind.None, Out(120).Action.Kind);
        Assert.True(Selects(Out(180), TFField.Launcher), $"{Out(180).Action}");
    }

    /// <summary>In a lull with the blade out and no kill: with 120 health it stays out; with 180 the launcher comes back (the toll paid).</summary>
    [Fact]
    public void InALullTheBladeStaysOutUnpaidUnlessTheTollIsAffordable()
    {
        IntentCommand Lull(int health)
        {
            var f = As(TFSoldierClass.Soldierai);
            FirstSelect(f, TFField.Self(Mid, clip: 3, health: health), Foe(190f));
            return FirstSelect(f, TFField.Self(Mid, clip: 3, health: health, weapon: Katana));
        }

        Assert.Equal(ActionKind.None, Lull(120).Action.Kind);
        Assert.True(Selects(Lull(180), TFField.Launcher), $"{Lull(180).Action}");
    }

    /// <summary>One decide with the bot's own kill of the enemy in the kill feed, the katana in hand and the enemy 100 u off.</summary>
    private static void KillWithTheBladeOut(TFField f, int health)
        => f.StepHearing(TFField.Self(Mid, clip: 3, health: health, weapon: Katana), TFField.Ctf(),
                         [AiEvent.KillFeed(f.Bot, new Tick(f.Tick + DecideSchedule.Period), Enemy, f.Bot)]);

    /// <summary>
    /// A kill by the blade pays its toll: in the lull after it, at 120 health, the launcher comes back. Then the blade comes into
    /// the hands again (any way: here the HUD says so, as after the general melee swap) and has not killed: at 120 health it stays
    /// (the review's C6: the stamp was set only by the Soldierai's own draw, so the old kill read as paid).
    /// </summary>
    [Fact]
    public void TheBladesStampIsSetWheneverItComesOutAndOnlyItsOwnKillPays()
    {
        var f = As(TFSoldierClass.Soldierai);
        for (int n = 0; n < 12; n++)
            f.StepDrawn(TFField.Self(Mid, clip: 3, health: 120, weapon: Katana), TFField.Ctf(), Foe(100f));
        KillWithTheBladeOut(f, 120);
        Assert.True(Selects(FirstSelect(f, TFField.Self(Mid, clip: 3, health: 120, weapon: Katana)), TFField.Launcher), "a kill with the blade pays");
        for (int n = 0; n < 3; n++)
            f.Step(TFField.Self(Mid, clip: 3, health: 120), TFField.Ctf());
        IntentCommand again = FirstSelect(f, TFField.Self(Mid, clip: 3, health: 120, weapon: Katana));
        Assert.Equal(ActionKind.None, again.Action.Kind);
    }

    /// <summary>
    /// A class changed alive resets the blade's stamp as a death does, though it tallies no death (the Fable review of r5med, third round,
    /// finding 4): the blade's kill paid, the Soldier is a Medic alive for three decides and a Soldier again with the blade in hand, and at
    /// 120 health it stays out (its old kill does not pay again).
    /// </summary>
    [Fact]
    public void AClassChangedAliveResetsTheBladesStamp()
    {
        var f = As(TFSoldierClass.Soldierai);
        for (int n = 0; n < 12; n++)
            f.StepDrawn(TFField.Self(Mid, clip: 3, health: 120, weapon: Katana), TFField.Ctf(), Foe(100f));
        KillWithTheBladeOut(f, 120);
        for (int n = 0; n < 3; n++)
            f.Step(TFField.Self(Mid, clip: 3, health: 120, weapon: Katana, playerClass: TFClass.Medic), TFField.Ctf());
        IntentCommand again = FirstSelect(f, TFField.Self(Mid, clip: 3, health: 120, weapon: Katana));
        Assert.Equal(ActionKind.None, again.Action.Kind);
    }

    /// <summary>A kill in the blade's first half second (its deploy: a rocket fired before the switch) is not the blade's: at 120 health it stays out.</summary>
    [Fact]
    public void AKillBeforeTheBladeIsReadyIsNotItsOwn()
    {
        var f = As(TFSoldierClass.Soldierai);
        f.StepDrawn(TFField.Self(Mid, clip: 3, health: 120), TFField.Ctf(), Foe(100f));
        f.StepDrawn(TFField.Self(Mid, clip: 3, health: 120, weapon: Katana), TFField.Ctf(), Foe(100f));
        KillWithTheBladeOut(f, 120);
        Assert.Equal(ActionKind.None, FirstSelect(f, TFField.Self(Mid, clip: 3, health: 120, weapon: Katana)).Action.Kind);
    }

    /// <summary>A full Concheror with no teammate near: popped when hurt in a fight, held at full health (the banner's general rule wants a teammate).</summary>
    [Fact]
    public void TheConcherorIsPoppedHurtWithNoTeammate()
    {
        Assert.True(Selects(FirstSelect(As(TFSoldierClass.Soldierai, 100f), TFField.Self(Mid, clip: 3, health: 100), Foe(800f)), Conch));
        Assert.False(Selects(FirstSelect(As(TFSoldierClass.Soldierai, 100f), TFField.Self(Mid, clip: 3, health: 200), Foe(800f)), Conch));
    }
}
