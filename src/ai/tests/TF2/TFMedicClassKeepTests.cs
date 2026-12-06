using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.Tests.Senses;
using SourceSharp.Server;
using SourceSharp.Server.Interop;
using TF2.Server.Medigun;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// Stock's class keep for a Medic (CTFBot::CanChangeClass, tf_bot.cpp:1164-1171): over a quarter of a charge on a living Medic's own
/// bar, the medigun in his hands, keeps his class; a quarter or less, another weapon in his hands, or a dead Medic (no active weapon in
/// stock), keeps nothing.
/// </summary>
public sealed class TFMedicClassKeepTests : IDisposable
{
    private const int BotIndex = 3;
    private static readonly EntityHandle Bot = new(0x0001_0000u | BotIndex);
    private readonly TestGlobals _globals = new(maxClients: 8);
    private float _charge;
    private string _hands = "tf_weapon_medigun";

    public void Dispose() => _globals.Dispose();

    private TFMedigunMeters Meters()
        => new(FakeEngine.Of<ITFMedigunWeapons>((m, a) => m.Name switch
        {
            "ChargeLevel" => (int)a[0]! == BotIndex ? _charge : 0f,
            "IsReleasing" => false,
            "HealingTargetIndex" => -1,
            _ => throw FakeEngine.Unasked(m),
        }), _globals);

    private IEnginePlayers Players()
        => FakeEngine.Of<IEnginePlayers>((m, a) => m.Name switch
        {
            "GetActiveWeapon" => (EntityHandle)a[0]! == Bot ? _hands : "",
            _ => throw FakeEngine.Unasked(m),
        });

    private bool Keeps(float charge, bool alive = true, TFClass desired = TFClass.Medic, string hands = "tf_weapon_medigun")
    {
        (_charge, _hands) = (charge, hands);
        return TFMedicClassKeep.Keeps(Meters(), Players(), Bot, desired, alive, []);
    }

    /// <summary>A living Medic whose bar shows 26 % keeps his class.</summary>
    [Fact]
    public void AMedicOverAQuarterChargeKeepsHisClass() => Assert.True(Keeps(0.26f));

    /// <summary>At exactly a quarter, stock's strict "more than" keeps nothing; nor does 10 %.</summary>
    [Fact]
    public void AMedicAtAQuarterChargeOrLessDoesNotKeepHisClass()
        => Assert.Equal((false, false), (Keeps(0.25f), Keeps(0.1f)));

    /// <summary>A dead Medic keeps nothing, even with a full bar: stock reads the active weapon, which a dead player does not have.</summary>
    [Fact]
    public void ADeadMedicKeepsNothingWhateverHisLastCharge()
        => Assert.Equal((false, true), (Keeps(1f, alive: false), Keeps(1f, alive: true)));

    /// <summary>
    /// Stock reads the active weapon's charge (<c>dynamic_cast&lt;CWeaponMedigun*&gt;( GetActiveTFWeapon() )</c>): a living Medic with a full bar
    /// holding his syringe gun or his saw keeps nothing; the control, the medigun in his hands, keeps.
    /// </summary>
    [Fact]
    public void AMedicWithoutHisMedigunInHandKeepsNothing()
        => Assert.Equal((false, false, true), (Keeps(1f, hands: "tf_weapon_syringegun_medic"), Keeps(1f, hands: "tf_weapon_bonesaw"), Keeps(1f)));

    /// <summary>Another class with a medigun's meter read keeps nothing by it.</summary>
    [Fact]
    public void OnlyAMedicIsKeptByTheCharge() => Assert.Equal((false, true), (Keeps(1f, desired: TFClass.Soldier), Keeps(1f)));

    private sealed class Commands : IBotClientCommand
    {
        public List<string> Sent { get; } = [];

        public void Run(EntityHandle bot, string command) => Sent.Add(command);
    }

    /// <summary>
    /// The pick counts a death whose change a keep stopped, once a death (the keep is read each frame): a dead Medic held two frames is
    /// one keep and no word sent; the control, not held, is weighed (his team of five Soldiers wants a class he is not) and no keep.
    /// </summary>
    [Fact]
    public void AKeptDeathIsCountedOnce()
    {
        (int Kept, int Sent) Run(bool holds)
        {
            var convars = new ConVarRegistry(new NamedConVars(new Dictionary<string, string>
            {
                ["ai_bot_classes_ready"] = "medic,engineer,heavy,pyro,demoman,scout", ["ai_bot_class_cooldown"] = "30", ["ai_bot_class_stay"] = "120",
            }));
            var sent = new Commands();
            var pick = new TFBotClassPick(null!, null!, null!, sent, null!, new TFBotPins(), convars.Declare<AiBotClassCooldownConVar>(),
                                          convars.Declare<AiBotClassStayConVar>(), convars.Declare<AiBotClassesReadyConVar>(), null!, null!, null!, null!, null!, null!);
            var red = new int[(int)TFClass.CountAll];
            red[(int)TFClass.Medic] = 2;
            red[(int)TFClass.Soldier] = 4;
            for (int frame = 0; frame < 2; frame++)
                pick.Step(10f + frame, false, [new TFClassSeat(3, Bot, (int)TFTeam.Red, TFClass.Medic, false, null, holds)], red, new int[(int)TFClass.CountAll], 30f, 120f, reevaluate: false);
            return (pick.Clock.Kept(TFClass.Medic), sent.Sent.Count);
        }

        Assert.Equal((1, 0), Run(holds: true));
        Assert.Equal(0, Run(holds: false).Kept);
    }
}
