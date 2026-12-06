using SourceSharp.Ai.Server.Senses;
using SourceSharp.Ai.TF2.Senses;
using TF2.Server.Player;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// What a TF2 client shows of its own hit on a player (lane r3hit, <see cref="TFBotGameView.Feedback"/>): stock's
/// DisplayDamageFeedback skips an enemy Spy cloaked or dressed in the attacker's team unless his Dead Ringer is ready
/// (tf_hud_account.cpp:549-563); the crit's sound skips a disguised victim (c_tf_player.cpp:10895).
/// </summary>
public sealed class TFHitFeedbackTests
{
    private const int Red = (int)TFTeam.Red;

    private static TFActorFacts Player(TFClass c, TFTeam team)
        => new(c, team, TFClass.Undefined, TFTeam.Unassigned, 0, 0f, 0, Burning: false, Stunned: false, Ubered: false, Disguised: false,
               Cloaked: false, Taunting: false);

    private static TFActorFacts Dressed(TFTeam dress)
        => new(TFClass.Spy, TFTeam.Blue, TFClass.Medic, dress, 0, 0f, 0, Burning: false, Stunned: false, Ubered: false, Disguised: true,
               Cloaked: false, Taunting: false);

    /// <summary>The number's and the crit's part of the feedback.</summary>
    private static HitFeedback Shown(int attackerTeam, in TFActorFacts victim, bool stealthed, bool feignReady, bool critical)
        => TFBotGameView.Feedback(attackerTeam, in victim, stealthed, feignReady, critical) & (HitFeedback.Shown | HitFeedback.Crit);

    private static HitFeedback Marks(int attackerTeam, in TFActorFacts victim)
        => TFBotGameView.Feedback(attackerTeam, in victim, false, false, false) & (HitFeedback.Blood | HitFeedback.Flames);

    [Fact]
    public void AnEnemyBleedsAndBurns() => Assert.Equal(HitFeedback.Blood | HitFeedback.Flames, Marks(Red, Player(TFClass.Soldier, TFTeam.Blue)));

    [Fact]
    public void ASpyDressedInTheAttackersTeamShowsNoBloodButBurns() => Assert.Equal(HitFeedback.Flames, Marks(Red, Dressed(TFTeam.Red)));

    [Fact]
    public void ASpyDressedInHisOwnTeamBleeds() => Assert.Equal(HitFeedback.Blood | HitFeedback.Flames, Marks(Red, Dressed(TFTeam.Blue)));

    [Fact]
    public void ABleedingDisguiseBleeds() => Assert.Equal(HitFeedback.Blood | HitFeedback.Flames, Marks(Red, Dressed(TFTeam.Red) with { Bleeding = true }));

    [Fact]
    public void AnInvulnerableBodyShowsNoBloodAndDoesNotBurn() => Assert.Equal(HitFeedback.None, Marks(Red, Player(TFClass.Soldier, TFTeam.Blue) with { Ubered = true }));

    [Fact]
    public void AnEnemyIsShown() => Assert.Equal(HitFeedback.Shown, Shown(Red, Player(TFClass.Soldier, TFTeam.Blue), false, false, false));

    [Fact]
    public void ASpyDressedInTheAttackersTeamIsNotShown()
        => Assert.Equal(HitFeedback.None, Shown(Red, Dressed(TFTeam.Red), false, false, false));

    [Fact]
    public void ASpyDressedInHisOwnTeamIsShown()
        => Assert.Equal(HitFeedback.Shown, Shown(Red, Dressed(TFTeam.Blue), false, false, false));

    [Fact]
    public void ACloakedSpyIsNotShown()
        => Assert.Equal(HitFeedback.None, Shown(Red, Player(TFClass.Spy, TFTeam.Blue), stealthed: true, false, false));

    [Fact]
    public void ACloakedSoldierIsShown()
        => Assert.Equal(HitFeedback.Shown, Shown(Red, Player(TFClass.Soldier, TFTeam.Blue), stealthed: true, false, false));

    [Fact]
    public void ASpyWithHisDeadRingerReadyIsShownDisguised()
        => Assert.Equal(HitFeedback.Shown, Shown(Red, Dressed(TFTeam.Red), false, feignReady: true, false));

    [Fact]
    public void ATeammateSpyIsShown()
        => Assert.Equal(HitFeedback.Shown, Shown((int)TFTeam.Blue, Player(TFClass.Spy, TFTeam.Blue), stealthed: true, false, false));

    [Fact]
    public void ACritIsHeardOnAnEnemy()
        => Assert.Equal(HitFeedback.Shown | HitFeedback.Crit, Shown(Red, Player(TFClass.Soldier, TFTeam.Blue), false, false, critical: true));

    [Fact]
    public void ACritOnADisguiseIsNotHeard()
        => Assert.Equal(HitFeedback.Shown, Shown(Red, Dressed(TFTeam.Blue), false, false, critical: true));
}
