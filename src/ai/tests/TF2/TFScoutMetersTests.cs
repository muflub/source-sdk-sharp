using SourceSharp.Abi;
using SourceSharp.Ai.Server.Senses;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using SourceSharp.Shared;
using TF2.Server.Player;
using TF2.Shared;
using TF2.Shared.Conditions;
using TF2.Shared.Player;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>The Scout's own HUD numbers (P7, scout.md §4.7 item 4): its drink meter, its hype and whether it is phased, and only a Scout's.</summary>
public sealed class TFScoutMetersTests
{
    private sealed class Players(TFPlayerNetState state) : ITFPlayerData
    {
        public TFPlayerNetState? Predicted(int playerIndex) => state;

        public TFPlayerNetState? Networked(int playerIndex) => state;
    }

    private sealed class Conditions(bool phased) : ITFPlayerConditions
    {
        public TFConditions? Of(int playerIndex) => null;

        public TFCondAdd Add(EntityHandle player, TFCond cond, float duration = TFConditions.Permanent, EntityHandle provider = default) => TFCondAdd.Refused;

        public bool Remove(EntityHandle player, TFCond cond, bool ignoreDuration = false) => false;

        public TFCondMask RemoveAll(EntityHandle player) => default;

        public bool InCond(EntityHandle player, TFCond cond) => phased && cond == TFCond.Phase;
    }

    private static readonly EntityHandle Bot = new(0x0001_0003u);

    private static List<TFMeter> Read(TFClass cls, bool phased)
    {
        var state = new TFPlayerNetState();
        state.BindLocal();
        (state.EnergyDrinkMeter, state.HypeMeter) = (64f, 30f);
        var into = new List<TFMeter>();
        new TFScoutMeters(new Players(state), new Conditions(phased), new NoKit(), Senses.FakeEngine.Of<IEnginePlayers>((m, a) => throw Senses.FakeEngine.Unasked(m)),
                          Senses.FakeEngine.Of<IEntityDirectory>((m, a) => throw Senses.FakeEngine.Unasked(m)),
                          Senses.FakeEngine.Of<IEngineEnvironment>((m, a) => throw Senses.FakeEngine.Unasked(m))).Read(Bot, cls, into);
        return into;
    }

    /// <summary>A kit with no thrown secondary: no bar, and nothing asked of the hands.</summary>
    private sealed class NoKit : global::TF2.Server.Econ.ITFOwnKit
    {
        public IReadOnlyList<global::TF2.Server.Econ.TFOwnKitItem> KitOf(int entIndex) => [];

        public int Version(int entIndex) => 1;
    }

    [Fact]
    public void AScoutsHudShowsItsDrinkItsHypeAndItsPhase()
        => Assert.Equal([new TFMeter(TFScoutMeters.Drink, 64f), new TFMeter(TFScoutMeters.Hype, 30f), new TFMeter(TFScoutMeters.Phased, 1f)], Read(TFClass.Scout, true));

    [Fact]
    public void AnotherClassShowsNoScoutMeter()
        => Assert.Empty(Read(TFClass.Soldier, true));

    /// <summary>
    /// Every reader of the meters chain stands at an order of its own: the chain refuses two at one number when it is first
    /// read (live, the lane's second run: "TFMedigunMeters and TFScoutMeters both declare HookOrder 0" from every bot's senses).
    /// </summary>
    [Fact]
    public void EveryMetersReaderHasAnOrderOfItsOwn()
    {
        Type[] readers = [.. typeof(SourceSharp.Ai.TF2.TFBotGame).Assembly.GetTypes().Where(t => typeof(ITFHudMeters).IsAssignableFrom(t) && t is { IsClass: true, IsAbstract: false })];
        int[] orders = [.. readers.Select(t => (System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t) as IOrderedHook)?.HookOrder ?? 0)];
        Assert.Contains(typeof(TFScoutMeters), readers);
        Assert.Contains(typeof(TFMedigunMeters), readers);
        Assert.Equal(orders.Length, orders.Distinct().Count());
    }

    /// <summary>
    /// TF2's server list composes with the Scout's meters in the HUD's chain beside the Medigun's: a reader registered "as"
    /// <see cref="ITFHudMeters"/> claimed the interface a second time and stopped the side's composition (live, the lane's
    /// first run: "ITFHudMeters is registered twice").
    /// </summary>
    [Fact]
    public void TF2sServerListComposesWithTheScoutsMeters()
    {
        var services = new ServiceContainer();
        IReadOnlyList<Type> registered = SideServices.Register(services, Side.Server,
            [.. typeof(TFServerActorFacts).Assembly.GetTypes(), .. typeof(VisionPass).Assembly.GetTypes(), .. typeof(SourceSharp.Ai.TF2.TFBotGame).Assembly.GetTypes()]);
        Assert.Contains(typeof(TFScoutMeters), registered);
        Assert.Contains(typeof(TFMedigunMeters), registered);
    }
}

