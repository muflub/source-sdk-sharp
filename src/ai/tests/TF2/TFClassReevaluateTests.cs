using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.Server.Senses;
using SourceSharp.Ai.TF2;
using SourceSharp.Ai.Tests.Senses;
using SourceSharp.Server;
using SourceSharp.Server.Interop;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// Stock's spawn-room class re-evaluation (tf_bot_behavior.cpp:152-173, <c>tf_bot_reevaluate_class_in_spawnroom</c>) in the class pick
/// (<see cref="TFBotClassPick.Step"/>): a living bot in its own respawn room weighs a change once a draw of 1 to 2 s has run, under the
/// window, its stay and its class keep. Every class is ready here, so a red team of Soldiers wants a Medic.
/// </summary>
public sealed class TFClassReevaluateTests
{
    private sealed class Commands : IBotClientCommand
    {
        public List<(EntityHandle Bot, string Command)> Sent { get; } = [];

        public void Run(EntityHandle bot, string command) => Sent.Add((bot, command));
    }

    private readonly Commands _commands = new();
    private readonly TFBotClassPick _pick;
    private const float Cooldown = 30f, Stay = 120f;

    public TFClassReevaluateTests()
    {
        var convars = new ConVarRegistry(new NamedConVars(new Dictionary<string, string>
        {
            ["ai_bot_classes_ready"] = "scout,sniper,demoman,medic,heavy,pyro,spy,engineer", ["ai_bot_class_cooldown"] = "30", ["ai_bot_class_stay"] = "120",
        }));
        _pick = new TFBotClassPick(null!, null!, null!, _commands, null!, new TFBotPins(), convars.Declare<AiBotClassCooldownConVar>(),
                                   convars.Declare<AiBotClassStayConVar>(), convars.Declare<AiBotClassesReadyConVar>(), null!, null!, null!, null!, null!, null!);
    }

    private static EntityHandle Player(int slot) => new(0x0001_0000u | (uint)slot);

    private static TFClassSeat Living(int slot, bool inRoom = true, bool holds = false, TFBotPin? pin = null)
        => new(slot, Player(slot), (int)TFTeam.Red, TFClass.Soldier, true, pin, holds, inRoom);

    private static int[] Red(int soldiers)
    {
        var counts = new int[(int)TFClass.CountAll];
        counts[(int)TFClass.Soldier] = soldiers;
        return counts;
    }

    private void Step(float now, bool reevaluate, params TFClassSeat[] seats)
        => _pick.Step(now, false, seats, Red(5), new int[(int)TFClass.CountAll], Cooldown, Stay, reevaluate);

    private int Changes => _commands.Sent.Count;

    /// <summary>
    /// The first frame in the room starts the draw (1 to 2 s): nothing under a second later, the change once two have passed, a
    /// <c>joinclass</c> the respawn room answers with a respawn as the class, counted as a living change.
    /// </summary>
    [Fact]
    public void ALivingBotInItsRespawnRoomChangesOnceTheDrawHasRun()
    {
        Step(10f, true, Living(3));
        Step(10.99f, true, Living(3));
        Assert.Equal(0, Changes);
        Step(12f, true, Living(3));
        Assert.Equal((Player(3), "joinclass medic"), _commands.Sent.Single());
        Assert.Equal((1, 1), (_pick.Clock.Changes, _pick.Clock.Reevaluated));
    }

    /// <summary><c>ai_bot_reevaluate_class_in_spawnroom 0</c>: the living never change, the same frames as the control's.</summary>
    [Fact]
    public void WithTheConVarOffTheLivingNeverChange()
    {
        Step(10f, false, Living(3));
        Step(12f, false, Living(3));
        Assert.Equal(0, Changes);
    }

    /// <summary>Out of his respawn room a living bot does not weigh a change, however long it has been.</summary>
    [Fact]
    public void OutOfTheRespawnRoomTheLivingDoNotChange()
    {
        Step(10f, true, Living(3, inRoom: false));
        Step(30f, true, Living(3, inRoom: false));
        Assert.Equal(0, Changes);
    }

