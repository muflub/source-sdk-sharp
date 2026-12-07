using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using SourceSharp.Server;
using TF2.Server.Player;
using TF2.Server.Rules;
using TF2.Shared;

namespace SourceSharp.Ai.TF2;

/// <summary><c>ai_bot_class_cooldown</c> (plan_bots_teams_tf2 C.4): after any bot changes class, no bot may for this long; one clock for both teams.</summary>
[ConVar("ai_bot_class_cooldown", "30", Help = "seconds after any bot changes class before any bot may again (one server-wide clock, both teams)")]
public sealed class AiBotClassCooldownConVar : FloatConVar { }

/// <summary><c>ai_bot_class_stay</c> (plan_bots_teams_tf2 C.4): a bot that changed class does not change again for this long.</summary>
[ConVar("ai_bot_class_stay", "120", Help = "seconds a bot that changed class keeps it before it may change again")]
public sealed class AiBotClassStayConVar : FloatConVar { }

/// <summary>
/// <c>ai_bot_reevaluate_class_in_spawnroom</c>: stock's <c>tf_bot_reevaluate_class_in_spawnroom</c> (tf_bot_behavior.cpp:54, default 1,
/// a cheat): a living bot in its own team's respawn room weighs a change of class every 1 to 2 s, as a dead bot does
/// (<see cref="TFBotClassPick.Step"/>); 0 leaves the change to the dead.
/// </summary>
[ConVar("ai_bot_reevaluate_class_in_spawnroom", "1", Help = "If set, bots will opportunisticly switch class while in spawnrooms if their current class is no longer their first choice (stock's tf_bot_reevaluate_class_in_spawnroom)", Flags = ConVarFlags.Cheat)]
public sealed class AiBotReevaluateClassInSpawnroomConVar : BoolConVar { }

/// <summary>
/// <c>ai_bot_classes_ready</c> (P7): classes the composition fields beside those whose file says they are ready, a comma
/// list (<c>scout,medic</c>), for a class lane's A/B runs before its class is ready; empty by default.
/// </summary>
[ConVar("ai_bot_classes_ready", "", Help = "classes the bots' composition fields beside the ready ones (comma list, e.g. scout,medic); for a class lane's runs", Flags = ConVarFlags.Cheat)]
public sealed class AiBotClassesReadyConVar : StringConVar { }

/// <summary>
/// The shared clock of class changes (plan_bots_teams_tf2 C.4): one server-wide window (<c>ai_bot_class_cooldown</c>)
/// and each bot's own stay (<c>ai_bot_class_stay</c>); of the bots that want a change at once the biggest gain wins,
/// ties to the lowest slot. A change in setup time neither waits for the window nor starts it.
/// </summary>
public sealed class TFClassChanges
{
    private float _lastAt = float.NegativeInfinity;
    private readonly Dictionary<int, float> _botAt = new();

    /// <summary>Changes made, for the facts and the routes.</summary>
    public int Changes { get; private set; }

    /// <summary>Changes a bot wanted and the window or its stay did not let it make.</summary>
    public int Held { get; private set; }

    /// <summary>When the last change that started the window was made.</summary>
    public float LastAt => _lastAt;

    public bool Open(float now, float cooldown, bool setup) => setup || now - _lastAt >= cooldown;

    public bool Stayed(int slot, float now, float stay, bool setup) => setup || !_botAt.TryGetValue(slot, out float at) || now - at >= stay;

    /// <summary>Of <paramref name="wants"/> (slot, class, gain), the one that gets the window: the biggest gain, ties to the lowest slot; null for none.</summary>
    public static (int Slot, TFClass To, float Gain)? Winner(IReadOnlyList<(int Slot, TFClass To, float Gain)> wants)
    {
        (int Slot, TFClass To, float Gain)? best = null;
        foreach (var w in wants)
        {
            if (w.Gain <= 0f)
                continue;
            if (best is not { } b || w.Gain > b.Gain || (w.Gain == b.Gain && w.Slot < b.Slot))
                best = w;
        }

        return best;
    }

