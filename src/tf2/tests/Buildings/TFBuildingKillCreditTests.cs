using SourceSharp.Abi;
using TF2.Server.Buildings;
using TF2.Server.Player;
using TF2.Shared;
using Xunit;

namespace TF2.Tests.Buildings;

/// <summary>
/// A building destroyed by damage credits its scorer a building destroyed and a sapper's owner the assist, as stock's
/// <c>CBaseObject::Killed</c> does (tf_obj.cpp:2336-2422, tf_gamestats.cpp:845-871). Before, nobody's
/// <c>TFStat.Buildingsdestroyed</c> ever rose.
/// </summary>
public sealed class TFBuildingKillCreditTests
{
    private static (BuildingsRig Rig, TestBuilding Building, EntityHandle Spy, TFSapper? Sapper) Standing(bool sapped)
    {
        var rig = new BuildingsRig();
        EntityHandle engineer = rig.AddBuilder(TFTeam.Red);
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        var building = rig.Spawn<TestBuilding>(TestBuilding.MapClass);
        building.StartPlacement(engineer);
        rig.Clock.Now = 100f;
        building.StartBuilding();
        rig.Clock.Now += TFObjectInfo.Of(TFObjectType.Sentrygun)!.BuildTime;
        building.OnThink();
        if (!sapped)
            return (rig, building, spy, null);
        var sapper = rig.Spawn<TFSapper>(TFSapper.MapClass);
        sapper.StartPlacement(spy);
        sapper.AttachTo(building);
        sapper.StartBuilding();
        sapper.OnThink();
        return (rig, building, spy, sapper);
    }

    private static string? Credit(BuildingsRig rig) => rig.Announcer.Said.SingleOrDefault(s => s.StartsWith("killed by", StringComparison.Ordinal));

    /// <summary>The sapper's drain names the sapper; its owner, the Spy, scores the building, and takes no assist for his own kill.</summary>
    [Fact]
    public void ABuildingDrainedByASapperCreditsItsSpy()
    {
        var (rig, building, spy, sapper) = Standing(sapped: true);
        building.OnKilled(sapper!.Handle);
        Assert.Equal($"killed by {spy.Value} assist {EntityHandle.None.Value}", Credit(rig));
    }

    /// <summary>Killed by a player while a sapper is on it: the player scores, the sapper's owner assists (stock :2341-2352).</summary>
    [Fact]
    public void ASappedBuildingKilledByAnotherCreditsTheSpyAnAssist()
    {
        var (rig, building, spy, _) = Standing(sapped: true);
        EntityHandle soldier = rig.AddBuilder(TFTeam.Blue, TFClass.Soldier);
        building.OnKilled(soldier);
        Assert.Equal($"killed by {soldier.Value} assist {spy.Value}", Credit(rig));
    }

    /// <summary>The controls: unsapped, the killer alone; blown up by itself (DetonateObject), nobody; an attacker no player, nobody.</summary>
    [Fact]
    public void AnUnsappedBuildingCreditsItsKillerAndADetonationNobody()
    {
        var (rig, building, _, _) = Standing(sapped: false);
        EntityHandle soldier = rig.AddBuilder(TFTeam.Blue, TFClass.Soldier);
        building.OnKilled(soldier);
        Assert.Equal($"killed by {soldier.Value} assist {EntityHandle.None.Value}", Credit(rig));

        var (selfRig, self, _, _) = Standing(sapped: false);
        self.DetonateObject();
        Assert.Null(Credit(selfRig));

        var (worldRig, world, _, _) = Standing(sapped: false);
        world.OnKilled(worldRig.NewHandle());
        Assert.Null(Credit(worldRig));
    }

    /// <summary>
    /// Review r3-spy-2 finding 4, stock's order (tf_obj.cpp:2341-2356 before the gate at :2369): a sapped building
    /// detonated (its Engineer changing class) gives the sapper's owner the assist and nobody the score. The control is
    /// AnUnsappedBuildingCreditsItsKillerAndADetonationNobody's detonation, which credits nobody.
    /// </summary>
    [Fact]
    public void ASappedBuildingDetonatedGivesTheSpyTheAssist()
    {
        var (rig, building, spy, _) = Standing(sapped: true);
        building.DetonateObject();
        Assert.Equal($"killed by {EntityHandle.None.Value} assist {spy.Value}", Credit(rig));
    }

    private static readonly EntityHandle Sentry = new(0x0002_0040), Engineer = new(0x0001_0002);

    private static TFObjectKill Kill(EntityHandle scorer, EntityHandle assist, EntityHandle? attacker = null)
        => new(Sentry, Engineer, TFObjectType.Sentrygun, 0, (int)TFTeam.Red, WasBuilding: false, attacker ?? scorer, scorer, assist);