    /// <summary>
    /// The draw is not started again on leaving the room (stock's timer is invalidated only when it has run): started at 10 s, out of
    /// the room at 11 s, back at 20 s, the bot changes on that frame.
    /// </summary>
    [Fact]
    public void TheDrawRunsOnOutOfTheRoom()
    {
        Step(10f, true, Living(3));
        Step(11f, true, Living(3, inRoom: false));
        Assert.Equal(0, Changes);
        Step(20f, true, Living(3));
        Assert.Equal(1, Changes);
    }

    /// <summary>The class keep (stock's CanChangeClass) stops a change the room would make, counted as a keep; the control, not held, changes.</summary>
    [Fact]
    public void TheClassKeepStopsALivingChange()
    {
        Step(10f, true, Living(3, holds: true));
        Step(12f, true, Living(3, holds: true));
        Assert.Equal((0, 1), (Changes, _pick.Clock.Kept(TFClass.Soldier)));
        Step(14f, true, Living(3));
        Step(16f, true, Living(3));
        Assert.Equal(1, Changes);
    }

    /// <summary>The window holds a living change as it holds a dead one: a second bot's draw run within the cooldown is held.</summary>
    [Fact]
    public void TheWindowHoldsALivingChange()
    {
        Step(10f, true, Living(3));
        Step(12f, true, Living(3));
        Step(13f, true, Living(4));
        Step(15f, true, Living(4));
        Assert.Equal((1, 1), (Changes, _pick.Clock.Held));
        // The control: past the window the same bot's next run is a change.
        Step(45f, true, Living(4));
        Step(47f, true, Living(4));
        Assert.Equal(2, Changes);
    }

    /// <summary>
    /// A change the game refused takes its stamps back (the r5med row: the pick never read what <c>joinclass</c> answered): bot 3 asks for
    /// the Medic at 12 s and his seat still shows the Soldier at 13 s, so the change is not counted (changes, reevaluated), and the window it
    /// would have shut lets bot 4 change at 15 s; the control, bot 3 seen as a Medic at 12.2 s, keeps the change and bot 4 is held.
    /// </summary>
    [Fact]
    public void ARefusedChangeTakesItsStampsBack()
    {
        (int Changes, int Reevaluated, int Held, int TakenBack, int Sent) Run(bool took)
        {
            var commands = new Commands();
            var convars = new ConVarRegistry(new NamedConVars(new Dictionary<string, string>
            {
                ["ai_bot_classes_ready"] = "scout,sniper,demoman,medic,heavy,pyro,spy,engineer",
            }));
            var pick = new TFBotClassPick(null!, null!, null!, commands, null!, new TFBotPins(), null!, null!, convars.Declare<AiBotClassesReadyConVar>(),
                                          null!, null!, null!, null!, null!, null!);
            void At(float now, params TFClassSeat[] seats) => pick.Step(now, false, seats, Red(5), new int[(int)TFClass.CountAll], Cooldown, Stay, true);
            At(10f, Living(3));
            At(12f, Living(3));
            At(12.2f, Living(3) with { Desired = took ? TFClass.Medic : TFClass.Soldier });
            At(13f, Living(3) with { Desired = took ? TFClass.Medic : TFClass.Soldier }, Living(4));
            At(15f, Living(4));
            return (pick.Clock.Changes, pick.Clock.Reevaluated, pick.Clock.Held, pick.Clock.TakenBack, commands.Sent.Count);
        }

        Assert.Equal(((1, 1, 0, 1, 2), (1, 1, 1, 0, 1)), (Run(took: false), Run(took: true)));
    }

    private static TFClassSeat NewPlayer(TFClassSeat seat) => seat with { Player = new EntityHandle(0x0002_0000u | (uint)seat.Slot) };

    /// <summary>
    /// A refused change ends the asking for the visit (the Fable review of r5med4, finding 4: each ask shut the window for the others):
    /// bot 3's change refused (his seat stays a Soldier), he stands in the room 10 s to 30 s and asks once; out of the room and back, he
    /// asks again.
    /// </summary>
    [Fact]
    public void ARefusedBotAsksNoMoreThisVisit()
    {
        for (float t = 10f; t <= 30f; t += 0.5f)
            Step(t, true, Living(3));
        Assert.Equal(1, Changes);
        Step(31f, true, Living(3, inRoom: false));
        for (float t = 32f; t <= 36f; t += 0.5f)
            Step(t, true, Living(3));
        Assert.Equal(2, Changes);
    }