/// <summary>
/// The Scout's thrown secondary's bar (round 3, <c>scout.bar</c>): Mad Milk's or the Flying Guillotine's effect bar, from the
/// weapon in hand or, holstered, off the networked item meters run on at its own recharge (stock's 20.1 s and 5.1 s).
/// </summary>
public sealed unsafe class TFScoutBarMeterTests : IDisposable
{
    private const int BotIndex = 2, GunKind = 70, CleaverKind = 72, MilkKind = 73;
    private static readonly EntityHandle Bot = new(0x0001_0002u), WeaponEntity = new(0x0001_0040u);

    private readonly CGlobalVarsRaw* _raw = (CGlobalVarsRaw*)System.Runtime.InteropServices.NativeMemory.AllocZeroed((nuint)sizeof(CGlobalVarsRaw));

    public void Dispose() => System.Runtime.InteropServices.NativeMemory.Free(_raw);

    private sealed class Env(nint raw) : IEngineEnvironment
    {
        public nint GetInterface(string name) => 0;

        public Globals Globals => new((CGlobalVarsRaw*)raw);
    }

    private sealed class Kits : global::TF2.Server.Econ.ITFOwnKit
    {
        public List<global::TF2.Server.Econ.TFOwnKitItem> Items { get; } = [];

        public IReadOnlyList<global::TF2.Server.Econ.TFOwnKitItem> KitOf(int entIndex) => Items;

        public int Version(int entIndex) => 1;
    }

    private sealed class Players(TFPlayerNetState state) : ITFPlayerData
    {
        public TFPlayerNetState? Predicted(int playerIndex) => state;

        public TFPlayerNetState? Networked(int playerIndex) => state;
    }

    private sealed class NoConditions : ITFPlayerConditions
    {
        public TFConditions? Of(int playerIndex) => null;

        public TFCondAdd Add(EntityHandle player, TFCond cond, float duration = TFConditions.Permanent, EntityHandle provider = default) => TFCondAdd.Refused;

        public bool Remove(EntityHandle player, TFCond cond, bool ignoreDuration = false) => false;

        public TFCondMask RemoveAll(EntityHandle player) => default;

        public bool InCond(EntityHandle player, TFCond cond) => false;
    }

    private readonly Kits _kits = new();
    private readonly TFPlayerNetState _own = new();
    private readonly SourceSharp.Server.SsWeapon _weapon = new();

    public TFScoutBarMeterTests()
    {
        _raw->maxClients = 8;
        _raw->interval_per_tick = 0.015f;
        _raw->curtime = 100f;
        _own.BindLocal();
        _weapon.State.BindLocal();
        _kits.Items.Add(new(TFLoadoutSlot.Primary, 13, "tf_weapon_scattergun", "tf_weapon_scattergun", GunKind, []));
        _weapon.State.WeaponTypeId = GunKind;
    }

    private float Bar()
    {
        var into = new List<TFMeter>();
        new TFScoutMeters(new Players(_own), new NoConditions(), _kits,
                          Senses.FakeEngine.Of<IEnginePlayers>((m, a) => m.Name == "GetActiveWeaponEntity" ? WeaponEntity : throw Senses.FakeEngine.Unasked(m)),
                          Senses.FakeEngine.Of<IEntityDirectory>((m, a) => m.Name == "Get" ? ((EntityHandle)a[0]! == WeaponEntity ? _weapon : null) : throw Senses.FakeEngine.Unasked(m)),
                          new Env((nint)_raw)).Read(Bot, TFClass.Scout, into);
        return into.Where(x => x.Name == TFScoutMeters.Bar).Select(x => x.Value).DefaultIfEmpty(-1f).Single();
    }

    /// <summary>The Flying Guillotine in hand: its own item meter, as its bar draws it.</summary>
    [Fact]
    public void ACleaverInHandShowsItsOwnMeter()
    {
        _kits.Items.Add(new(TFLoadoutSlot.Secondary, 812, "tf_weapon_cleaver", "tf_weapon_cleaver", CleaverKind, []));
        (_weapon.State.WeaponTypeId, _weapon.State.ItemMeter) = (CleaverKind, 0.6f);
        Assert.Equal(0.6f, Bar(), 3);
    }

    /// <summary>A holstered cleaver at half its bar 3 s ago is full (5.1 s a bar); a holstered milk so is not (20.1 s).</summary>
    [Fact]
    public void AHolsteredBarRunsOnAtItsOwnRecharge()
    {
        _kits.Items.Add(new(TFLoadoutSlot.Secondary, 812, "tf_weapon_cleaver", "tf_weapon_cleaver", CleaverKind, []));
        (_own.CarriedRows[2], _own.ItemMeters[2], _own.ItemMeterTimes[2]) = (CleaverKind + 1, 0.5f, 97f);
        float cleaver = Bar();
        _kits.Items[1] = new(TFLoadoutSlot.Secondary, 222, "tf_weapon_jar_milk", "tf_weapon_jar_milk", MilkKind, []);
        (_own.CarriedRows[2], _own.ItemMeters[2], _own.ItemMeterTimes[2]) = (MilkKind + 1, 0.5f, 97f);
        float milk = Bar();
        Assert.Equal(1f, cleaver, 3);
        Assert.InRange(milk, 0.6f, 0.7f);
    }

    /// <summary>A kit with no thrown secondary shows no bar.</summary>
    [Fact]
    public void NoThrownSecondaryShowsNoBar() => Assert.Equal(-1f, Bar());
}