    /// <summary>The bot in <paramref name="slot"/> changed class at <paramref name="now"/>; what it stamped, to take back (<see cref="TakeBack"/>).</summary>
    public ChangeStamp Changed(int slot, float now, bool setup)
    {
        var stamp = new ChangeStamp(slot, setup, now, _lastAt, _botAt.TryGetValue(slot, out float was) ? was : null);
        Changes++;
        if (setup)
            return stamp;
        _lastAt = now;
        _botAt[slot] = now;
        return stamp;
    }

    /// <summary>What a change stamped (<paramref name="At"/>) over: the window's last change and the bot's own before it.</summary>
    public readonly record struct ChangeStamp(int Slot, bool Setup, float At, float LastAt, float? BotAt);

    /// <summary>
    /// A change the game did not make (the bot's class unchanged after its <c>joinclass</c>: a stalemate, a class limit, a gate): it is
    /// not counted, and the window and the bot's stay are as they were before it (the r5med row).
    /// </summary>
    public void TakeBack(in ChangeStamp stamp, bool living)
    {
        Changes--;
        TakenBack++;
        if (living)
            Reevaluated--;
        if (stamp.Setup)
            return;
        // Only the stamps still this change's go back: a later change's stand (the Fable review of r5med4, finding 4).
        if (_lastAt == stamp.At)
            _lastAt = stamp.LastAt;
        if (_botAt.TryGetValue(stamp.Slot, out float own) && own == stamp.At)
        {
            if (stamp.BotAt is { } at)
                _botAt[stamp.Slot] = at;
            else
                _botAt.Remove(stamp.Slot);
        }
    }

    /// <summary>The bot in <paramref name="slot"/> left the game: his stay goes with him.</summary>
    public void Forget(int slot) => _botAt.Remove(slot);

    /// <summary>Changes taken back (<see cref="TakeBack"/>).</summary>
    public int TakenBack { get; private set; }

    public void Refused() => Held++;

    /// <summary>Changes made by a living bot in its respawn room (<c>ai_bot_reevaluate_class_in_spawnroom</c>), a part of <see cref="Changes"/>.</summary>
    public int Reevaluated { get; private set; }

    /// <summary>A living bot in its respawn room changed class.</summary>
    public void ChangedLiving() => Reevaluated++;

    private readonly int[] _kept = new int[(int)TFClass.CountAll];

    /// <summary>
    /// Changes of a <paramref name="playerClass"/> bot his class keep stopped (<see cref="TFBotClassPick.HoldsClass"/>, <see cref="TFMedicClassKeep"/>): a
    /// death not weighed, once a death, and a respawn room's re-evaluation that would have changed his class.
    /// </summary>
    public int Kept(TFClass playerClass) => (uint)playerClass < (uint)_kept.Length ? _kept[(int)playerClass] : 0;

    public void Keep(TFClass playerClass)
    {
        if ((uint)playerClass < (uint)_kept.Length)
            _kept[(int)playerClass]++;
    }

    /// <summary>A new level: the game clock starts again, so every stamp of the last level's is forgotten (the window open, every stay over).</summary>
    public void Reset()
    {
        _lastAt = float.NegativeInfinity;
        _botAt.Clear();
    }
}

/// <summary>
/// One bot as the class pick reads it each frame (<see cref="TFBotClassPick.Step"/>): its slot, player, team, asked-for class,
/// life and pin, whether it holds its class (<see cref="TFBotClassPick.HoldsClass"/>: an Engineer with a sentry or a
/// teleporter exit standing; <see cref="TFMedicClassKeep"/>: a living Medic over a quarter charge, the medigun in his hands), and
/// whether it stands alive in its own team's respawn room (where a class change respawns it at once).
/// </summary>
public readonly record struct TFClassSeat(int Slot, EntityHandle Player, int Team, TFClass Desired, bool Alive, TFBotPin? Pin, bool HoldsClass = false, bool InSpawnRoom = false);

