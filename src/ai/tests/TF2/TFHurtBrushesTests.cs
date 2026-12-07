using SourceSharp.Ai.TF2;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Trees;
using SourceSharp.Tests;
using TF2.Shared;
using Xunit;
using static SourceSharp.Ai.Tests.TF2.TFPyroTests;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// A trigger_hurt's brushes, where the map's are read (<see cref="TFHurtBrushes"/>): a sloped kill brush's box covers floors its
/// brush does not (cp_mossrock east of trigger_hurt model 66: 13 lethal shoves in 20 trials and no death at a62560c1a7).
/// </summary>
public sealed class TFHurtBrushesTests
{
    private const string Mossrock = "reads cp_mossrock.bsp from the TF2 content `make setup` links, which a runner does not have";

    /// <summary>A box brush x 0-100, y 0-100, z 0-100, as its six planes.</summary>
    private static HurtPlane[] Box(float x0, float y0, float z0, float x1, float y1, float z1) =>
    [
        new(1f, 0f, 0f, x1), new(-1f, 0f, 0f, -x0), new(0f, 1f, 0f, y1), new(0f, -1f, 0f, -y0), new(0f, 0f, 1f, z1), new(0f, 0f, -1f, -z0),
    ];

    /// <summary>A body's column meets a brush when it overlaps it, its width counted: inside, over it, beside it within its half width; not past it.</summary>
    [Fact]
    public void AColumnMeetsABrushItOverlaps()
    {
        var v = new HurtBrushVolume(new AiVector(0f, 0f, 0f), new AiVector(100f, 100f, 100f), [Box(0f, 0f, 0f, 100f, 100f, 100f)]);
        Assert.Equal((true, false, true, false),
                     (v.Meets(50f, 50f, 40f, 112f, 0f), v.Meets(50f, 50f, 120f, 192f, 0f), v.Meets(120f, 50f, 40f, 112f, 24f), v.Meets(130f, 50f, 40f, 112f, 24f)));
    }

    /// <summary>A wedge whose top slopes from z 100 at x 0 down to z 0 at x 100: over x 80 a body at z 40 is above it, at z 10 in it.</summary>
    [Fact]
    public void ASlopedBrushLeavesTheSpaceOverItsSlope()
    {
        float s = MathF.Sqrt(0.5f);
        HurtPlane[] wedge = [.. Box(0f, 0f, 0f, 100f, 100f, 100f), new(s, 0f, s, 100f * s)];
        var v = new HurtBrushVolume(new AiVector(0f, 0f, 0f), new AiVector(100f, 100f, 100f), [wedge]);
        Assert.Equal((false, true), (v.Meets(80f, 50f, 40f, 112f, 0f), v.Meets(80f, 50f, 10f, 82f, 0f)));
    }

    /// <summary>
    /// The push's flight reads a matched zone by its brushes: past the edge a floor 600 u down lies inside a kill trigger's box
    /// (x 2240-4000, z -1000 to -500) but outside its brush (x 3500 on; he lands about x 2975): the body lands alive, a fall shove; by the box alone it
    /// reads lethal.
    /// </summary>
    [Fact]
    public void AFloorInsideAKillBoxButOutsideItsBrushIsNoPit()
    {
        var mins = new AiVector(2240f, -1000f, -1000f);
        var maxs = new AiVector(4000f, 1500f, -500f);
        TeamZone[] zones = [new TeamZone(0, ZoneKind.Hurt, mins, maxs)];
        var brushes = new TFHurtBrushes([new HurtBrushVolume(mins, maxs, [Box(3500f, -1000f, -1000f, 4000f, 1500f, -500f)])]);
        (long Env, long Fall) Run(TFHurtBrushes? hurt)
        {
            var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, zones: zones, hurt: hurt,
                                floor: TFPyroPushTests.StripsOf((0f, 2240f, 0f), (2256f, 4000f, -600f))) { Hud = Kit() };
            ActorFacts heavy = Drawn(Enemy, new AiVector(2170f, 256f, 0f), TFField.Blue);
            for (int n = 0; n < 10; n++)
                f.StepDrawn(Pyro(new AiVector(2050f, 256f, 0f)), TFField.Ctf(), heavy);
            long Count(string name) => f.Decider.ClassCounters().Where(c => c.Key == name).Sum(c => c.Value);
            return (Count("pyro.env_shoves"), Count("pyro.fall_shoves"));
        }

