using Xunit;
using SourceSharp.Ai.Server.Senses;

namespace SourceSharp.Ai.Tests.Senses;

/// <summary>
/// The damage, death and scoreboard taps (plan_hl2mp_ai §4.3, Phase 4 step 4):
/// what each bot's own HUD shows of a hit, a death and the scoreboard.
/// </summary>
public sealed class CombatTapTests
{
    private static readonly ActorId A = new(2, 1), B = new(3, 2), C = new(4, 3);
    private static readonly ActorId Human = new(1, 0x4000_0005);

    [Fact]
    public void AHitIsTheVictimsDamageAndWhatTheAttackersClientShowedAndNobodyElses()
    {
        var into = new List<AiEvent>();
        AiEvent shown = AiEvent.HitSeen(B, new Tick(4), A, new AiVector(5, 0, 0), 20f, HitCues.Number | HitCues.Placed);
        CombatTap.Hurt(A, B, 20, new AiVector(1, 0, 0), [A, B, C], new Tick(4), shown, into);
        Assert.Equal(2, into.Count);
        AiEvent hurt = into.Single(e => e.Bot == A);
        Assert.Equal((AiEventKind.Damaged, B, 20f, new AiVector(1, 0, 0)), (hurt.Kind, hurt.Other, hurt.Amount, hurt.Position));
        Assert.Equal(shown, into.Single(e => e.Bot == B));
        Assert.DoesNotContain(into, e => e.Bot == C);
    }

    /// <summary>A hit whose attacker's client showed nothing of it (behind a wall, the hit sound off) tells the attacker nothing.</summary>
    [Fact]
    public void AHitTheAttackerWasShownNothingOfTellsItNothing()
    {
        var into = new List<AiEvent>();
        CombatTap.Hurt(A, B, 20, new AiVector(1, 0, 0), [A, B, C], new Tick(4), null, into);
        Assert.Equal(AiEventKind.Damaged, Assert.Single(into).Kind);
    }

    /// <summary>A bot's own blast (a rocket jump) is its damage with itself named as the attacker, and no hit marker: the memory tells it from an attack by that.</summary>
    [Fact]
    public void ABotsOwnBlastIsItsDamageNamingItself()
    {
        var into = new List<AiEvent>();
        CombatTap.Hurt(A, A, 45, AiVector.Zero, [A, B, C], new Tick(4), null, into);
        AiEvent hurt = Assert.Single(into);
        Assert.Equal((AiEventKind.Damaged, A, A, 45f), (hurt.Kind, hurt.Bot, hurt.Other, hurt.Amount));
    }

    [Fact]
    public void AHumanHurtByTheWorldTellsNoBot()
    {
        var into = new List<AiEvent>();
        CombatTap.Hurt(Human, ActorId.None, 20, AiVector.Zero, [A, B, C], new Tick(4), null, into);
        Assert.Empty(into);
    }

    [Fact]
    public void EveryBotsKillFeedShowsADeathAndTheVictimIsKilled()
    {
        var into = new List<AiEvent>();
        CombatTap.Died(A, Human, [A, B, C], new Tick(7), into);
        Assert.All([A, B, C], b => Assert.Contains(into, e => e.Bot == b && e.Kind == AiEventKind.KillFeed && e.Other == A && e.Killer == Human));
        Assert.Equal(A, Assert.Single(into, e => e.Kind == AiEventKind.Killed).Bot);
        Assert.Equal(Human, into.Single(e => e.Kind == AiEventKind.Killed).Other);
    }

    /// <summary>A game that owns its feed (TF2's notices): the engine's death tells the victim it died, and no bot a feed line.</summary>
    [Fact]
    public void AGameThatOwnsItsFeedLeavesTheDeathItsKilledOnly()
    {
        var into = new List<AiEvent>();
        CombatTap.Died(A, Human, [A, B, C], new Tick(7), into, feed: false);
        Assert.Equal((AiEventKind.Killed, A), (Assert.Single(into).Kind, into[0].Bot));
    }

