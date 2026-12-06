using SourceSharp.Abi;
using SourceSharp.Ai.Server.Senses;
using SourceSharp.Ai.TF2;
using SourceSharp.Ai.TF2.Trees;
using SourceSharp.Ai.Tests.Senses;
using SourceSharp.Server;
using SourceSharp.Shared;
using TF2.Server.Combat;
using TF2.Shared;
using TF2.Shared.Combat;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The cleaver aim A/B's per-throw log (<see cref="TFScoutCleaverLog"/>, lane r5sct): a throw's line names the enemy nearest
/// the thrower's view line, a strike is the cleaver's own hit and not its bleed, and the log composes from the TF2 list.
/// </summary>
public sealed class TFScoutCleaverLogTests
{
    private static readonly AiVector Eye = new(0f, 0f, 64f);

    /// <summary>Two enemies ahead: the one 7 degrees off the view line is the mark (806 u off), not the one 27 degrees off.</summary>
    [Fact]
    public void AThrowNamesTheEnemyNearestTheViewLine()
    {
        string line = TFScoutCleaverLog.Thrown(1, 3, 100, 2, Eye, new AiAngles(0f, 0f, 0f),
                                               [new(7, new AiVector(600f, 300f, 64f), default), new(5, new AiVector(800f, 100f, 64f), new AiVector(0f, 300f, 0f))]);
        Assert.Contains(" aim=2 up=0.0 mark=5 dist=806 flat=806 rise=0 run=300 off=7.1\n", line, StringComparison.Ordinal);
    }

    /// <summary>A look pitched 20 degrees up its arc still marks the enemy straight ahead under it (off the line in the flat).</summary>
    [Fact]
    public void AThrowPitchedUpItsArcMarksTheEnemyUnderIt()
    {
        string line = TFScoutCleaverLog.Thrown(1, 3, 100, 1, Eye, new AiAngles(-20f, 0f, 0f), [new(5, new AiVector(800f, 0f, 64f), default)]);
        Assert.EndsWith(" aim=1 up=20.0 mark=5 dist=800 flat=800 rise=0 run=0 off=0.0\n", line, StringComparison.Ordinal);
    }

    /// <summary>An enemy 27 degrees off the view line is no mark.</summary>
    [Fact]
    public void AnEnemyWellOffTheViewLineIsNoMark()
    {
        string line = TFScoutCleaverLog.Thrown(1, 3, 100, 1, Eye, new AiAngles(0f, 0f, 0f), [new(7, new AiVector(600f, 300f, 64f), default)]);
        Assert.EndsWith(" aim=1 up=0.0 mark=none\n", line, StringComparison.Ordinal);
    }

    /// <summary>The cleaver's own hit (and its crit) is a strike; the bleed it leaves, though the cleaver's, is not.</summary>
    [Fact]
    public void AStrikeIsTheCleaversOwnHitNotItsBleed()
    {
        static TFHitRecord Hit(TFDamageCustom custom) => new(default, 50f, default, TFCritType.None, custom, TFWeaponId.Cleaver, TFScoutCleaverLog.CleaverClass, 0f);
        Assert.Equal((true, true, false), (TFScoutCleaverLog.Struck(Hit(TFDamageCustom.Cleaver)), TFScoutCleaverLog.Struck(Hit(TFDamageCustom.CleaverCrit)),
                                           TFScoutCleaverLog.Struck(Hit(TFDamageCustom.Bleeding))));
    }

    private sealed class Lines : ILog
    {
        public readonly List<string> All = new();

        public void Msg(string message) => All.Add(message);

        public void Warning(string message) => All.Add(message);
    }

    private sealed class CleaverRow : IWeaponTypeSource
    {
        public IEnumerable<WeaponType> Rows() => [new WeaponType(TFScoutCleaverLog.CleaverClass, 0.5f), new WeaponType("tf_weapon_scattergun", 0.625f)];
    }

