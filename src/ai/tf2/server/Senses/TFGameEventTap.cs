using System.Globalization;
using System.Text;

using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.Server.Senses;
using SourceSharp.Server;
using SourceSharp.Shared;
using TF2.Server.Rules;
using TF2.Shared.Rules;

namespace SourceSharp.Ai.TF2.Senses;

/// <summary>
/// The round, its timer, the control points and the flags, as every TF2 client is told them (lane r5evt; the user's ask
/// of 2026-12-06: "the ai system should subscribe to all game events like round timer, round ending, point being capped,
/// point capped"): each teamplay event the core's <see cref="TeamplayEventLink"/> passes on is told to every bot as an
/// <see cref="AiEvent"/> of its kind (<see cref="Of"/>), at the tick it fired on. Every event here is networked to every
/// client (none is declared local in TF2's event file), so every bot hears every one, dead or alive. A player the event
/// names by entity index is the actor in that slot; a point is the game's index of it.
/// <para>The timer-bearing events carry the HUD timer's seconds left as the event fired (<see cref="ITFRoundFacts.RoundSecondsLeft"/>,
/// the timer every client's HUD draws), which the bots' memory counts down (<see cref="BotMemory.RoundTimeLeft"/>).</para>
/// <para>A client joining is sent the round's state, not the events before it: a bot the tap has not briefed is told
/// on its first frame the round's end if the round is won (<see cref="AiEventKind.RoundWon"/>) and the timer
/// (<see cref="AiEventKind.TimerUpdated"/>), so a bot added in the win period knows the round is over (review S8).</para>
/// <para>Stock's <c>CTFBot</c> listens for the capture's start and end, the round's win and the flag's events
/// (<c>tf_bot.cpp:1304-1307</c>) and raises NextBot's territory events from them (<c>FireGameEvent</c>, :1663-1700); the
/// deciders answer those from what this tells the bots' memory (<see cref="BotMemory.PointsLost"/>,
/// <see cref="BotMemory.PointsTaken"/>, <see cref="BotMemory.Contests"/>, each with its tick, and
/// <see cref="BotMemory.RoundEnd"/>).</para>
/// </summary>
[SideService(Side.Server, As = [typeof(IAiGameCounters)])]
public sealed class TFGameEventTap(AiSenses senses, AiBots bots, IEngineFrame frame, ITFRoundFacts round)
    : ITeamplayEventHook, IOrderedHook, IAiGameCounters, IFrameLifecycle, IGameLifecycle
{
    /// <summary>In the AI's range beside the kill feed's (First + 906) and the voice's (+ 905), at an order of its own.</summary>
    public int HookOrder => ModStages.First + 907;

    /// <summary>The join brief's frame and its level reset: after the nemesis tap (First + 665), at an order of its own.</summary>
    public int FrameOrder => ModStages.First + 667;

    public int LifecycleOrder => ModStages.First + 667;

    private readonly HashSet<ActorId> _briefed = new();

    private readonly long[] _told = new long[AiEventKind.FlagCaptured - AiEventKind.RoundStarted + 1];

    /// <summary>The events of <paramref name="kind"/> told to a bot, all told (one per bot per event): <c>ai.tf.events.&lt;kind&gt;</c>.</summary>
    public long Told(AiEventKind kind) => AiEvent.IsGameEvent(kind) ? _told[kind - AiEventKind.RoundStarted] : 0;

    public void OnRoundStart(TeamplayRoundStartArgs e) => TellAll(e);

    public void OnRoundActive() => TellAll(default(TeamplayRoundActiveArgs));

    public void OnRoundWin(TeamplayRoundWinArgs e) => TellAll(e);

    public void OnRoundStalemate(TeamplayRoundStalemateArgs e) => TellAll(e);

    public void OnSetupFinished() => TellAll(default(TeamplaySetupFinishedArgs));

    public void OnRestartRound() => TellAll(default(TeamplayRestartRoundArgs));

    public void OnGameOver(TeamplayGameOverArgs e) => TellAll(e);

    public void OnUpdateTimer() => TellAll(default(TeamplayUpdateTimerArgs));

    public void OnTimerTimeAdded(TeamplayTimerTimeAddedArgs e) => TellAll(e);

    public void OnPreRoundTimeLeft(TeamplayPreRoundTimeLeftArgs e) => TellAll(e);

    public void OnPointStartCapture(TeamplayPointStartCaptureArgs e) => TellAll(e);

    public void OnPointCaptured(TeamplayPointCapturedArgs e) => TellAll(e);

    public void OnCaptureBlocked(TeamplayCaptureBlockedArgs e) => TellAll(e);

    public void OnCaptureBroken(TeamplayCaptureBrokenArgs e) => TellAll(e);

    public void OnPointLocked(TeamplayPointLockedArgs e) => TellAll(e);

    public void OnPointUnlocked(TeamplayPointUnlockedArgs e) => TellAll(e);

    public void OnFlagEvent(TeamplayFlagEventArgs e) => TellAll(e);

    public void OnFlagCaptured(CtfFlagCapturedArgs e) => TellAll(e);

    /// <summary>
    /// What <paramref name="bot"/> is told at <paramref name="tick"/> of the teamplay event whose args are
    /// <paramref name="e"/>; <paramref name="actorAt"/> answers the actor in a slot (an event's player by entity index), and
    /// <paramref name="timerLeft"/> is the HUD timer's seconds left, which the timer-bearing kinds carry.
    /// Throws for args of no teamplay event this tells.
    /// </summary>
    public static AiEvent Of(object e, ActorId bot, Tick tick, Func<int, ActorId> actorAt, float timerLeft = -1f)
    {
        ArgumentNullException.ThrowIfNull(actorAt);
        ActorId Actor(int entIndex) => entIndex is > 0 and < VisionPass.Slots ? actorAt(entIndex) : ActorId.None;
        return e switch
        {
            TeamplayRoundStartArgs a => AiEvent.Game(AiEventKind.RoundStarted, bot, tick, a.FullReset ? 1 : 0, amount: timerLeft),
            TeamplayRoundActiveArgs => AiEvent.Game(AiEventKind.RoundActive, bot, tick, amount: timerLeft),
            TeamplayRoundWinArgs a => AiEvent.Game(AiEventKind.RoundWon, bot, tick, a.Team, a.WinReason, a.RoundTime,
                                                   new AiVector(a.FullRound ? 1f : 0f, a.WasSuddenDeath ? 1f : 0f, 0f)),
            TeamplayRoundStalemateArgs a => AiEvent.Game(AiEventKind.RoundStalemate, bot, tick, a.Reason),
            TeamplaySetupFinishedArgs => AiEvent.Game(AiEventKind.SetupFinished, bot, tick, amount: timerLeft),
            TeamplayRestartRoundArgs => AiEvent.Game(AiEventKind.RoundRestart, bot, tick),
            TeamplayGameOverArgs => AiEvent.Game(AiEventKind.GameOver, bot, tick),
            TeamplayUpdateTimerArgs => AiEvent.Game(AiEventKind.TimerUpdated, bot, tick, amount: timerLeft),
            TeamplayTimerTimeAddedArgs a => AiEvent.Game(AiEventKind.TimerTimeAdded, bot, tick, a.Timer, a.SecondsAdded, timerLeft),
            TeamplayPreRoundTimeLeftArgs a => AiEvent.Game(AiEventKind.TimerSecondsLeft, bot, tick, a.Time, amount: timerLeft),
            TeamplayPointStartCaptureArgs a => AiEvent.Game(AiEventKind.PointContested, bot, tick, a.Point, a.CapTeam, a.CapTime, new AiVector(a.Team, 0f, 0f)),
            TeamplayPointCapturedArgs a => AiEvent.Game(AiEventKind.PointCaptured, bot, tick, a.Point, a.Team),
            TeamplayCaptureBlockedArgs a => AiEvent.CaptureBlocked(bot, tick, a.Point, Actor(a.Blocker), a.Victim),
            TeamplayCaptureBrokenArgs a => AiEvent.Game(AiEventKind.CaptureBroken, bot, tick, a.Point, 0, a.TimeRemaining),
            TeamplayPointLockedArgs a => AiEvent.Game(AiEventKind.PointLocked, bot, tick, a.Point, a.Team),
            TeamplayPointUnlockedArgs a => AiEvent.Game(AiEventKind.PointUnlocked, bot, tick, a.Point, a.Team),
            TeamplayFlagEventArgs a => AiEvent.Flag(bot, tick, a.EventType, a.Team, Actor(a.Player), a.Carrier, a.Home),
            CtfFlagCapturedArgs a => AiEvent.Game(AiEventKind.FlagCaptured, bot, tick, a.CappingTeam, a.CappingTeamScore),
            _ => throw new ArgumentException($"{e?.GetType().Name ?? "null"} is no teamplay event the bots are told", nameof(e)),
        };
    }

    private void TellAll(object e)
    {
        var tick = new Tick(frame.TickCount());
        float timer = round.RoundSecondsLeft;
        foreach (AiBot b in bots.Bots)
            Tell(Of(e, b.Id, tick, senses.ActorAt, timer));
    }

    private void Tell(in AiEvent told)
    {
        senses.Push(told);
        _told[told.Kind - AiEventKind.RoundStarted]++;
    }

    /// <summary>Each bot not yet briefed this level: the round's end if the round is won, and the HUD timer.</summary>
    public void OnPostThink(float frameTime)
    {
        if (bots.Bots.Count == _briefed.Count)
            return;
        var tick = new Tick(frame.TickCount());
        foreach (AiBot b in bots.Bots)
        {
            if (!_briefed.Add(b.Id))
                continue;
            if (round.State == RoundState.TeamWin)
                Tell(AiEvent.Game(AiEventKind.RoundWon, b.Id, tick, (int)round.WinningTeam));
            Tell(AiEvent.Game(AiEventKind.TimerUpdated, b.Id, tick, amount: round.RoundSecondsLeft));
        }
    }

    /// <summary>A new level's bots are new brains: each is briefed again.</summary>
    public void OnLevelInitPostEntity(string mapName) => _briefed.Clear();

    public string Counters()
    {
        var json = new StringBuilder();
        for (AiEventKind kind = AiEventKind.RoundStarted; kind <= AiEventKind.FlagCaptured; kind++)
            json.Append(CultureInfo.InvariantCulture, $"\"ai.tf.events.{KeyOf(kind)}\":{Told(kind)},");
        return json.ToString();
    }

    /// <summary>A kind's counter name: its own, in the counters' lower case with underscores (<c>RoundWon</c> is <c>round_won</c>).</summary>
    public static string KeyOf(AiEventKind kind)
    {
        string name = kind.ToString();
        var key = new StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0)
                key.Append('_');
            key.Append(char.ToLowerInvariant(name[i]));
        }

        return key.ToString();
    }
}