    /// <summary>
    /// A take-back restores only its own stamps (finding 4): with a 0.2 s window, bot 3's change at 12 s (refused) and dead bot 4's at
    /// 12.3 s (taken), bot 3's take-back at 13 s leaves the window's last change at 12.3 s.
    /// </summary>
    [Fact]
    public void ATakeBackLeavesALaterChangesStamp()
    {
        void At(float now, params TFClassSeat[] seats) => _pick.Step(now, false, seats, Red(5), new int[(int)TFClass.CountAll], 0.2f, Stay, true);
        At(10f, Living(3));
        At(12f, Living(3));
        At(12.3f, Living(3), new TFClassSeat(4, Player(4), (int)TFTeam.Red, TFClass.Soldier, false, null));
        At(12.5f, Living(3), new TFClassSeat(4, Player(4), (int)TFTeam.Red, TFClass.Medic, false, null));
        At(13f, Living(3));
        Assert.Equal((1, 12.3f), (_pick.Clock.TakenBack, _pick.Clock.LastAt));
    }

    /// <summary>
    /// A change asked by a bot who then left the game is not taken back by the next player in his slot (finding 4): bot 3 asks at 12 s,
    /// another player sits in slot 3 at 12.2 s still a Soldier, and nothing is taken back.
    /// </summary>
    [Fact]
    public void ANewPlayerInTheSlotTakesNothingBack()
    {
        Step(10f, true, Living(3));
        Step(12f, true, Living(3));
        Step(12.2f, true, NewPlayer(Living(3)));
        Step(13f, true, NewPlayer(Living(3)));
        Assert.Equal((0, 1), (_pick.Clock.TakenBack, _pick.Clock.Changes));
    }

    /// <summary>
    /// The hold and the keep are counted once a visit each (the Fable review of r5med4, finding 8: one set served both): dead bot 4's change
    /// at 10 s shuts the window; bot 3 in the room is kept by his class keep, then, the keep let go, held by the window: one of each.
    /// </summary>
    [Fact]
    public void AKeepThenAHoldInOneVisitCountBoth()
    {
        Step(10f, true, new TFClassSeat(4, Player(4), (int)TFTeam.Red, TFClass.Soldier, false, null), Living(3, holds: true));
        for (float t = 10.5f; t <= 14f; t += 0.5f)
            Step(t, true, Living(3, holds: true));
        for (float t = 14.5f; t <= 20f; t += 0.5f)
            Step(t, true, Living(3));
        Assert.Equal((1, 1), (_pick.Clock.Kept(TFClass.Soldier), _pick.Clock.Held));
    }

    /// <summary>
    /// A bot gone from the game takes his once-a-visit marks with him (finding 8): bot 3's keep counted, another player in slot 3 standing in
    /// the room with the class keep is counted again.
    /// </summary>
    [Fact]
    public void ANewPlayerInTheSlotCountsHisOwnKeep()
    {
        for (float t = 10f; t <= 14f; t += 0.5f)
            Step(t, true, Living(3, holds: true));
        for (float t = 14.5f; t <= 18f; t += 0.5f)
            Step(t, true, NewPlayer(Living(3, holds: true)));
        Assert.Equal(2, _pick.Clock.Kept(TFClass.Soldier));
    }

    /// <summary>
    /// A living bot's keep is counted once a visit to his respawn room (the r5med row: each draw was counted): held there through three
    /// draws (10 s to 20 s) it is one; out of the room and back, a second visit's keep is another.
    /// </summary>
    [Fact]
    public void ALivingKeepIsCountedOnceAVisit()
    {
        for (float t = 10f; t <= 20f; t += 0.5f)
            Step(t, true, Living(3, holds: true));
        Assert.Equal(1, _pick.Clock.Kept(TFClass.Soldier));
        Step(21f, true, Living(3, inRoom: false, holds: true));
        for (float t = 22f; t <= 26f; t += 0.5f)
            Step(t, true, Living(3, holds: true));
        Assert.Equal((2, 0), (_pick.Clock.Kept(TFClass.Soldier), Changes));
    }