    private sealed class Told : IHooks<ITFObjectDestroyedHook>, ITFObjectDestroyedHook
    {
        public readonly List<TFObjectKill> Kills = new();

        public IReadOnlyList<ITFObjectDestroyedHook> All => [this];

        public void Each(string what, Action<ITFObjectDestroyedHook> call) => call(this);

        public void ObjectDestroyed(in TFObjectKill kill) => Kills.Add(kill);
    }

    /// <summary>
    /// Stock fires <c>object_destroyed</c> for a building killed with a scorer (tf_obj.cpp:2369-2402): the builder's userid,
    /// the attacker's, the assister's (a sapper's owner who is not the scorer), the weapon, the object's type and index,
    /// was_building, the team; and the destroyed hooks (the bots' feed) are told. The control: a kill with no scorer (a
    /// detonation's assist only) fires no event and tells no hook.
    /// </summary>
    [Fact]
    public void AKillWithAScorerFiresObjectDestroyed()
    {
        var engine = new RecordingEngine().Returns("GameEvents.EventCreate", new IntPtr(42)).Returns("Players.GetUserId", 7)
                                          .Returns("Players.GetActiveWeaponEntity", EntityHandle.None).Returns("GameEvents.EventFire", true);
        var told = new Told();
        var log = new RecordingLog();
        var announcer = new TFObjectAnnouncer(log, new Stats(), engine, engine, engine, told, new Combat.CombatRig.HealingSpy(), new Weapons.FakeOwners());
        EntityHandle soldier = new(0x0001_0003), spy = new(0x0001_0005);
        announcer.KilledBy(Kill(soldier, spy));
        Assert.Single(log.Lines, l => l.Text.Contains("object_destroyed:", StringComparison.Ordinal));   // the line a batch counts
        Assert.Equal(TFObjectAnnouncer.ObjectDestroyedEvent, Assert.Single(engine.AllOf("GameEvents.EventCreate")).ArgAs<string>(0));
        string[] ints = [.. engine.AllOf("GameEvents.EventSetInt").Select(c => c.ArgAs<string>(1))];
        Assert.Equal(["userid", "assister", "attacker", "weaponid", "priority", "objecttype", "index", "team"], ints);
        Assert.Equal(Sentry.EntryIndex, engine.AllOf("GameEvents.EventSetInt").Single(c => c.ArgAs<string>(1) == "index").ArgAs<int>(2));
        Assert.Single(engine.AllOf("GameEvents.EventSetBool"), c => c.ArgAs<string>(1) == "was_building");
        Assert.Equal(1, engine.CountOf("GameEvents.EventFire"));
        Assert.Equal(soldier, Assert.Single(told.Kills).Scorer);

        var quiet = new RecordingEngine().Returns("GameEvents.EventCreate", new IntPtr(42));
        var none = new Told();
        new TFObjectAnnouncer(new RecordingLog(), new Stats(), quiet, quiet, quiet, none, new Combat.CombatRig.HealingSpy(), new Weapons.FakeOwners()).KilledBy(Kill(EntityHandle.None, spy));
        Assert.Equal(0, quiet.CountOf("GameEvents.EventCreate"));
        Assert.Empty(none.Kills);
    }

    /// <summary>The feed's weapon (stock's GetKillingWeaponName, its "tf_weapon_" strip): a building's blow its class; a player's his weapon's, stripped; none, "world".</summary>
    [Fact]
    public void TheFeedsWeaponIsTheBlowsClassOrTheWeaponInHand()
    {
        EntityHandle sapper = new(0x0002_0050), soldier = new(0x0001_0003);
        Assert.Equal("obj_attachment_sapper", TFObjectAnnouncer.FeedWeapon(sapper, soldier, _ => "obj_attachment_sapper", _ => "tf_weapon_knife"));
        Assert.Equal("rocketlauncher", TFObjectAnnouncer.FeedWeapon(soldier, soldier, _ => "", _ => "tf_weapon_rocketlauncher"));
        Assert.Equal("world", TFObjectAnnouncer.FeedWeapon(soldier, soldier, _ => "", _ => ""));
    }