/// <summary>
/// A TF2 bot picks its class as a player does at the class menu (plan_bots_teams_tf2 C.4, P6 step 7, P7 step 4): on a
/// playing team with no class asked for yet, it sends the mod's own <c>joinclass</c> word as that player's
/// (<see cref="IBotClientCommand"/>), and the mod's rules decide (class limits, the instant spawn of a first pick).
/// <list type="bullet">
/// <item>The first pick is the pinned class (<c>ai_bot_add class=</c>, <see cref="TFBotPins"/>), else the ready class its
/// team needs most (<see cref="TFClassComposition"/>, the team's classes as its scoreboard shows them, people counted).
/// It does not start the clock.</item>
/// <item>A dead bot weighs a change once per death, while it waits to respawn; the best gain over its stay bonus gets the
/// shared window (<see cref="TFClassChanges"/>), and <c>joinclass</c> takes effect at the respawn, by the mod's rules. A
/// pinned bot never changes.</item>
/// <item>A living bot in its own team's respawn room weighs a change too (stock's spawn-room re-evaluation,
/// tf_bot_behavior.cpp:152-173, <c>ai_bot_reevaluate_class_in_spawnroom</c>): the first frame there starts a draw of 1 to 2 s,
/// and when it has run the bot weighs a change as a dead bot does, under the same window and stay; its class keep (stock's
/// <c>CanChangeClass</c>) stops it. Leaving the room does not start the draw again (stock's timer is invalidated only when it has
/// run), but a death does: stock rebuilds the bot's behaviour at every spawn (<c>NextBotPlayer::Spawn</c> resets the bot,
/// NextBotPlayer.h:550), so each life's timer starts unstarted. Stock's bot then kills itself and picks on its death (<c>ReEvaluateCurrentClass</c>, tf_bot.cpp:1394-1399); a
/// player sends <c>joinclass</c>, which in the respawn room respawns him at once as the new class
/// (<c>HandleCommand_JoinClass</c>, tf_player.cpp:6981), and so does the bot.</item>
/// <item>A class whose file is not ready (<see cref="TFClassSpecs.Ready"/>) is never fielded unless
/// <c>ai_bot_classes_ready</c> lists it.</item>
/// </list>
/// A pick the mod refused is asked again after <see cref="RetrySeconds"/>.
/// </summary>
[SideService(Side.Server)]
public sealed class TFBotClassPick(AiBots bots, IEnginePlayers players, TFPlayerCarriers carriers, IBotClientCommand commands, IGameClock clock,
                                   TFBotPins pins, AiBotClassCooldownConVar cooldown, AiBotClassStayConVar stay, AiBotClassesReadyConVar extraReady,
                                   ITFRoundFacts round, IEngineEnvironment environment, global::TF2.Server.Buildings.ITFBuildings buildings,
                                   TFMedigunMeters medigunMeters, AiBotReevaluateClassInSpawnroomConVar reevaluate,
                                   global::TF2.Server.Entities.Rooms.ITFRespawnRooms rooms)
    : IFrameLifecycle, IGameLifecycle
{
    /// <summary>A refused pick is asked again after this long.</summary>
    public const float RetrySeconds = 3f;

    /// <summary>How long a change asked has to show in the bot's asked-for class before it is taken as refused (the mod answers on the frame).</summary>
    public const float ConfirmSeconds = 0.5f;

    /// <summary>The respawn room's re-evaluation waits a draw between these (stock's <c>RandomFloat( 1.f, 2.f )</c>, tf_bot_behavior.cpp:161).</summary>
    public const float ReevaluateLeast = 1f, ReevaluateMost = 2f;

    /// <summary>After the TF2 AI's level service (First + 650).</summary>
    public int FrameOrder => ModStages.First + 655;

    /// <summary>Beside the frame order: the level hooks of the TF2 AI's band.</summary>
    public int LifecycleOrder => ModStages.First + 655;

    /// <summary>
    /// The level ends: the game clock restarts with the next, so the class clock, each bot's stay, the death latches and
    /// the asks' stamps are forgotten (review-p7f F2: a change at 1500 s on one map shut the window on the next until 1530).
    /// </summary>
    public void OnLevelShutdownPreEntity()
    {
        Clock.Reset();
        _weighed.Clear();
        _kept.Clear();
        _roomHeld.Clear();
        _roomKept.Clear();
        _refusedVisit.Clear();
        _seatPlayer.Clear();
        _asked.Clear();
        _askedAt.Clear();
        _reevaluateAt.Clear();
    }

    private readonly List<TFClassSeat> _seats = new();

    private readonly Dictionary<int, float> _askedAt = new();
    private readonly Dictionary<int, bool> _weighed = new();
    private readonly HashSet<int> _kept = new();

    /// <summary>The living bots whose hold (<see cref="TFClassChanges.Held"/>) and whose keep (<see cref="TFClassChanges.Kept"/>) this visit to their respawn room was counted, each once a visit.</summary>
    private readonly HashSet<int> _roomHeld = new(), _roomKept = new();

    /// <summary>The living bots whose change the game refused this visit to their respawn room (taken back): they ask no more until the visit ends.</summary>
    private readonly HashSet<int> _refusedVisit = new();

    /// <summary>The player each slot was last seated with: a new one (a bot gone, another in its slot) forgets the slot (<see cref="ForgetSlot"/>).</summary>
    private readonly Dictionary<int, EntityHandle> _seatPlayer = new();

    /// <summary>A visit to the respawn room is over (he left it, or died): its once-a-visit counts and its refusal are forgotten.</summary>
    private void EndVisit(int slot)
    {
        _roomHeld.Remove(slot);
        _roomKept.Remove(slot);
        _refusedVisit.Remove(slot);
    }

    /// <summary>The slot's bot left the game (another player sits in it): everything the pick kept for him goes, his stay with it.</summary>
    private void ForgetSlot(int slot)
    {
        EndVisit(slot);
        _asked.Remove(slot);
        _weighed.Remove(slot);
        _kept.Remove(slot);
        _askedAt.Remove(slot);
        _reevaluateAt.Remove(slot);
        Clock.Forget(slot);
    }
    private readonly List<TFMeter> _meters = new();
    private readonly int[] _red = new int[(int)TFClass.CountAll], _blue = new int[(int)TFClass.CountAll];
    private readonly List<(int Slot, TFClass To, float Gain)> _wants = new();
    private readonly Dictionary<int, EntityHandle> _wantsPlayer = new();
    private readonly HashSet<int> _wantsLiving = new();

    /// <summary>Each bot's spawn-room re-evaluation timer: when it runs out; no entry, not started.</summary>
    private readonly Dictionary<int, float> _reevaluateAt = new();

    private readonly AiRandom _draws = new(0x5446_5245UL);

    /// <summary>The shared clock of changes.</summary>
    public TFClassChanges Clock { get; } = new();

    /// <summary>Picks sent (first picks and changes), for the facts and the log.</summary>
    public int Picks { get; private set; }

    /// <summary>The frames' seat reads (<see cref="Seat"/>, the room and keep tests among them): their Stopwatch ticks summed, the frames, and the room tests asked (the r5med row's measure).</summary>
    public long SeatTicks { get; private set; }

    public long SeatFrames { get; private set; }

    public long RoomTests { get; private set; }

    /// <summary>The stance of a team in the mode: symmetric for CTF and 5CP; attack and defence are read when the mode says (P8).</summary>
    public static TFTeamStance StanceOf(int team) => TFTeamStance.Symmetric;

    /// <summary>Whether the composition may field <paramref name="playerClass"/>: its file says so, or <c>ai_bot_classes_ready</c> lists it.</summary>
    public bool Ready(TFClass playerClass) => ReadyBy(playerClass, extraReady.Value);

    /// <summary>Whether <paramref name="playerClass"/> is ready by its file or by <paramref name="extra"/>'s comma list.</summary>
    public static bool ReadyBy(TFClass playerClass, string? extra)
    {
        if (TFClassSpecs.Ready(playerClass))
            return true;
        foreach (string word in (extra ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (TFBotPins.ClassNamed(word) == playerClass)
                return true;
        }

        return false;
    }

    public void OnPostThink(float frameTime)
    {
        _seats.Clear();
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (AiBot bot in bots.Bots)
        {
            EntityHandle player = bots.Applier.PlayerOf(bot.Id);
            if (player == EntityHandle.None)
                continue;
            TFClass desired = carriers.Part<TFPlayerClass>(player.EntryIndex)?.Desired ?? TFClass.Undefined;
            _seats.Add(Seat(bot.Id.Slot, player, desired, pins.Of(bot.Id)));
        }

        SeatTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began;
        SeatFrames++;

        CountTeams();
        Step(clock.Now, round.InSetup, _seats, _red, _blue, cooldown.Value, stay.Value, reevaluate.Value);
    }

    /// <summary>
    /// What the frame reads of one bot (<see cref="OnPostThink"/>): his life and team, his class keep, and whether he stands alive in
    /// his own team's respawn room (the game's <c>PointInRespawnRoom</c>, same team only), asked only with
    /// <c>ai_bot_reevaluate_class_in_spawnroom</c> on.
    /// </summary>
    public TFClassSeat Seat(int slot, EntityHandle player, TFClass desired, TFBotPin? pin)
    {
        bool alive = players.IsAlive(player);
        bool asks = alive && reevaluate.Value;
        RoomTests += asks ? 1 : 0;
        bool inRoom = asks && rooms.InRespawnRoom(player, sameTeamOnly: true);
        return new TFClassSeat(slot, player, players.GetTeam(player), desired, alive, pin,
                               HoldsClass(buildings, player, desired) || TFMedicClassKeep.Keeps(medigunMeters, players, player, desired, alive, _meters), inRoom);
    }

    /// <summary>
    /// One frame of the pick over <paramref name="seats"/> (what <see cref="OnPostThink"/> reads off the bots and the
    /// engine), with each team's classes as the scoreboard shows them (<paramref name="red"/>, <paramref name="blue"/>, by
    /// class number, the bots counted, each changed as a pick is asked): a first pick for a bot with none, and for the
    /// dead, and with <paramref name="reevaluate"/> for the living in their respawn room whose draw has run, the one change the
    /// window lets through this frame.
    /// </summary>
    public void Step(float now, bool setup, IReadOnlyList<TFClassSeat> seats, int[] red, int[] blue, float cooldownSeconds, float staySeconds, bool reevaluate)
    {
        _wants.Clear();
        _wantsPlayer.Clear();
        _wantsLiving.Clear();
        foreach (TFClassSeat seat in seats)
        {
            int slot = seat.Slot, team = seat.Team;
            if (_seatPlayer.TryGetValue(slot, out EntityHandle was) && was != seat.Player)
                ForgetSlot(slot);
            _seatPlayer[slot] = seat.Player;
            ReadAsked(seat, now);
            if (team is not ((int)TFTeam.Red or (int)TFTeam.Blue))
                continue;
            TFClass desired = seat.Desired;
            TFBotPin? pin = seat.Pin;
            int[] counts = team == (int)TFTeam.Red ? red : blue;
            if (desired == TFClass.Undefined)
            {
                if (_askedAt.TryGetValue(slot, out float at) && now - at < RetrySeconds && now >= at)
                    continue;
                TFClass first = pin is { Class: not TFClass.Undefined } ? pin.Class : TFClassComposition.Pick(counts, StanceOf(team), Ready);
                _askedAt[slot] = now;
                Ask(seat.Player, first);
                counts[(int)first]++;
                continue;
            }

            if (pin is { Class: not TFClass.Undefined })
                continue;
            if (seat.Alive)
            {
                _weighed[slot] = false;
                _kept.Remove(slot);
                // A visit to the room ends when he leaves it: its refusal and keep were counted once (the r5med row: each draw counted).
                if (!seat.InSpawnRoom)
                    EndVisit(slot);
                if (!reevaluate || !seat.InSpawnRoom || !DrawRan(slot, now) || _refusedVisit.Contains(slot))
                    continue;
                // The draw has run in the respawn room: stock's ShouldReEvaluateCurrentClass, its class keep first (CanChangeClass).
                (TFClass livingTo, float livingGain) = Gain(desired, counts, team);
                if (livingGain <= 0f)
                    continue;
                if (seat.HoldsClass)
                {
                    if (_roomKept.Add(slot))
                        Clock.Keep(desired);
                    continue;
                }

                if (Want(seat, livingTo, livingGain, now, setup, cooldownSeconds, staySeconds, living: true))
                    _wantsLiving.Add(slot);
                continue;
            }

            // A death starts the respawn room's draw again (stock's behaviour is rebuilt at the spawn), and ends his visit to the room.
            _reevaluateAt.Remove(slot);
            EndVisit(slot);
            if (_weighed.GetValueOrDefault(slot) || seat.HoldsClass)
            {
                // A death whose change the class keep stopped, counted once (the keep re-read each frame: it may let go).
                if (seat.HoldsClass && !_weighed.GetValueOrDefault(slot) && _kept.Add(slot))
                    Clock.Keep(desired);
                continue;
            }
            _weighed[slot] = true;
            (TFClass to, float gain) = Gain(desired, counts, team);
            if (gain > 0f)
                Want(seat, to, gain, now, setup, cooldownSeconds, staySeconds);
        }

        if (TFClassChanges.Winner(_wants) is not { } won)
            return;

        foreach (var w in _wants)
        {
            if (w.Slot != won.Slot && (!_wantsLiving.Contains(w.Slot) || _roomHeld.Add(w.Slot)))
                Clock.Refused();
        }

        Ask(_wantsPlayer[won.Slot], won.To);
        TFClassChanges.ChangeStamp stamp = Clock.Changed(won.Slot, now, setup);
        bool living = _wantsLiving.Contains(won.Slot);
        if (living)
            Clock.ChangedLiving();
        _asked[won.Slot] = new AskedChange(won.To, now, stamp, living);
    }

    /// <summary>A change asked (<c>joinclass</c>) and not yet seen in the bot's seat: its class, when, its stamps, and whether he was alive.</summary>
    private readonly record struct AskedChange(TFClass To, float At, TFClassChanges.ChangeStamp Stamp, bool Living);

    private readonly Dictionary<int, AskedChange> _asked = new();

    /// <summary>
    /// What <c>joinclass</c> answered, read off the seat (the r5med row: a refused change kept its stamps): the asked-for class shown, the
    /// change stands; not shown within <see cref="ConfirmSeconds"/>, its stamps are taken back.
    /// </summary>
    private void ReadAsked(in TFClassSeat seat, float now)
    {
        if (!_asked.TryGetValue(seat.Slot, out AskedChange asked))
            return;
        if (seat.Desired == asked.To)
        {
            _asked.Remove(seat.Slot);
            return;
        }

        if (now - asked.At < ConfirmSeconds && now >= asked.At)
            return;
        Clock.TakeBack(asked.Stamp, asked.Living);
        _asked.Remove(seat.Slot);
        // Refused alive: no more asks this visit (each ask would shut the window for the others for its confirm time, every draw).
        if (asked.Living && seat.Alive && seat.InSpawnRoom)
            _refusedVisit.Add(seat.Slot);
    }

    /// <summary>What a bot playing <paramref name="desired"/> gains by changing (<see cref="TFClassComposition.Change"/>), its own seat left out of <paramref name="counts"/>.</summary>
    private (TFClass To, float Gain) Gain(TFClass desired, int[] counts, int team)
    {
        counts[(int)desired]--;
        (TFClass to, float gain) = TFClassComposition.Change(desired, counts, StanceOf(team), Ready);
        counts[(int)desired]++;
        return (to, gain);
    }

    /// <summary>
    /// A change worth <paramref name="gain"/> asks for the window: held when it is shut or the bot's stay has not passed. A
    /// <paramref name="living"/> bot's hold is counted once a visit to his respawn room, as a death's is once a death.
    /// </summary>
    private bool Want(in TFClassSeat seat, TFClass to, float gain, float now, bool setup, float cooldownSeconds, float staySeconds, bool living = false)
    {
        if (!Clock.Open(now, cooldownSeconds, setup) || !Clock.Stayed(seat.Slot, now, staySeconds, setup))
        {
            if (!living || _roomHeld.Add(seat.Slot))
                Clock.Refused();
            return false;
        }

        _wants.Add((seat.Slot, to, gain));
        _wantsPlayer[seat.Slot] = seat.Player;
        return true;
    }

    /// <summary>
    /// Stock's <c>m_reevaluateClassTimer</c> (tf_bot_behavior.cpp:158-167) for the bot in <paramref name="slot"/>, alive in his respawn room:
    /// not started, it starts a draw of <see cref="ReevaluateLeast"/> to <see cref="ReevaluateMost"/> s and answers false; run out, it
    /// stops and answers true (the next frame in the room starts it again).
    /// </summary>
    private bool DrawRan(int slot, float now)
    {
        if (!_reevaluateAt.TryGetValue(slot, out float at))
        {
            _reevaluateAt[slot] = now + ReevaluateLeast + _draws.NextFloat() * (ReevaluateMost - ReevaluateLeast);
            return false;
        }

        if (now < at)
            return false;
        _reevaluateAt.Remove(slot);
        return true;
    }

    private void Ask(EntityHandle player, TFClass cls)
    {
        Picks++;
        commands.Run(player, Word(cls));
    }

    /// <summary>The team's classes as the scoreboard shows them (a person's too), each player's asked-for class first.</summary>
    private void CountTeams()
    {
        Array.Clear(_red);
        Array.Clear(_blue);
        int max = environment.Globals.IsAvailable ? environment.Globals.MaxClients : 0;
        for (int i = 1; i <= max; i++)
        {
            EntityHandle p = players.GetHandle(i);
            if (p == EntityHandle.None)
                continue;
            int team = players.GetTeam(p);
            if (team is not ((int)TFTeam.Red or (int)TFTeam.Blue))
                continue;
            TFClass c = carriers.Part<TFPlayerClass>(i)?.Desired ?? TFClass.Undefined;
            if (c == TFClass.Undefined)
                c = carriers.ClassOf(p);
            if (c is > TFClass.Undefined and < TFClass.CountAll)
                (team == (int)TFTeam.Red ? _red : _blue)[(int)c]++;
        }
    }

    /// <summary>
    /// Stock's CanChangeClass (tf_bot.cpp:1156-1163), the Engineer's arm: an Engineer with a sentry or a teleporter exit of
    /// his standing does not change class (the respawn would take them down). Read off the game's buildings by builder.
    /// </summary>
    public static bool HoldsClass(global::TF2.Server.Buildings.ITFBuildings buildings, EntityHandle player, TFClass desired)
        => desired == TFClass.Engineer
           && (buildings.OwnedBy(player, TFObjectType.Sentrygun, null).Any() || buildings.OwnedBy(player, TFObjectType.Teleporter, 1).Any());

    /// <summary>The word a bot that wants <paramref name="playerClass"/> sends: <c>joinclass soldier</c>.</summary>
    public static string Word(TFClass playerClass) => $"{TFJoinClassCommand.Verb} {TFClassNames.Raw(playerClass)}";
}
