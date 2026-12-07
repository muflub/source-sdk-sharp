//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>How the round stands for the bot's team, as its HUD was told (<see cref="BotMemory.RoundEnd"/>).</summary>
public enum TFRoundOutcome : byte
{
    /// <summary>A round runs (or none ended since the last began).</summary>
    Running = 0,

    /// <summary>The bot's team won it.</summary>
    Won,

    /// <summary>Another team won it, or nobody did.</summary>
    Lost,
}

/// <summary>
/// The round's end (lane r5evt): stock's <c>CTFBotTacticalMonitor::Update</c> on <c>RoundHasBeenWon</c>
/// (tf_bot_tactical_monitor.cpp:167-191). A bot whose team won goes after the losers (<c>SuspendFor( new
/// CTFBotSeekAndDestroy, "Get the losers!" )</c>): no objective weighs anything, and it fights, chases and roams. A bot
/// whose team lost runs from a threat it sees (<c>CTFBotRetreatToCover</c>, "Run away from threat!": the nearest place the
/// threat does not see within <see cref="RunFromThreatReach"/>, stock's <c>tf_bot_retreat_to_cover_range</c>), and with
/// none in sight crouches where it is (<c>PressCrouchButton</c>). Stock reads the rules' state; the bot's client is told
/// the round's end by <c>teamplay_round_win</c>, which its memory keeps until the next round starts
/// (<see cref="BotMemory.RoundEnd"/>). NextBot's <c>OnWin</c> and <c>OnLose</c> (NextBotEventResponderInterface.h:102-103)
/// are raised nowhere in stock and no TF behaviour answers them: this monitor is where stock's TF bots act on a win or a
/// loss.
/// </summary>
public sealed partial class TFDecider
{
    /// <summary>The losing side's branch: run from a threat in sight, else crouch.</summary>
    public const string RoundOverBranch = "RoundOver";

    /// <summary>How far a loser looks for a place its threat does not see: stock's <c>tf_bot_retreat_to_cover_range</c>.</summary>
    public const float RunFromThreatReach = 1000f;

    /// <summary>The losers' three arms: to cover from a threat in sight, backing away from it with no cover in reach, a crouch with none in sight.</summary>
    public const string RunAwayVerdict = "run away from threat", BackAwayVerdict = "back away from threat: no cover in reach",
                        LostCrouchVerdict = "crouch: the round is lost";

    private TFRoundOutcome _roundOutcome;

    /// <summary>The round's end as the bot's memory holds it, read at this decide.</summary>
    public TFRoundOutcome RoundOutcome => _roundOutcome;

    /// <summary>Decides alive after a won round, and after a lost one: for the facts and the counters.</summary>
    public int RoundWonDecides { get; private set; }

    public int RoundLostDecides { get; private set; }

    /// <summary>Every decide alive, before the tree: the round's end, as the bot's memory was told it.</summary>
    private void ReadRound()
    {
        _roundOutcome = _memory.RoundEnd is not { } end ? TFRoundOutcome.Running
            : end.Winner == _self.Team && TeamRule.IsGameTeam(_self.Team) ? TFRoundOutcome.Won : TFRoundOutcome.Lost;
        if (_roundOutcome == TFRoundOutcome.Won)
            RoundWonDecides++;
        else if (_roundOutcome == TFRoundOutcome.Lost)
            RoundLostDecides++;
    }

    /// <summary>
    /// Whether <paramref name="branch"/> may weigh anything as the round stands: all while it runs; after a win the fight's
    /// and the hunt's (fight, search, roam: stock's seek-and-destroy, which the monitor suspends for before its retreat and
    /// get-health arms, tf_bot_tactical_monitor.cpp:175-178, so no going for health); after a loss only the losers' own.
    /// </summary>
    private bool RoundKeeps(string branch) => _roundOutcome switch
    {
        TFRoundOutcome.Won => branch is Fight or Search or Roam,
        TFRoundOutcome.Lost => branch == RoundOverBranch,
        _ => true,
    };

    /// <summary>The losers' branch: everything, after a lost round.</summary>
    private float RoundOverUtility() => _roundOutcome == TFRoundOutcome.Lost ? 1f : 0f;

    /// <summary>
    /// After a lost round: from a threat in sight to the nearest place it does not see, within
    /// <see cref="RunFromThreatReach"/>; with none such, backing away from it; with no threat in sight, a crouch where the
    /// bot stands.
    /// </summary>
    private bool GoRoundLost()
    {
        if (_targetSighted)
        {
            if (_cover is not null && _graph is not null && _memory.World.Sight is { } sight
                && _cover.Find(_graph, sight, _self.Origin, _targetPos, RunFromThreatReach, out AiVector at))
            {
                GoTo(at, MoveSpeed.Run);
                _verdict = RunAwayVerdict;
            }
            else
            {
                FightStep(-1f);
                _verdict = BackAwayVerdict;
            }

            return true;
        }

        _move = MoveIntent.Hold with { Kind = MoveKind.Crouch, CrouchOn = true };
        _verdict = LostCrouchVerdict;
        return true;
    }
}