        (long env, long fall) = Run(brushes);
        Assert.Equal((0L, true, true), (env, fall > 0, Run(null).Env > 0));
    }

    /// <summary>A zone the brushes do not match (another box) answers by its box.</summary>
    [Fact]
    public void AZoneWithNoMatchingBrushesAnswersByItsBox()
    {
        var brushes = new TFHurtBrushes([new HurtBrushVolume(new AiVector(0f, 0f, 0f), new AiVector(10f, 10f, 10f), [Box(0f, 0f, 0f, 10f, 10f, 10f)])]);
        Assert.Null(brushes.Of(new AiVector(2240f, -1000f, -1000f), new AiVector(4000f, 1500f, -500f)));
        Assert.NotNull(brushes.Of(new AiVector(1f, -1f, 0f), new AiVector(10f, 11f, 10f)));
    }

    private sealed class MapFiles(string map, byte[]? bsp) : SourceSharp.Abi.IEngineFiles
    {
        public int GameFileSize(string path) => ReadGameFileBytes(path)?.Length ?? -1;

        public string? ReadGameFile(string path) => null;

        public byte[]? ReadGameFileBytes(string path) => path == $"maps/{map}.bsp" ? bsp : null;

        public byte[]? ReadFileOnPath(string path, string pathId) => null;
    }

    /// <summary>
    /// TFBotGame reads a level's brushes from its map file through the engine's files as the level loads, and hands them to
    /// each decider: cp_mossrock's 23 volumes; no file, none (its zones then answer by their boxes).
    /// </summary>
    [NotOnCiFact(Mossrock)]
    public void TheBotGameHandsItsDecidersTheLevelsHurtBrushesFromItsMapFile()
    {
        string path = ServerNav.TF2Nav.BspPath("cp_mossrock");
        Assert.True(File.Exists(path), $"{path}: `make setup` links the TF2 content");
        var field = new TFField();
        var setup = new BrainSetup(field.Bot, 7, field.Memory, field.Params, 0.015f);
        TFDecider Loaded(byte[]? bsp)
        {
            var placed = new TFPlacedEntities(System.Reflection.DispatchProxy.Create<SourceSharp.Abi.IEntityDirectory, TFBelievedSpeedTests.NothingPlaced>(),
                                              System.Reflection.DispatchProxy.Create<SourceSharp.Abi.IEngineEntities, TFViewWiringTests.Unasked>());
            var game = new TFBotGame(SourceSharp.Shared.WeaponCatalog.Stock(), null!, Jump.JumpRig.Classes(), placed, null!, TFFeelSwitchTests.Switches(),
                                     files: new MapFiles("cp_mossrock", bsp));
            game.Map("cp_mossrock", new SourceSharp.Ai.Server.Nav.MapEntities([], null), new WeaponKnowledge([]));
            return Assert.IsType<TFDecider>(game.Decider(setup));
        }

        Assert.Equal((23, true), (Loaded(File.ReadAllBytes(path)).HurtBrushes?.Volumes.Count, Loaded(null).HurtBrushes is null));
    }

    /// <summary>
    /// The bot game reads the level's map file once, at the level's load, and hands the jumps its water brushes with the map's
    /// name (review r5-cls finding 9: the jumps read it again on the game's thread as they opened).
    /// </summary>
    [Fact]
    public void TheBotGameHandsTheJumpsTheWaterBrushesOfItsMapFile()
    {
        var placed = new TFPlacedEntities(System.Reflection.DispatchProxy.Create<SourceSharp.Abi.IEntityDirectory, TFBelievedSpeedTests.NothingPlaced>(),
                                          System.Reflection.DispatchProxy.Create<SourceSharp.Abi.IEngineEntities, TFViewWiringTests.Unasked>());
        SourceSharp.Ai.TF2.Jump.TFJumps jumps = Jump.TFJumpsTests.Jumps();
        var game = new TFBotGame(SourceSharp.Shared.WeaponCatalog.Stock(), null!, Jump.JumpRig.Classes(), placed, null!, TFFeelSwitchTests.Switches(),
                                 files: new MapFiles("ss_wet", TFWaterBrushesTests.Bsp((0x20, (0f, 0f, -50f, 100f, 100f, 30f)))), jumps: jumps);
        game.Map("ss_wet", new SourceSharp.Ai.Server.Nav.MapEntities([], null), new WeaponKnowledge([]));
        Assert.Equal(("ss_wet", 1), (jumps.HandedWater.Map, jumps.HandedWater.Brushes?.Brushes.Count));
    }

    /// <summary>
    /// A map file MapFormats refuses, or whose lumps index out of range, leaves the level with no brushes (its zones answer by
    /// their boxes) and does not throw out of the level's init: 2,000 bytes that are no BSP, and cp_mossrock with its planes
    /// lump pointed at one unpacked plane in its header.
    /// </summary>
    [NotOnCiFact(Mossrock)]
    public void AMapFileThatCannotBeReadLeavesTheLevelWithNoBrushes()
    {
        string path = ServerNav.TF2Nav.BspPath("cp_mossrock");
        Assert.True(File.Exists(path), $"{path}: `make setup` links the TF2 content");
        byte[] cut = File.ReadAllBytes(path);
        // Lump 1, the planes, pointed at 20 unpacked bytes (the header's first): one plane, so a brush side's plane index past it is out of range.
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(cut.AsSpan(8 + 16 * 1), 0);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(cut.AsSpan(8 + 16 * 1 + 4), 20);
        TFBotGame Game(byte[] bsp) => new(SourceSharp.Shared.WeaponCatalog.Stock(), null!, Jump.JumpRig.Classes(), null!, null!, TFFeelSwitchTests.Switches(),
                                          new MapFiles("cp_mossrock", bsp));
        Assert.Equal((true, true), (Game(new byte[2000]).HurtBrushesOf("cp_mossrock") is null, Game(cut).HurtBrushesOf("cp_mossrock") is null));
    }

    /// <summary>
    /// cp_mossrock's map file (this tree's content): 23 trigger_hurt volumes read; model 64's (x 512-2040, y -3072 to 2440,
    /// z -968 to -336) matched by its box; its brushes leave the floor east of model 66 the Heavy landed on alive, (920 -712 -364),
    /// and hold a point deep inside, (1300 -2000 -900).
    /// </summary>
    [NotOnCiFact(Mossrock)]
    public async Task CpMossrocksKillBrushesAreRead()
    {
        string path = ServerNav.TF2Nav.BspPath("cp_mossrock");
        Assert.True(File.Exists(path), $"{path}: `make setup` links the TF2 content");
        TFHurtBrushes brushes = TFHurtBrushes.Read(await File.ReadAllBytesAsync(path));
        HurtBrushVolume? v = brushes.Of(new AiVector(512f, -3072f, -968f), new AiVector(2040f, 2440f, -336f));
        Assert.NotNull(v);
        Assert.Equal((23, false, true), (brushes.Volumes.Count, v!.Meets(920f, -712f, -364f, -292f, 0f), v.Meets(1300f, -2000f, -900f, -828f, 0f)));
    }
}
