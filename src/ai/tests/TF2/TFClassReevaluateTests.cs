using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.Server.Senses;
using SourceSharp.Ai.TF2;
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
    /// The pick's two new parts are on the server: the game's respawn rooms registered by the TF2 game's and the AI's assemblies, and the
    /// convar a [ConVar] the registry binds (stock's name with ai_bot_ in front, default 1 as stock's). The control: a type no assembly
    /// registers is not.
    /// </summary>
    [Fact]
    public void TheReevaluationsPartsAreRegisteredOnTheServer()
    {
        var services = new ServiceContainer();
        SideServices.Register(services, Side.Server, [.. typeof(global::TF2.Server.Player.TFServerActorFacts).Assembly.GetTypes(),
                                                      .. typeof(VisionPass).Assembly.GetTypes(), .. typeof(TFBotGame).Assembly.GetTypes()]);
        Type[] parts = [.. typeof(TFBotClassPick).GetConstructors().Single().GetParameters().Select(p => p.ParameterType)];
        Assert.Contains(typeof(AiBotReevaluateClassInSpawnroomConVar), parts);
        Assert.Contains(typeof(global::TF2.Server.Entities.Rooms.ITFRespawnRooms), parts);
        var declared = (ConVarAttribute)Attribute.GetCustomAttribute(typeof(AiBotReevaluateClassInSpawnroomConVar), typeof(ConVarAttribute))!;
        Assert.Equal(("ai_bot_reevaluate_class_in_spawnroom", "1"), (declared.Name, declared.DefaultValue));
        Assert.True(services.IsRegistered(typeof(global::TF2.Server.Entities.Rooms.ITFRespawnRooms)));
        Assert.True(services.IsRegistered(typeof(TFBotClassPick)));
        Assert.False(services.IsRegistered(typeof(TFClassReevaluateTests)));
    }
}