    /// <summary>
    /// A living bot's refusal by the window is counted once a visit: bot 3 changes at 12 s, bot 4 waits in the room through the window's
    /// draws (13 s to 30 s) and is held once; out and back in, once more.
    /// </summary>
    [Fact]
    public void ALivingHoldIsCountedOnceAVisit()
    {
        Step(10f, true, Living(3));
        Step(12f, true, Living(3));
        for (float t = 13f; t <= 30f; t += 0.5f)
            Step(t, true, Living(4));
        Assert.Equal((1, 1), (Changes, _pick.Clock.Held));
        Step(31f, true, Living(4, inRoom: false));
        for (float t = 32f; t <= 36f; t += 0.5f)
            Step(t, true, Living(4));
        Assert.Equal((1, 2), (Changes, _pick.Clock.Held));
    }

    /// <summary>
    /// A death starts the draw again (stock rebuilds the bot's behaviour at every spawn, NextBotPlayer.h:550): a draw started at 10 s and
    /// run out while he was out of the room is not carried over his death, so back in the room at 30 s he waits a new 1 to 2 s, and changes
    /// by 32 s. (The dead seat holds his class, so the death itself makes no change.)
    /// </summary>
    [Fact]
    public void TheDrawStartsAgainAfterADeath()
    {
        Step(10f, true, Living(3));
        Step(11f, true, Living(3, inRoom: false));
        Step(20f, true, new TFClassSeat(3, Player(3), (int)TFTeam.Red, TFClass.Soldier, false, null, HoldsClass: true));
        Step(30f, true, Living(3));
        Assert.Equal(0, Changes);
        Step(32f, true, Living(3));
        Assert.Equal(1, Changes);
    }

    /// <summary>A pick with the frame's reads (<see cref="TFBotClassPick.Seat"/>): the bot's life and team, the respawn rooms, and the convar.</summary>
    private static (TFBotClassPick Pick, List<bool> Asked) Reading(bool on, bool alive)
    {
        var asked = new List<bool>();
        var convars = new ConVarRegistry(new NamedConVars(new Dictionary<string, string> { ["ai_bot_reevaluate_class_in_spawnroom"] = on ? "1" : "0" }));
        IEnginePlayers players = FakeEngine.Of<IEnginePlayers>((m, a) => m.Name switch
        {
            "IsAlive" => alive,
            "GetTeam" => (int)TFTeam.Red,
            _ => throw FakeEngine.Unasked(m),
        });
        var rooms = FakeEngine.Of<global::TF2.Server.Entities.Rooms.ITFRespawnRooms>((m, a) =>
        {
            if (m.Name != "InRespawnRoom")
                throw FakeEngine.Unasked(m);
            asked.Add((bool)a[1]!);
            return (bool)a[1]!;
        });
        var pick = new TFBotClassPick(null!, players, null!, new Commands(), null!, new TFBotPins(), null!, null!, null!, null!, null!, null!, null!,
                                      convars.Declare<AiBotReevaluateClassInSpawnroomConVar>(), rooms);
        return (pick, asked);
    }

    /// <summary>
    /// The frame's read of a bot (what OnPostThink seats): alive, with the convar on, the respawn rooms are asked for his own team's room
    /// only (sameTeamOnly), and he is seated in it; with the convar off, or dead, the rooms are not asked and he is not.
    /// </summary>
    [Fact]
    public void TheFrameSeatsALivingBotInHisOwnTeamsRoomWithTheConVarOn()
    {
        (TFBotClassPick on, List<bool> askedOn) = Reading(on: true, alive: true);
        TFClassSeat seat = on.Seat(3, Player(3), TFClass.Soldier, null);
        Assert.Equal((true, true, (int)TFTeam.Red), (seat.InSpawnRoom, seat.Alive, seat.Team));
        Assert.Equal([true], askedOn);

        (TFBotClassPick off, List<bool> askedOff) = Reading(on: false, alive: true);
        Assert.False(off.Seat(3, Player(3), TFClass.Soldier, null).InSpawnRoom);
        (TFBotClassPick dead, List<bool> askedDead) = Reading(on: true, alive: false);
        Assert.False(dead.Seat(3, Player(3), TFClass.Soldier, null).InSpawnRoom);
        Assert.Equal((0, 0), (askedOff.Count, askedDead.Count));
    }