    /// <summary>
    /// Review r3-spy-3 finding 1: the announcer built by the activator from the TF2 server's own registrations (the side scan
    /// of the buildings' registrar, as ServerModule scans the assembly), not a fake, and a sentry built over it: on fd225bc05c
    /// the announcer took a hook chain nothing registered, and every live sentry and teleporter refused ("cannot be built").
    /// </summary>
    [Fact]
    public void TheAnnouncerAndASentryAreBuiltFromTheServersRegistrations()
    {
        var rig = new BuildingsRig();
        rig.Engine.Returns("GameEvents.EventCreate", IntPtr.Zero);
        rig.Services.AddInstance<ILog>(new RecordingLog());
        rig.Services.AddInstance<ITFPlayerStats>(new Stats());
        rig.Services.AddInstance<IEngineGameEvents>(rig.Engine);
        rig.Services.AddInstance<IEnginePlayers>(rig.Engine);
        // The server's own registrar (the side scan, as ServerModule runs it), then the announcer as the activator builds it
        // from what is registered, in place of the rig's fake: what the live game composes.
        SideServices.Register(rig.Services, Side.Server, [typeof(TFBuildingsRegistrar)]);
        TFObjectAnnouncer announcer = rig.Services.Create<TFObjectAnnouncer>();
        rig.Services.AddInstance<ITFObjectAnnouncer>(announcer);
        Assert.Same(announcer, rig.Services.Resolve<ITFObjectAnnouncer>());
        Assert.NotNull(rig.Spawn<TFSentryGun>(TFSentryGun.MapClass));

        // Review r5-spy-2 F2: the rig serves the healing and the weapon owners itself, so the announcer's TF2 parameters are
        // also held to the server assembly's own scan (what ServerModule registers), not to the rig's instances.
        var scan = new ServiceContainer();
        SideServices.Register(scan, Side.Server, typeof(TFObjectAnnouncer).Assembly.GetTypes());
        Type[] tf2Parameters = [.. typeof(TFObjectAnnouncer).GetConstructors().Single().GetParameters().Select(p => p.ParameterType)
                                                           .Where(t => t.Namespace?.StartsWith("TF2", StringComparison.Ordinal) == true
                                                                       || (t.IsGenericType && t.GetGenericArguments()[0].Namespace?.StartsWith("TF2", StringComparison.Ordinal) == true))];
        Assert.Equal([typeof(ITFPlayerStats), typeof(IHooks<ITFObjectDestroyedHook>), typeof(TF2.Server.Medigun.ITFPlayerHealing), typeof(ITFWeaponOwners)],
                     tf2Parameters);
        Assert.All(tf2Parameters, t => Assert.True(scan.IsRegistered(t), $"{t.Name} is not registered by the server assembly"));
    }

    /// <summary>
    /// Review r3-spy-3 finding 4: a destroyed sapper's line is in the feed as stock's (tf_obj.cpp:2369; only the stats skip a
    /// sapper, tf_gamestats.cpp:848-850): the event fires and the hooks are told, and no building destroyed is credited.
    /// The control: a sentry's kill credits it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADestroyedSapperIsAFeedLineButNoStat(bool sapper)
    {
        var engine = new RecordingEngine().Returns("GameEvents.EventCreate", new IntPtr(42)).Returns("Players.GetUserId", 7)
                                          .Returns("Players.GetActiveWeaponEntity", EntityHandle.None).Returns("GameEvents.EventFire", true);
        var stats = new Stats();
        var told = new Told();
        EntityHandle engineer = new(0x0001_0002);
        TFObjectKill kill = Kill(engineer, EntityHandle.None) with { Type = sapper ? TFObjectType.AttachmentSapper : TFObjectType.Sentrygun };
        new TFObjectAnnouncer(new RecordingLog(), stats, engine, engine, engine, told, new Combat.CombatRig.HealingSpy(), new Weapons.FakeOwners()).KilledBy(kill);
        Assert.Equal(1, engine.CountOf("GameEvents.EventFire"));
        Assert.Single(told.Kills);
        Assert.Equal(sapper ? 0 : 1, stats.Added.Count);
    }

    /// <summary>A sapper knocked off by its building's Engineer reaches the announcer with him as the scorer (before, a sapper's death returned first).</summary>
    [Fact]
    public void ASapperKnockedOffIsCreditedToItsKiller()
    {
        var (rig, _, _, sapper) = Standing(sapped: true);
        EntityHandle engineer = rig.AddBuilder(TFTeam.Red);
        sapper!.OnKilled(engineer);
        Assert.Equal($"killed by {engineer.Value} assist {EntityHandle.None.Value}", Credit(rig));
    }

    /// <summary>The event's weaponid (tf_obj.cpp:2413, GetKillingWeaponName): the scorer's weapon in hand for his own blow, none for a building's.</summary>
    [Fact]
    public void TheFeedsWeaponIdIsTheWeaponInHandOrNone()
    {
        EntityHandle sapper = new(0x0002_0050), soldier = new(0x0001_0003);
        Assert.Equal(TFWeaponId.Rocketlauncher, TFObjectAnnouncer.FeedWeaponId(soldier, soldier, "tf_weapon_rocketlauncher"));
        Assert.Equal(TFWeaponId.None, TFObjectAnnouncer.FeedWeaponId(sapper, soldier, "tf_weapon_rocketlauncher"));
    }

