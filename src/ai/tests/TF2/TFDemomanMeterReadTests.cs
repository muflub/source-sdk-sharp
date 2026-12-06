using SourceSharp.Abi;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using SourceSharp.Server;
using TF2.Server.Projectiles;
using TF2.Shared;
using TF2.Shared.Player;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Demoman's HUD reader's own lines (<see cref="TFDemomanMeters.Read"/>): the launcher's charge bar is the held weapon's,
/// read at the game's time, for a Demoman only.
/// </summary>
public sealed unsafe class TFDemomanMeterReadTests : IDisposable
{
    private const int BotIndex = 2;
    private static readonly EntityHandle Bot = new(0x0001_0002u), Held = new(0x0001_0040u), Other = new(0x0001_0041u);

    private readonly CGlobalVarsRaw* _raw = (CGlobalVarsRaw*)System.Runtime.InteropServices.NativeMemory.AllocZeroed((nuint)sizeof(CGlobalVarsRaw));
    private readonly TFPlayerNetState _own = new();
    private readonly SsWeapon _weapon = new(), _other = new();

    public void Dispose() => System.Runtime.InteropServices.NativeMemory.Free(_raw);

    private sealed class Env(nint raw) : IEngineEnvironment
    {
        public nint GetInterface(string name) => 0;

        public Globals Globals => new((CGlobalVarsRaw*)raw);
    }

    public TFDemomanMeterReadTests()
    {
        _raw->maxClients = 8;
        _raw->interval_per_tick = 0.015f;
        _raw->curtime = 100f;
        _own.BindLocal();
        _weapon.State.BindLocal();
        _other.State.BindLocal();
        _weapon.State.BehaviourMeter = 99f;   // the held launcher began its charge 1 s ago
        _other.State.BehaviourMeter = 98f;
    }

    private List<TFMeter> Read(TFClass cls = TFClass.Demoman)
    {
        var reader = new TFDemomanMeters(new TFStickyTray(null!),
                                         Senses.FakeEngine.Of<ITFPlayerData>((m, a) => m.Name == "Networked" ? ((int)a[0]! == BotIndex ? _own : null) : throw Senses.FakeEngine.Unasked(m)),
                                         Senses.FakeEngine.Of<IEnginePlayers>((m, a) => m.Name == "GetActiveWeaponEntity" ? Held : throw Senses.FakeEngine.Unasked(m)),
                                         Senses.FakeEngine.Of<IEntityDirectory>((m, a) => m.Name == "Get"
                                             ? (EntityHandle)a[0]! == Held ? _weapon : (EntityHandle)a[0]! == Other ? _other : null
                                             : throw Senses.FakeEngine.Unasked(m)),
                                         new Env((nint)_raw));
        var into = new List<TFMeter>();
        reader.Read(Bot, cls, into);
        return into;
    }

    private static float Of(List<TFMeter> m, string name) => m.Where(x => x.Name == name).Select(x => x.Value).DefaultIfEmpty(-1f).Single();

    /// <summary>The bar is the held weapon's (not another's): begun at 99 s, read at the game's 100 s, it shows 1 s.</summary>
    [Fact]
    public void TheBarIsTheHeldWeaponsAtTheGamesTime() => Assert.Equal(1f, Of(Read(), TFDemomanMeters.LauncherCharge), 3);

    /// <summary>The game's time moves the bar: at 101.5 s it shows 2.5 s.</summary>
    [Fact]
    public void TheBarRunsWithTheGamesTime()
    {
        _raw->curtime = 101.5f;
        Assert.Equal(2.5f, Of(Read(), TFDemomanMeters.LauncherCharge), 3);
    }

    /// <summary>A Soldier's HUD shows no Demoman bar.</summary>
    [Fact]
    public void OnlyADemomansHudShowsTheBar() => Assert.Equal(-1f, Of(Read(TFClass.Soldier), TFDemomanMeters.LauncherCharge));
}