    /// <summary>The frame's measure counts the room tests asked (the r5med row: 3.3 µs a test live): one for the living bot with the convar on, none off or dead.</summary>
    [Fact]
    public void TheFramesMeasureCountsTheRoomTestsAsked()
    {
        (TFBotClassPick on, _) = Reading(on: true, alive: true);
        (TFBotClassPick off, _) = Reading(on: false, alive: true);
        (TFBotClassPick dead, _) = Reading(on: true, alive: false);
        foreach (TFBotClassPick pick in new[] { on, off, dead })
            pick.Seat(3, Player(3), TFClass.Soldier, null);
        Assert.Equal((1L, 0L, 0L), (on.RoomTests, off.RoomTests, dead.RoomTests));
    }

    /// <summary>
    /// A class changed alive (the respawn room's re-evaluation) ends the old play's life (the Fable review of r5med, finding 4): a Medic
    /// with a full bar says "ÜberCharge ready!", becomes a Soldier alive and a Medic again with the bar still full, and says it again
    /// (his life's state, the bar's last reading, began anew); the control, a Medic who plays on, says it once.
    /// </summary>
    [Fact]
    public void ALivingClassChangeEndsTheOldLife()
    {
        long ReadySaid(bool changes)
        {
            TFField f = TFMedicTests.Field(TFMedicTests.Hud(charge: 1f));
            SelfState As(TFClass c) => TFField.Self(new AiVector(300f, 256f, 0f), health: 150, weapon: TFMedicTests.Medigun, clip: 0, playerClass: c);
            for (int k = 0; k < 3; k++)
                f.Step(As(TFClass.Medic), TFField.Ctf());
            for (int k = 0; k < 3; k++)
                f.Step(As(changes ? TFClass.Soldier : TFClass.Medic), TFField.Ctf());
            for (int k = 0; k < 3; k++)
                f.Step(As(TFClass.Medic), TFField.Ctf());
            return f.Decider.ClassCounters().Single(c => c.Key == "medic.ready_said").Value;
        }

        Assert.Equal((2L, 1L), (ReadySaid(changes: true), ReadySaid(changes: false)));
    }

    /// <summary>The bot's first life as <paramref name="first"/>, then three decides changed alive to <paramref name="then"/> or killed.</summary>
    private static TFField EndedAs(TFClass first, TFClass then, bool dies)
    {
        bool medic = first == TFClass.Medic;
        TFField f = medic ? TFMedicTests.Field(TFMedicTests.Hud(charge: 1f)) : new TFField();
        SelfState As(TFClass c) => TFField.Self(new AiVector(300f, 256f, 0f), health: 150, weapon: medic ? TFMedicTests.Medigun : TFField.Launcher, clip: 0, playerClass: c);
        var foe = TFMedicTests.Foe(new ActorId(9, 0x4000_0001), new AiVector(900f, 256f, 0f));
        for (int k = 0; k < 5; k++)
            f.StepDrawn(As(first), TFField.Ctf(), foe);
        for (int k = 0; k < 3; k++)
            f.StepDrawn(dies ? As(first) with { Flags = SelfFlags.None } : As(then), TFField.Ctf());
        return f;
    }

    private static long Count(TFField f, string key) => f.Decider.ClassCounters().Single(c => c.Key == key).Value;

    /// <summary>A Medic with a full bar who becomes a Soldier alive drops no Über (the Fable review of r5med, second round, a row); killed, he does.</summary>
    [Fact]
    public void ALivingClassChangeDropsNoUber()
        => Assert.Equal((0L, 1L), (Count(EndedAs(TFClass.Medic, TFClass.Soldier, dies: false), "medic.dropped"),
                                   Count(EndedAs(TFClass.Medic, TFClass.Soldier, dies: true), "medic.dropped")));

