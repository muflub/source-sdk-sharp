using System.Diagnostics;
using SourceSharp.Abi;
using SourceSharp.Host.Sdk;
using SourceSharp.Server;
using TF2.Descent.Ai.Level;
using TF2.Descent.Shared;

namespace TF2.Descent.Server.Level;

/// <summary>
/// The level as data (plan_descent_logic WO1): what the server knows of the Descent level it is
/// on. Null on the town and on any map that is not a generated level.
/// </summary>
public interface ILevelData
{
    /// <summary>The current level, read when its entities exist; null on the town, on another map, and between levels.</summary>
    LevelData? Current { get; }

    /// <summary>
    /// The current level as the horde sees it (<see cref="LevelAdapters.ToHorde(LevelData, ulong, string?)"/>),
    /// rolled from the level's seed; null while <see cref="Current"/> is, or while it has no seed (a
    /// hosted level before Booting answers).
    /// </summary>
    HordeLevel? Horde { get; }
}

/// <summary>
/// Reads each Descent level's <c>.nav3d</c> and <c>.map2d</c> once its entities exist, keeps
/// them as <see cref="LevelData"/>, and says what it read in one line
/// (<see cref="LevelSummary.LoadLine"/>). The seed is the map name's on an unhosted level
/// (<c>tf2_descent-&lt;d&gt;-s&lt;seed&gt;</c>) and Booting's instance seed on a hosted one, which
/// replaces it when it answers.
/// </summary>
[HotReload(HotReload.Carried, "the level before, the count and Booting's seed; the level read again from its files")]
[SideService(Side.Server, As = [typeof(ILevelData)])]
public sealed class LevelService(IEngineFiles files, ILog log) : ILevelData, IGameLifecycle, IHostBootHook, IOrderedHook, ISaveCustom
{
    /// <summary>A hot reload (plan_descent_logic L35): the level before this one, the level count and Booting's seed; the level itself is read again from its files.</summary>
    private (string? Previous, int Serial, ulong? Boot)? _carried;

    void ISaveCustom.OnSave(ISaveWriter writer)
    {
        writer.Write("serial", Serial);
        if (_previousMap is { } previous)
            writer.Write("previous", previous);
        if (_bootSeed is { } boot)
            writer.Write("boot", boot.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    void ISaveCustom.OnRestore(ISaveReader reader)
    {
        if (!reader.Has("serial"))
            return;
        _carried = (reader.Has("previous") ? reader.ReadString("previous") : null, reader.ReadInt("serial"),
                    reader.Has("boot") ? ulong.Parse(reader.ReadString("boot"), System.Globalization.CultureInfo.InvariantCulture) : null);
    }

    /// <summary>The reloaded build under the level: the level read again from its files, as its init read it, its seed Booting's when hosted.</summary>
    public void OnLevelCarried(string mapName)
    {
        var carried = _carried ?? (null, 0, null);
        _carried = null;
        _map = carried.Previous;
        _bootSeed = carried.Boot;
        Serial = Math.Max(0, carried.Serial - 1);
        OnLevelInit(mapName);
    }

    /// <summary>
    /// After the host service (<see cref="HostService"/> at +10) and before the mode's and the
    /// horde's level work, which read <see cref="Current"/>.
    /// </summary>
    public const int Order = ModStages.First + 50;

    public int LifecycleOrder => Order;

    public int HookOrder => Order;

    private string? _map;
    private string? _previousMap;
    private ulong? _bootSeed;
    private HordeLevel? _horde;

    public LevelData? Current { get; private set; }

    public HordeLevel? Horde => _horde ??= Current is { Seed: not null } level ? LevelAdapters.ToHorde(level) : null;

    /// <summary>Counts levels read, so a consumer that keeps per-level state can tell one level from the next.</summary>
    public int Serial { get; private set; }

    /// <summary>
    /// Whether this map was reached by going up from a Descent level in this process: the town a
    /// party returns to (mine plan D2). A server cannot tell for a player who joined it fresh.
    /// </summary>
    public bool ReturnedFromLevel => _previousMap is { } previous && LevelNames.IsLevel(previous) && _map is { } map && !LevelNames.IsLevel(map);

    /// <summary>
    /// Whether this level was reached by going up from a deeper level in this process (a level's way
    /// up leads to the level above, the user's ruling of 2026-11-15): its heroes arrive at its way
    /// down. A server cannot tell for a player who joined it fresh, nor for a hop between processes.
    /// </summary>
    public bool CameUp => _previousMap is { } previous && _map is { } map && LevelNames.IsLevel(map) && LevelNames.Depth(previous) > LevelNames.Depth(map);

    public void OnLevelInit(string mapName)
    {
        _previousMap = _map;
        _map = mapName;
        _horde = null;
        Current = null;
        Serial++;
        if (!LevelNames.IsLevel(mapName))
            return;

        ulong? seed = _bootSeed ?? LevelNames.Seed(mapName);
        string from = _bootSeed is not null ? "booting" : seed is not null ? "map name" : "not yet: Booting has not answered";
        var clock = Stopwatch.StartNew();
        LevelData level = LevelReader.Read(new LevelFiles(mapName, LevelNames.Depth(mapName), seed, from,
            files.ReadGameFileBytes($"maps/{mapName}.nav3d"), files.ReadGameFileBytes($"maps/{mapName}.map2d")));
        clock.Stop();
        Current = level;
        log.Msg(LevelSummary.LoadLine(level, clock.Elapsed));
        foreach (string note in level.Notes)
            log.Msg($"[TF2Descent/Level] {mapName}: {note}\n");
    }

    public void OnLevelShutdown()
    {
        _bootSeed = null;
        _horde = null;
        Current = null;
    }

    /// <summary>A hosted level's rolls replay from Booting's instance seed (the host's <c>KillRoll</c> seed).</summary>
    public void OnBooted(BootInfo info)
    {
        _bootSeed = info.InstanceSeed;
        if (Current is not { } level)
            return;
        Current = level with
        {
            Seed = info.InstanceSeed,
            SeedFrom = "booting",
            Sources = level.Sources.SetItem(LevelPiece.Seed, PieceSource.Shipped),
        };
        _horde = null;
        log.Msg($"[TF2Descent/Level] {level.Map}: seed {info.InstanceSeed} from booting\n");
    }
}