    /// <summary>
    /// The log built from its own constructor over a sensed world: a bot (red, slot 1) looking along +x at an enemy (blue, slot 2)
    /// 600 u off, in its sight; <paramref name="on"/> the convar.
    /// </summary>
    private static (TFScoutCleaverLog Log, Lines Out, TFDamageRecords Records, WeaponCatalog Weapons, SenseWorld.Player Bot, SenseWorld.Player Them) Built(bool on)
    {
        var w = new SenseWorld();
        SenseWorld.Player bot = w.Add(1, new AiVector(0f, 0f, 0f)), them = w.Add(2, new AiVector(600f, 0f, 0f), 180f);
        (bot.Team, them.Team) = (2, 3);
        // Engine-shaped handles: the entry in the low 16 bits (EntityHandle.EntryIndex), the serial over them.
        (bot.Handle, them.Handle) = (new EntityHandle(1u | (7u << 16)), new EntityHandle(2u | (7u << 16)));
        var vision = new VisionPass(w.Engine(), w.Entities(), w.Traces());
        var botId = new ActorId(1, 1);
        vision.Add(botId);
        var sensed = new SensedBot(botId, bot.Handle, new VisionParams(6000f, 90f, 0.1f, 0.5f));
        var events = new List<AiEvent>();
        for (int t = 1; t <= 40; t++)
            vision.Run(new Tick(t), 0.015f, [sensed], w.Living(sensed), events);
        var weapons = new WeaponCatalog(() => [new CleaverRow()]);
        // The premises: the bot is read and sees the enemy, and the cleaver has a row.
        Assert.NotNull(vision.ReadOf(1));
        Assert.True(vision.SightOf(1)!.Sees(2), "the bot does not see the enemy");
        Assert.Equal(TFScoutCleaverLog.CleaverClass, weapons.ByIndex(weapons.IndexOf(TFScoutCleaverLog.CleaverClass))?.Name);
        var records = new TFDamageRecords();
        var lines = new Lines();
        IEngineFrame frame = FakeEngine.Of<IEngineFrame>((m, _) => m.Name == "TickCount" ? 100 : throw FakeEngine.Unasked(m));
        TFScoutCleaverLogConVar logOn = DeclaredConVars.Holding<TFScoutCleaverLogConVar>(on ? "1" : "0");
        Assert.Equal(on, logOn.Value);
        var log = new TFScoutCleaverLog(logOn, DeclaredConVars.Holding<TFScoutCleaverAimConVar>("2"),
                                        weapons, vision, w.Engine(), records, frame, lines);
        return (log, lines, records, weapons, bot, them);
    }

    private static void Strike(TFScoutCleaverLog log, TFDamageRecords records, EntityHandle by, EntityHandle victim, TFDamageCustom custom)
    {
        records.Note(victim.EntryIndex, new TFHitRecord(by, 50f, default, TFCritType.None, custom, TFWeaponId.Cleaver, TFScoutCleaverLog.CleaverClass, 1f), damager: true);
        log.OnPlayerHurt(new PlayerHurt(victim, by, 50, 75));
    }

    /// <summary>
    /// Through its hooks: the bot's cleaver shot is a throw at the enemy it sees 600 u ahead under the convar's aim, and the
    /// strike names that throw; the bleed after it, and a Scattergun's shot, write nothing.
    /// </summary>
    [Fact]
    public void TheHooksWriteAThrowAndItsStrike()
    {
        var (log, lines, records, weapons, bot, them) = Built(on: true);
        log.OnWeaponEvent(bot.Handle, weapons.IndexOf(TFScoutCleaverLog.CleaverClass), PlayerWeaponEvent.Fired, 1);
        log.OnWeaponEvent(bot.Handle, weapons.IndexOf("tf_weapon_scattergun"), PlayerWeaponEvent.Fired, 1);
        Strike(log, records, bot.Handle, them.Handle, TFDamageCustom.Cleaver);
        Strike(log, records, bot.Handle, them.Handle, TFDamageCustom.Bleeding);
        Assert.True(lines.All.Count == 2, $"lines {lines.All.Count}: slot {bot.Handle.EntryIndex} cleaver {weapons.IndexOf(TFScoutCleaverLog.CleaverClass)} {string.Join("|", lines.All)}");
        Assert.Contains(" cleaver thrown id=1 slot=1 tick=100 aim=2 ", lines.All[0], StringComparison.Ordinal);
        Assert.Contains(" mark=2 dist=601 flat=600 rise=-32 ", lines.All[0], StringComparison.Ordinal);
        Assert.Contains(" cleaver struck id=1 slot=1 victim=2 damage=50 ticks=0", lines.All[1], StringComparison.Ordinal);
    }