    /// <summary>A Spy who becomes a Soldier alive has no life counted (the Fable review of r5med, second round, a row); killed, he has.</summary>
    [Fact]
    public void ALivingClassChangeLosesNoSpyLife()
        => Assert.Equal((0L, 1L), (Count(EndedAs(TFClass.Spy, TFClass.Soldier, dies: false), "spy.lives"),
                                   Count(EndedAs(TFClass.Spy, TFClass.Soldier, dies: true), "spy.lives")));

    /// <summary>A Soldier fighting a Soldier who becomes a Medic alive has no death facing him counted (the Fable review of r5med, second round, a row); killed, he has.</summary>
    [Fact]
    public void ALivingClassChangeFacesNoSoldierDeath()
        => Assert.Equal((0L, 1L), (Count(EndedAs(TFClass.Soldier, TFClass.Medic, dies: false), "soldier.deaths_facing_soldier"),
                                   Count(EndedAs(TFClass.Soldier, TFClass.Medic, dies: true), "soldier.deaths_facing_soldier")));

    /// <summary>
    /// A Soldier's class changed alive is not in the decider's deaths (the Fable review of r5med, third round, finding 2: the jump rule's
    /// death total): a Soldier who becomes a Medic alive leaves <see cref="TFDecider.Deaths"/> at 0; the control, the Soldier killed, counts 1.
    /// </summary>
    [Fact]
    public void ALivingClassChangeIsNotInTheDecidersDeaths()
    {
        int Deaths(bool dies)
        {
            var f = new TFField();
            SelfState Me(TFClass c) => TFField.Self(new AiVector(300f, 256f, 0f), playerClass: c);
            for (int k = 0; k < 5; k++)
                f.Step(Me(TFClass.Soldier), TFField.Ctf());
            for (int k = 0; k < 3; k++)
                f.Step(dies ? Me(TFClass.Soldier) with { Flags = SelfFlags.None } : Me(TFClass.Medic), TFField.Ctf());
            return f.Decider.Deaths;
        }

        Assert.Equal((0, 1), (Deaths(dies: false), Deaths(dies: true)));
    }

    /// <summary>
    /// A Medic whose class changes alive over his class keep (a full bar) is not counted as dying over it (the Fable review of r5med, third
    /// round, finding 4): <c>medic.died_over_keep</c> 0; the control, the same Medic killed, 1.
    /// </summary>
    [Fact]
    public void ALivingClassChangeIsNoMedicDeathOverHisKeep()
    {
        long OverKeep(bool dies)
        {
            TFField f = TFMedicTests.Field(TFMedicTests.Hud(charge: 1f));
            SelfState As(TFClass c) => TFField.Self(new AiVector(300f, 256f, 0f), health: 150, weapon: TFMedicTests.Medigun, clip: 0, playerClass: c);
            for (int k = 0; k < 3; k++)
                f.Step(As(TFClass.Medic), TFField.Ctf());
            for (int k = 0; k < 3; k++)
                f.Step(dies ? As(TFClass.Medic) with { Flags = SelfFlags.None } : As(TFClass.Soldier), TFField.Ctf());
            return f.Decider.ClassCounters().Single(c => c.Key == "medic.died_over_keep").Value;
        }

        Assert.Equal((0L, 1L), (OverKeep(dies: false), OverKeep(dies: true)));
    }

    /// <summary>A pinned bot never changes in his respawn room.</summary>
    [Fact]
    public void APinnedBotNeverChangesInTheRoom()
    {
        var pin = new TFBotPin(new ActorId(3, 1), 7, TFClass.Soldier, "");
        Step(10f, true, Living(3, pin: pin));
        Step(12f, true, Living(3, pin: pin));
        Assert.Equal((0, 0), (Changes, _pick.Clock.Held));
    }

