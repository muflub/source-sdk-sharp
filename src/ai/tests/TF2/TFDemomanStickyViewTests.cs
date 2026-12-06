using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Player;
using TF2.Shared;
using Xunit;
using static SourceSharp.Ai.Tests.TF2.TFDemomanTests;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// What a Demoman knows of his own stickies (the user, 2026-11-26: "a Demoman bot should know where all his own stickies
/// are from when he launched them"): every one the game keys to him as its owner, wherever it is; another player's only
/// by sight; one gone from the game is forgotten.
/// </summary>
public sealed class TFDemomanStickyViewTests
{
    /// <summary>A sticky is known to its owner wherever it is; no other projectile is, and nobody's to anyone but him.</summary>
    [Fact]
    public void OnlyAStickyIsKnownToItsOwnerWhereverItIs()
    {
        Assert.Equal(7, TFBotGameView.KnownTo(TFThingType.Sticky, 7));
        Assert.Equal(0, TFBotGameView.KnownTo(TFThingType.Pipe, 7));
        Assert.Equal(0, TFBotGameView.KnownTo(TFThingType.Rocket, 7));
    }

    private static ActorFacts EnemyAt(AiVector at) => Drawn(Enemy, at, TFField.Blue);

    /// <summary>
    /// Decides with <paramref name="stickies"/> in the view for 20 decides (armed by then), then <paramref name="after"/>, an
    /// enemy standing at the first one's place all along after the first decide: whether any decide detonates.
    /// </summary>
    private static bool DetonatesAt(ThingFacts[] stickies, ThingFacts[] after)
    {
        TFField f = Demo();
        AiVector spot = stickies[0].Origin;
        f.StepDrawn(Self(Mid, Stickies, 8), null);
        for (int n = 0; n < 20; n++)
            f.StepSeeing(Self(Mid, Stickies, 7), null, stickies);
        for (int n = 0; n < 30; n++)
        {
            IntentCommand i = f.StepSeeing(Self(Mid, Stickies, 7), null, after, null, EnemyAt(spot + new AiVector(0f, 60f, 0f)));
            if (i.Action.Kind == ActionKind.Ability && f.Decider.ClassCounters().Single(p => p.Key == TFDemomanClass.Detonations).Value > 0)
                return true;
        }

        return false;
    }

    private static readonly AiVector Spot = Mid + new AiVector(400f, 0f, 0f);

    /// <summary>The control: his own sticky, still out, with an enemy by it, is detonated.</summary>
    [Fact]
    public void HisStickyStillOutIsDetonatedOn() => Assert.True(DetonatesAt([Own(77, Spot)], [Own(77, Spot)]));

    /// <summary>His sticky gone from the game (detonated, shot, fizzled) is forgotten: an enemy where it lay is no reason to detonate.</summary>
    [Fact]
    public void HisStickyGoneIsForgotten() => Assert.False(DetonatesAt([Own(77, Spot)], []));

    /// <summary>A teammate's sticky, in sight with an enemy by it, is not his: nothing is detonated.</summary>
    [Fact]
    public void ATeammatesStickyIsNotHis()
    {
        ThingFacts mates = Sticky(78, Spot, TFField.Red, owner: 4);
        Assert.False(DetonatesAt([mates], [mates]));
    }

    /// <summary>
    /// He looks for an enemy by his armed stickies as stock's tactical monitor does, every 0.3 to 1.0 s
    /// (tf_bot_tactical_monitor.cpp:60), not every decide: over twenty seeds the decides from an enemy's arrival by an armed
    /// sticky to the detonation spread over that window, some past three decides, none past a second's worth.
    /// </summary>
    [Fact]
    public void HeLooksForAnEnemyByHisStickiesAsStocksMonitorDoes()
    {
        var waits = new List<int>();
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var f = new TFField(seed: seed, weapons: Weapons) { Hud = StockKit() };
            for (int n = 0; n < 20; n++)
                f.StepSeeing(Self(Mid, Stickies, 7), null, [Own(77, Spot)]);
            for (int n = 0; n < 30; n++)
            {
                f.StepSeeing(Self(Mid, Stickies, 7), null, [Own(77, Spot)], null, EnemyAt(Spot + new AiVector(0f, 60f, 0f)));
                if (f.Decider.ClassCounters().Single(p => p.Key == TFDemomanClass.Detonations).Value > 0)
                {
                    waits.Add(n);
                    break;
                }
            }
        }

        float decide = DecideSchedule.Period * 0.015f;
        Assert.Equal(20, waits.Count);
        Assert.Contains(waits, w => w >= 3);
        Assert.All(waits, w => Assert.True(w * decide <= TFDemomanClass.DetonateCheckMax + decide, $"waited {w} decides"));
    }

    /// <summary>
    /// A spun minigun (or a drawn bow: <c>TF_COND_AIMING</c>) and a shield charge (<c>TF_COND_SHIELD_CHARGE</c>) are drawn on a
    /// player for every client, so they are in the view's conditions: the knights' counter and the step out of a charge.
    /// </summary>
    [Fact]
    public void AimingAndAChargeAreDrawnOnAPlayer()
    {
        TFActorFacts Heavy(bool aiming, bool charging)
            => new(TFClass.HeavyWeapons, TFTeam.Blue, TFClass.Civilian, TFTeam.Unassigned, 0, 0f, 0, Burning: false, Stunned: false, Ubered: false,
                   Disguised: false, Cloaked: false, Taunting: false, Aiming: aiming, ShieldCharging: charging);
        var body = new TFBody(0, OnGround: true);
        Assert.Equal(ActorConditions.Aiming, TFBotGameView.Conditions(Heavy(true, false), false, body));
        Assert.Equal(ActorConditions.Charging, TFBotGameView.Conditions(Heavy(false, true), false, body));
        Assert.Equal(ActorConditions.None, TFBotGameView.Conditions(Heavy(false, false), false, body));
    }
}
