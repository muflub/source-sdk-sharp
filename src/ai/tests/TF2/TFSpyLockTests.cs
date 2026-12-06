using System.Collections.Immutable;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Spy-against-Spy lock (review r3-spy-2): two Spies of opposite teams, each disguised as the other's team, touch, each
/// unmasks the other, and each takes the other for its victim. Neither is behind the other and neither was hurt, so both
/// held the knife and stood face to face. A touch is felt both ways: the cover is blown to that victim, and the Spy stabs at
/// once in reach, as stock's exposed Spy does (tf_bot_spy_attack.cpp:242-245).
/// </summary>
public sealed class TFSpyLockTests
{
    private static readonly AiVector Mid = new(2048f, 256f, 0f);

    private static TFHud Hud()
        => new([new TFKitItem(TFLoadoutSlot.Secondary, 24, "tf_weapon_revolver", TFField.Shotgun, []),
                new TFKitItem(TFLoadoutSlot.Melee, 4, "tf_weapon_knife", TFField.Shovel, [])],
               [new TFMeter(TFSpyMeters.CloakMeter, 0f), new TFMeter(TFSpyMeters.Disguised, 1f), new TFMeter(TFSpyMeters.Disguising, 0f),
                new TFMeter(TFSpyMeters.Cloaked, 0f), new TFMeter(TFSpyMeters.Feign, 0f)], []);

    private static SelfState Spy(AiVector at) => TFField.Self(at, health: 125, clip: 6, reserve: 24, weapon: TFField.Shovel, playerClass: TFClass.Spy);

    /// <summary>The other Spy, drawn as a RED Medic (the bot's own team) at <paramref name="away"/> along +x, facing the bot.</summary>
    private static ActorFacts Other(float away)
        => new(ActorId.Alias(7, 1), Mid + new AiVector(away, 0f, 0f), AiVector.Zero, TFField.Shotgun, ActorActivity.None, 1f, TFField.Red,
               (int)TFClass.Medic, NameSlot: 7, Facing: new AiAngles(0f, 180f, 0f));

    /// <summary>Two seconds of decides after the other is seen (and bumped, when <paramref name="bumped"/>): whether the Spy swings.</summary>
    private static bool Swings(float away, bool bumped, bool? spyTouch = true)
    {
        // A null switch is the field's default feel, the layer as shipped.
        var f = spyTouch is { } touch ? new TFField(feel: TFFeelSwitches.All with { SpyTouch = touch }) { Hud = Hud() } : new TFField { Hud = Hud() };
        ActorFacts other = Other(away);
        var tick = new Tick(f.Tick + 1);
        f.StepHearing(Spy(Mid), TFField.Ctf(), bumped
            ? [AiEvent.SightGained(f.Bot, tick, other.Id, other.Origin, default, 1f), AiEvent.Bumped(f.Bot, tick, other.Id, other.Origin)]
            : [AiEvent.SightGained(f.Bot, tick, other.Id, other.Origin, default, 1f)], other);
        bool swung = false;
        for (int n = 0; n < 22; n++)
            swung |= f.StepDrawn(Spy(Mid), TFField.Ctf(), other).Action.Kind == ActionKind.Fire;
        return swung;
    }

    /// <summary>
    /// Bumped, face to face at 48 u, the Spy stabs (the lock broken by the fight stock's exposed Spy picks). The controls: the
    /// same disguise unmarked is no target and gets no swing; unmasked 200 u off, the bodies never met, and the Spy keeps its
    /// cover and its knife's patience (it is not in reach to swing at all).
    /// </summary>
    [Theory]
    [InlineData(48f, true, true)]
    [InlineData(48f, false, false)]
    [InlineData(200f, true, false)]
    public void ASpyWhoTouchedItsVictimStabsAtOnce(float away, bool bumped, bool swings)
        => Assert.Equal(swings, Swings(away, bumped));

    /// <summary>ai_tf_feel_spytouch 0 (the A/B's off arm) and the touched Spy keeps its cover and its knife's patience, as before the fix.</summary>
    [Fact]
    public void WithTheSpyTouchSwitchOffTheTouchedSpyHoldsItsKnife() => Assert.False(Swings(48f, bumped: true, spyTouch: false));

    /// <summary>
    /// As shipped (<c>ai_tf_feel_spytouch</c> 0, batch 14's ruling: stock has no such rule, and on it cost the Spy kills and
    /// backstabs), a touched unmasked victim does not blow the Spy's cover: bumped face to face at 48 u it holds its knife.
    /// </summary>
    [Fact]
    public void ByDefaultATouchedUnmaskedVictimDoesNotBlowTheSpysCover() => Assert.False(Swings(48f, bumped: true, spyTouch: null));

    /// <summary>
    /// The cover is blown only to a victim in touch: unmasked 200 u off, the bodies never met, so the Spy keeps its cover and
    /// its knife, and draws no revolver (a found-out Spy past 120 u would). The positive arm, a Spy found out drawing the
    /// revolver, is TFSpyTests.ADisguisedSpyHoldsTheRevolversFire's control.
    /// </summary>
    [Fact]
    public void AnUnmaskedVictimOutOfTouchBlowsNoCover()
    {
        var f = new TFField { Hud = Hud() };
        ActorFacts far = Other(200f);
        var tick = new Tick(f.Tick + 1);
        f.StepHearing(Spy(Mid), TFField.Ctf(), [AiEvent.SightGained(f.Bot, tick, far.Id, far.Origin, default, 1f), AiEvent.Bumped(f.Bot, tick, far.Id, far.Origin)], far);
        bool revolver = false;
        for (int n = 0; n < 22; n++)
        {
            IntentCommand i = f.StepDrawn(Spy(Mid), TFField.Ctf(), far);
            revolver |= i.Action.Kind == ActionKind.SelectWeapon && i.Action.WeaponSlot == SourceSharp.Ai.Server.EngineBotSelf.ByKind + TFField.Shotgun;
        }

        Assert.Equal(far.Id, f.Decider.Doing.Target);
        Assert.False(revolver);
    }

    /// <summary>
    /// The stalled seconds are counted (spy.stall_s), so a batch can show a lock: a Spy held 100 u from an unmasked victim it
    /// cannot reach (both still) stalls; one in touch, with the touch rule on (<c>ai_tf_feel_spytouch 1</c>), stabs at once
    /// and stalls none.
    /// </summary>
    [Theory]
    [InlineData(100f, true)]
    [InlineData(48f, false)]
    public void TheStalledSecondsAreCounted(float away, bool stalls)
    {
        var f = new TFField(feel: TFFeelSwitches.All with { SpyTouch = true }) { Hud = Hud() };
        ActorFacts other = Other(away);
        var tick = new Tick(f.Tick + 1);
        f.StepHearing(Spy(Mid), TFField.Ctf(), [AiEvent.SightGained(f.Bot, tick, other.Id, other.Origin, default, 1f), AiEvent.Bumped(f.Bot, tick, other.Id, other.Origin)], other);
        for (int n = 0; n < 60; n++)
            f.StepDrawn(Spy(Mid), TFField.Ctf(), other);
        Assert.Equal(stalls, f.Decider.ClassCounters().Single(c => c.Key == "spy.stall_s").Value > 0);
    }
}