    /// <summary>
    /// The pick built by the server's own container (the TF2 game's, the AI's and the core's registrations): every part it asks for is
    /// the registered one, and only what no assembly registers (the engine's, the convars' registry) is filled with a stand-in, found by
    /// the container's own "cannot be constructed" answers. The game's respawn rooms and the Medic's meters come from the registrations,
    /// never a stand-in.
    /// </summary>
    [Fact]
    public void TheServersContainerBuildsThePick()
    {
        var services = new ServiceContainer();
        Type[] all = [.. typeof(global::TF2.Server.Player.TFServerActorFacts).Assembly.GetTypes(), .. typeof(VisionPass).Assembly.GetTypes(),
                      .. typeof(TFBotGame).Assembly.GetTypes()];
        SideServices.Register(services, Side.Server, all);
        List<Type> filled = Fill(services, typeof(TFBotClassPick), all);
        Assert.IsType<TFBotClassPick>(services.Resolve(typeof(TFBotClassPick)));
        Assert.DoesNotContain(typeof(global::TF2.Server.Entities.Rooms.ITFRespawnRooms), filled);
        Assert.DoesNotContain(typeof(SourceSharp.Ai.TF2.Senses.TFMedigunMeters), filled);
        Assert.DoesNotContain(typeof(TFBotPins), filled);
    }

    /// <summary>Resolves <paramref name="wanted"/>, filling each parameter the container says nothing registers with a stand-in that answers defaults, and standing in whole a part whose constructor works over those defaults; answers what was filled.</summary>
    internal static List<Type> Fill(ServiceContainer services, Type wanted, Type[] types)
    {
        var filled = new List<Type>();
        var parse = new System.Text.RegularExpressions.Regex("^(\\S+) cannot be constructed: parameter '([^']+)' cannot be filled because no service is registered for (\\S+)$");
        for (int round = 0; round < 500; round++)
        {
            try
            {
                services.Resolve(wanted);
                return filled;
            }
            catch (ServiceResolutionException e)
            {
                var m = parse.Match(e.Message);
                Assert.True(m.Success, e.Message);
                Type owner = types.Concat(AppDomain.CurrentDomain.GetAssemblies().SelectMany(SafeTypes))
                                  .First(t => t.Name == m.Groups[1].Value && t.GetConstructors().Any(c => c.GetParameters().Any(p => p.Name == m.Groups[2].Value)));
                Type need = owner.GetConstructors().SelectMany(c => c.GetParameters()).First(p => p.Name == m.Groups[2].Value).ParameterType;
                object stand = need.IsInterface
                    ? typeof(System.Reflection.DispatchProxy).GetMethod(nameof(System.Reflection.DispatchProxy.Create), 2, Type.EmptyTypes)!
                        .MakeGenericMethod(need, typeof(Quiet)).Invoke(null, null)!
                    : System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(need);
                services.AddInstance(need, stand);
                filled.Add(need);
            }
            catch (Exception e) when (e is not ServiceResolutionException && e is not Xunit.Sdk.XunitException)
            {
                // A constructor of the graph that does work over a stand-in's defaults: that part is stood in whole, as itself and
                // under each interface the container knows it by.
                Type broke = new System.Diagnostics.StackTrace(e.GetBaseException()).GetFrames()
                                 .Select(f => f.GetMethod()).First(mb => mb is System.Reflection.ConstructorInfo)!.DeclaringType!;
                object stand = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(broke);
                foreach (Type known in broke.GetInterfaces().Append(broke).Where(services.IsRegistered))
                {
                    services.AddInstance(known, stand);
                    filled.Add(known);
                }
            }
        }

        throw new InvalidOperationException("the fill did not settle");
    }

    /// <summary>A stand-in that answers every call with its return type's default (a constructor of the graph may ask one).</summary>
    public class Quiet : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args) =>
            method is null || method.ReturnType == typeof(void) || !method.ReturnType.IsValueType ? null : Activator.CreateInstance(method.ReturnType);
    }

    private static IEnumerable<Type> SafeTypes(System.Reflection.Assembly a)
    {
        try
        {
            return a.GetTypes();
        }
        catch (System.Reflection.ReflectionTypeLoadException e)
        {
            return e.Types.Where(t => t is not null)!;
        }
    }
}