    /// <summary>
    /// The Spy research's fact 8 (stock tf_hud_deathnotice.cpp:695-702): a silent kill (YER's backstab) is in no feed of the
    /// victim's teammates; the victim itself and the other team read it. The control: the same line, not silent, in all.
    /// </summary>
    [Fact]
    public void ASilentKillIsNotInTheVictimsTeamsFeed()
    {
        (ActorId, int)[] bots = [(A, 2), (B, 2), (C, 3)];
        var silent = new List<AiEvent>();
        CombatTap.Fed(A, Human, bots, hiddenFromTeam: 2, new Tick(7), silent);
        Assert.Equal([A, C], silent.Select(e => e.Bot));
        var loud = new List<AiEvent>();
        CombatTap.Fed(A, Human, bots, hiddenFromTeam: 0, new Tick(7), loud);
        Assert.Equal([A, B, C], loud.Select(e => e.Bot));
        Assert.All(loud, e => Assert.Equal((AiEventKind.KillFeed, A, Human), (e.Kind, e.Other, e.Killer)));
    }

    /// <summary>A building's feed line (TF2's object_destroyed) is every bot's: each is told the building and its killer.</summary>
    [Fact]
    public void ABuildingsFeedLineIsEveryBots()
    {
        var into = new List<AiEvent>();
        CombatTap.FedBuilding(0x2_0040, Human, [A, B, C], new Tick(7), into);
        Assert.Equal([A, B, C], into.Select(e => e.Bot));
        Assert.All(into, e => Assert.Equal((AiEventKind.BuildingDestroyed, 0x2_0040, Human), (e.Kind, e.Code, e.Other)));
    }

    [Fact]
    public void TheLeaderRanksFirstAndATieGoesToFewerDeaths()
    {
        ScoreRow[] rows = [new(A, 3, 5), new(B, 7, 1), new(Human, 3, 2), new(C, 0, 0)];
        Assert.Equal([3, 1, 2, 4], CombatTap.Ranks(rows));
    }

    /// <summary>Each bot is told every player's team once, its own included (plan_bots_teams_tf2 B.2).</summary>
    [Fact]
    public void EveryBotIsToldEachPlayersTeamOnce()
    {
        var told = new Dictionary<(ActorId, ActorId), int>();
        var into = new List<AiEvent>();
        (ActorId, int)[] rows = [(A, 2), (Human, 3)];
        CombatTap.TellTeams(rows, [A, B], told, new Tick(6), into);
        Assert.Equal(4, into.Count);
        Assert.All(into, e => Assert.Equal(AiEventKind.ActorTeam, e.Kind));
        Assert.Contains(into, e => e.Bot == A && e.Other == A && e.Code == 2);
        into.Clear();
        CombatTap.TellTeams(rows, [A, B], told, new Tick(12), into);
        Assert.Empty(into);
    }

    private static Dictionary<(ActorId, ActorId), (int, int, int, int, int)> RowsTold() => new();

    private const int Sniper = 2, Soldier = 3;

    /// <summary>
    /// A bot added after its mate's row was sent is told that row (the told rows are per bot, as the teams are): the row went to
    /// bot A at the first read, and bot B, new at the second, gets it then with its team and class (review r5-snp2).
    /// </summary>
    [Fact]
    public void ABotAddedAfterItsMatesRowWasSentIsToldIt()
    {
        var told = RowsTold();
        var into = new List<AiEvent>();
        ScoreRow[] rows = [new(A, 0, 0, 2, Sniper), new(B, 0, 0, 2, Sniper)];
        CombatTap.TellRows([rows[0]], [1], [A], told, new Tick(33), into);
        into.Clear();
        CombatTap.TellRows(rows, [1, 2], [A, B], told, new Tick(66), into);
        AiEvent toB = Assert.Single(into, e => e.Bot == B && e.Other == A);
        Assert.Equal((AiEventKind.ScoreboardRow, 2f, (float)Sniper), (toB.Kind, toB.Position.X, toB.Position.Y));
    }

