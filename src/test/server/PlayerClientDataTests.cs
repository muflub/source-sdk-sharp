using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using Xunit;

using static SourceSharp.Tests.TestServices;

namespace SourceSharp.Tests;

/// <summary>
/// Each player's PreThink once a command, on the command's clock, as stock's
/// <c>CPlayerMove::RunCommand</c> runs <c>RunPreThink</c> (player_command.cpp:415):
/// <see cref="PlayerClientData.OnCommand"/>, from the command loop's phase 0. It
/// ran once a frame at OnPreClientUpdate before, so a frame of two commands ran
/// one PreThink.
/// </summary>
public class PlayerClientDataTests
{
    private const int Slot = 3;
    private static readonly EntityHandle Self = new(0x010003);
    private static readonly EntityHandle Shooter = new(0x020007);

    private sealed class Directory(params SsPlayer[] players) : IEntityDirectory
    {
        public ScriptedEntity? Get(EntityHandle handle) => players.FirstOrDefault(p => p.Handle == handle);
        public ScriptedEntity? FindByName(string name) => null;
        public IEnumerable<ScriptedEntity> OfClass(string className) => className == EntityNames.Player ? players : [];
        public bool IsRegistered(string className) => false;
        public IReadOnlyList<ScriptedClassInfo> DescribeClasses() => [];
    }

    private static (PlayerClientData Thinks, SsPlayer Player, RecordingEngine Engine) Rig()
    {
        var engine = Fake();
        engine.Returns("Entities.GetHealth", 100)
              .Returns("Entities.GetIndex", Slot)
              .Returns("Entities.IsValid", true)
              .Returns("Entities.GetOrigin", Vector.Zero);
        var player = new SsPlayer(engine, engine, Impacts(engine), Fluid(), InfiniteAux(), PrintDamage(), messages: engine) { Handle = Self };
        player.BindAreas(Areas(engine));
        player.State.BindLocal();

        // The spawn's empty report, drained so each fact counts what it caused.
        player.UpdateClientData(0f);
        engine.Clear();
        return (new PlayerClientData(new Directory(player), new RecordingLog()), player, engine);
    }

    private static int DamageSends(RecordingEngine engine)
        => engine.AllOf("UserMessages.Send").Count(c => (string)c.Args[0]! == "Damage");

    [Fact]
    public void A_command_runs_the_players_PreThink()
    {
        var (thinks, player, engine) = Rig();
        player.OnDamaged(Shooter, 30f, DamageType.Bullet);

        thinks.OnCommand(Self, 10f);

        // The PreThink's client-data update sent the hit's Damage message.
        Assert.Equal((1L, 1), (thinks.Thinks, DamageSends(engine)));
    }

    [Fact]
    public void Two_commands_in_one_frame_run_two_PreThinks()
    {
        var (thinks, player, engine) = Rig();

        player.OnDamaged(Shooter, 30f, DamageType.Bullet);
        thinks.OnCommand(Self, 10f);
        player.OnDamaged(Shooter, 20f, DamageType.Bullet);
        thinks.OnCommand(Self, 10.015f);

        // Each command's PreThink sent the hit before it: two messages, not one for the frame.
        Assert.Equal((2L, 2), (thinks.Thinks, DamageSends(engine)));
    }

    [Fact]
    public void A_handle_that_is_no_player_is_not_thought()
    {
        var (thinks, player, engine) = Rig();
        player.OnDamaged(Shooter, 30f, DamageType.Bullet);

        thinks.OnCommand(Shooter, 10f);

        Assert.Equal((0L, 0), (thinks.Thinks, DamageSends(engine)));
    }

    [Fact]
    public void A_throwing_PreThink_costs_the_think_not_the_command_and_is_said_once()
    {
        // A player whose engine answers nothing its PreThink asks (a strict fake throws on the first read).
        var engine = Fake();
        var player = new SsPlayer(engine, engine, Impacts(engine), Fluid(), InfiniteAux(), PrintDamage(), messages: engine) { Handle = Self };
        var log = new RecordingLog();
        var thinks = new PlayerClientData(new Directory(player), log);

        thinks.OnCommand(Self, 10f);
        thinks.OnCommand(Self, 10.015f);

        // A think that threw did not finish, so it is not counted: the tool's per-command check sees it.
        Assert.Equal(0L, thinks.Thinks);
        Assert.Single(log.Lines, l => l.Warning && l.Text.Contains("PlayerClientData.OnCommand threw", StringComparison.Ordinal));
    }

    [Fact]
    public void Resetting_zeroes_the_count()
    {
        var (thinks, _, _) = Rig();
        thinks.OnCommand(Self, 10f);
        Assert.Equal(1L, thinks.Thinks);

        thinks.ResetThinks();

        Assert.Equal(0L, thinks.Thinks);
    }
}