    /// <summary>
    /// Stock names the scorer's Medic as <c>object_destroyed</c>'s assister when no sapper's owner is (tf_obj.cpp:2357-2366,
    /// the scorer's <c>GetFirstHealer</c>), with no kill assist stat (only the sapper arm calls Event_AssistDestroyBuilding).
    /// Controls: the first healer no Medic (a dispenser, or a Medic behind it) names nobody; a sapper's owner wins over the
    /// Medic. A sentry's blow scores its Engineer, and his Medic is named: stock's comment says no assist for a sentry's
    /// kill, but its code has no such test (tf_obj.cpp:2360-2365), unlike GetAssister's for a player's death (review
    /// r5-spy-2 F6). Before, only the sapper's owner was ever named.
    /// </summary>
    [Theory]
    [InlineData(TFClass.Medic, false, true, false)]
    [InlineData(TFClass.Undefined, false, false, false)]
    [InlineData(TFClass.Medic, true, false, false)]
    [InlineData(TFClass.Medic, false, true, true)]
    public void TheScorersMedicIsTheAssisterWithNoSapper(TFClass firstHealer, bool sapped, bool medicNamed, bool sentryBlow)
    {
        EntityHandle soldier = new(0x0001_0003), spy = new(0x0001_0005), medic = new(0x0001_0006);
        const int Dispenser = 40;
        var engine = new RecordingEngine().Returns("GameEvents.EventCreate", new IntPtr(42)).Returns("Players.GetUserId", 7)
                                          .Returns("Players.GetActiveWeaponEntity", EntityHandle.None).Returns("GameEvents.EventFire", true)
                                          .Returns("Players.GetHandle", medic).Returns("Entities.GetClassName", "obj_sentrygun");
        var healing = new Combat.CombatRig.HealingSpy();
        var owners = new Weapons.FakeOwners();
        // The first healer: the Medic, or a dispenser (no player's class) with the Medic behind it.
        healing.Healers[soldier.EntryIndex] = firstHealer == TFClass.Medic ? [medic.EntryIndex] : [Dispenser, medic.EntryIndex];
        owners.Classes[medic.EntryIndex] = TFClass.Medic;
        var stats = new Stats();
        EntityHandle sentryGun = new(0x0002_0060);
        new TFObjectAnnouncer(new RecordingLog(), stats, engine, engine, engine, new Told(), healing, owners)
            .KilledBy(Kill(soldier, sapped ? spy : EntityHandle.None, sentryBlow ? sentryGun : null));
        // The Medic's handle is asked by his own index, and only when he is named.
        Assert.Equal(medicNamed ? [medic.EntryIndex] : [], engine.AllOf("Players.GetHandle").Select(c => c.ArgAs<int>(0)).ToArray());
        // The assister's userid is asked of the player named: the Medic, the sapper's owner, or nobody.
        EntityHandle[] asked = [.. engine.AllOf("Players.GetUserId").Select(c => c.ArgAs<EntityHandle>(0))];
        Assert.Equal(medicNamed, asked.Contains(medic));
        Assert.Equal(sapped, asked.Contains(spy));
        Assert.Equal(medicNamed || sapped ? 1 : 0, engine.AllOf("GameEvents.EventSetInt").Count(c => c.ArgAs<string>(1) == "assister"));
        Assert.DoesNotContain(stats.Added, a => a.Player == medic);
    }

    private sealed class Stats : ITFPlayerStats
    {
        public readonly List<(EntityHandle Player, TFStat Stat, int Amount)> Added = new();

        public void Increment(EntityHandle player, TFStat stat, int amount = 1) => Added.Add((player, stat, amount));
        public int Round(int playerIndex, TFStat stat) => 0;
        public int Accumulated(int playerIndex, TFStat stat) => 0;
        public int RoundScore(int playerIndex) => 0;
        public int Score(int playerIndex) => 0;
        public void ResetPlayer(EntityHandle player) { }
    }

    /// <summary>The announcer's credit is the scoreboard's: a building destroyed for the scorer, a kill assist for the sapper's owner; none for none.</summary>
    [Fact]
    public void TheCreditIsTheScoreboardsDestroyedBuildingAndAssist()
    {
        var stats = new Stats();
        var quiet = new RecordingEngine().Returns("GameEvents.EventCreate", IntPtr.Zero).Returns("Players.GetUserId", 0);
        var announcer = new TFObjectAnnouncer(new RecordingLog(), stats, quiet, quiet, quiet, new Told(), new Combat.CombatRig.HealingSpy(), new Weapons.FakeOwners());
        EntityHandle scorer = new(0x0001_0003), spy = new(0x0001_0005);
        announcer.KilledBy(Kill(scorer, spy));
        announcer.KilledBy(Kill(scorer, EntityHandle.None));
        Assert.Equal([(scorer, TFStat.Buildingsdestroyed, 1), (spy, TFStat.Killassists, 1), (scorer, TFStat.Buildingsdestroyed, 1)], stats.Added);
    }
}