    /// <summary>
    /// A row's class goes only to bots on its team (the board shows a teammate's class icon, never an enemy's), with its team
    /// to everyone: bot A (red) gets red C's Soldier, bot B (blue) gets C's team and class 0.
    /// </summary>
    [Fact]
    public void ARowsClassGoesOnlyToItsTeam()
    {
        var into = new List<AiEvent>();
        ScoreRow[] rows = [new(A, 0, 0, 2, Sniper), new(B, 0, 0, 3, Sniper), new(C, 0, 0, 2, Soldier)];
        CombatTap.TellRows(rows, [1, 2, 3], [A, B], RowsTold(), new Tick(33), into);
        AiEvent toA = into.Single(e => e.Bot == A && e.Other == C), toB = into.Single(e => e.Bot == B && e.Other == C);
        Assert.Equal((2f, (float)Soldier, 2f, 0f), (toA.Position.X, toA.Position.Y, toB.Position.X, toB.Position.Y));
    }

    /// <summary>A class change with no score change is news to the bots on the row's team, and to them alone; a read with nothing changed tells nothing.</summary>
    [Fact]
    public void AClassChangeAloneIsNews()
    {
        var told = RowsTold();
        var into = new List<AiEvent>();
        CombatTap.TellRows([new(A, 0, 0, 2, Sniper), new(B, 0, 0, 3, Sniper), new(C, 1, 0, 2, Soldier)], [1, 2, 3], [A, B], told, new Tick(33), into);
        into.Clear();
        CombatTap.TellRows([new(A, 0, 0, 2, Sniper), new(B, 0, 0, 3, Sniper), new(C, 1, 0, 2, Soldier)], [1, 2, 3], [A, B], told, new Tick(66), into);
        int quiet = into.Count;
        CombatTap.TellRows([new(A, 0, 0, 2, Sniper), new(B, 0, 0, 3, Sniper), new(C, 1, 0, 2, Sniper)], [1, 2, 3], [A, B], told, new Tick(99), into);
        AiEvent e = Assert.Single(into);
        Assert.Equal((0, A, C, (float)Sniper), (quiet, e.Bot, e.Other, e.Position.Y));
    }

    /// <summary>A swap is a <c>player_team</c> event with the old team, as every client gets it (B.9).</summary>
    [Fact]
    public void ASwapIsToldWithItsOldTeam()
    {
        var told = new Dictionary<(ActorId, ActorId), int>();
        var into = new List<AiEvent>();
        CombatTap.TellTeams([(Human, 3)], [A], told, new Tick(6), into);
        into.Clear();
        CombatTap.TellTeams([(Human, 2)], [A], told, new Tick(12), into);
        AiEvent e = Assert.Single(into);
        Assert.Equal((Human, 2, 3), (e.Other, e.Code, e.Code2));
    }

    /// <summary>No teams, nothing to tell: a deathmatch row at team 0 is never an event.</summary>
    [Fact]
    public void ADeathmatchRowTellsNoTeam()
    {
        var into = new List<AiEvent>();
        CombatTap.TellTeams([(Human, 0), (A, 0)], [A, B], new Dictionary<(ActorId, ActorId), int>(), new Tick(6), into);
        Assert.Empty(into);
    }

    /// <summary>The team scores reach each bot when they change, and not again.</summary>
    [Fact]
    public void TeamScoresAreToldWhenTheyChange()
    {
        var told = new Dictionary<(ActorId, int), int>();
        var into = new List<AiEvent>();
        CombatTap.TellScore(5, 3, [A, B], told, new Tick(6), into);
        Assert.Equal(2, into.Count);
        Assert.All(into, e => Assert.Equal((AiEventKind.MatchState, 5, 3), (e.Kind, e.Code, e.Code2)));
        into.Clear();
        CombatTap.TellScore(5, 3, [A, B], told, new Tick(12), into);
        CombatTap.TellScore(4, 0, [A, B], told, new Tick(12), into);
        Assert.Empty(into);
    }
}