    /// <summary>With the convar off the same throw and strike write nothing.</summary>
    [Fact]
    public void OffTheHooksWriteNothing()
    {
        var (log, lines, records, weapons, bot, them) = Built(on: false);
        log.OnWeaponEvent(bot.Handle, weapons.IndexOf(TFScoutCleaverLog.CleaverClass), PlayerWeaponEvent.Fired, 1);
        Strike(log, records, bot.Handle, them.Handle, TFDamageCustom.Cleaver);
        Assert.Empty(lines.All);
    }

    /// <summary>An enemy past a cleaver's flight (2,500 u ahead) is no mark.</summary>
    [Fact]
    public void AnEnemyPastTheFlightIsNoMark()
    {
        string line = TFScoutCleaverLog.Thrown(1, 3, 100, 1, Eye, new AiAngles(0f, 0f, 0f), [new(5, new AiVector(2500f, 0f, 64f), default)]);
        Assert.EndsWith(" mark=none\n", line, StringComparison.Ordinal);
    }

    /// <summary>An enemy the thrower does not see (through a wall) is no mark, though he stands on the view line.</summary>
    [Fact]
    public void AnEnemyOutOfSightIsNoMark()
    {
        string line = TFScoutCleaverLog.Thrown(1, 3, 100, 1, Eye, new AiAngles(0f, 0f, 0f), [new(5, new AiVector(600f, 0f, 64f), default, Seen: false)]);
        Assert.EndsWith(" mark=none\n", line, StringComparison.Ordinal);
    }

    /// <summary>
    /// The TF2 list registers the log, and every service it asks for by constructor that the list itself provides (the vision
    /// pass, the damage records) is registered beside it; its two convars are declared for the convar registry; the rest are
    /// the core's (the engine areas, the weapon catalog, the log).
    /// </summary>
    [Fact]
    public void TheLogComposesFromTheTF2List()
    {
        var services = new ServiceContainer();
        IReadOnlyList<Type> registered = SideServices.Register(services, Side.Server,
            [.. typeof(global::TF2.Server.Player.TFServerActorFacts).Assembly.GetTypes(), .. typeof(VisionPass).Assembly.GetTypes(), .. typeof(TFBotGame).Assembly.GetTypes()]);
        Assert.Contains(typeof(TFScoutCleaverLog), registered);
        Type[] asked = [.. typeof(TFScoutCleaverLog).GetConstructors().Single().GetParameters().Select(p => p.ParameterType)];
        Type[] convars = [typeof(TFScoutCleaverLogConVar), typeof(TFScoutCleaverAimConVar)], fromList = [typeof(VisionPass), typeof(TFDamageRecords)];
        Assert.Subset(asked.ToHashSet(), convars.Concat(fromList).ToHashSet());
        Assert.Empty(fromList.Where(t => !services.IsRegistered(t)).Select(t => t.Name));
        // The convars are the registry's: it declares each class carrying the attribute (ConVarRegistry's discovery).
        Assert.All(convars, t => Assert.NotNull(System.Reflection.CustomAttributeExtensions.GetCustomAttribute<ConVarAttribute>(t)));
    }
}
