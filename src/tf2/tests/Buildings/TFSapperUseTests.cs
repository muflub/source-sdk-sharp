using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using SourceSharp.Tests;

using TF2.Server;
using TF2.Server.Buildings;
using TF2.Server.Combat;
using TF2.Shared;
using TF2.Shared.Combat;
using TF2.Shared.Econ;
using TF2.Tests.Entities.Items;
using TF2.Tests.Weapons;

using Xunit;

namespace TF2.Tests.Buildings;

/// <summary>
/// The sapper's use (<see cref="TFSapperUse"/>): the placement out of the
/// spy's slot (tf_obj.cpp:916-1168's hostile arm), the teleporter pair's
/// second sapper, the wrench's fix and the pair's shared blow, and the
/// links that carry them (<see cref="TFWrenchHook"/>, the <c>sap</c>
/// command).
/// </summary>
public sealed class TFSapperUseTests
{
    private const int Attack = (int)InputButtons.Attack;

    private static string MetalName => TFAmmoNames.Name(TFAmmo.Metal);

    /// <summary>The eye the stub answers: a player at the origin, standing eye, facing +X.</summary>
    private static readonly Vector Eye = new(0f, 0f, 64f);

    /// <summary>The reach the wrench hook asks the seam with: <c>CTFWrench::Smack</c>'s 70 (tf_weapon_wrench.cpp:165).</summary>
    private const float Swing = TFWrenchHook.SmackRange;

    private static TFSapperUse Use(BuildingsRig rig, ILagCompensation? lag = null, ITFBuilderArms? arms = null,
                                   TFConstructionBuildRateConVar? constructionRate = null,
                                   ITFWeaponOwners? owners = null, AttributeHooks? hooks = null) =>
        new(rig.Players, rig.Engine, rig.Engine, rig.Engine, rig.Buildings(), rig.Engine,
            rig.Scopes, rig.Spawner, rig.Log,
            constructionRate ?? rig.Convars.Declared<TFConstructionBuildRateConVar>(),
            owners ?? rig.Owners, hooks ?? rig.Hooks, arms ?? new RecordingArms(), lag ?? new NoLag());

    /// <summary>The whack's convar as the rig's registry declared it.</summary>
    private static TFConstructionBuildRateConVar ConstructionRate(BuildingsRig rig) =>
        rig.Convars.Declared<TFConstructionBuildRateConVar>();

    /// <summary>An item carrying one float attribute, as the wrench's own would.</summary>
    private static AttributeContainer Item(int defIndex, string hook, float value)
    {
        var item = new AttributeContainer();
        item.Set(AttributeValue.OfFloat(new AttributeDefinition(defIndex, "attr " + defIndex, hook,
                                                                AttributeDescriptionFormat.Percentage,
                                                                AttributeEffectType.Positive, false, false,
                                                                AttributeValueType.Default,
                                                                MergedKeys.Block("x")), value));
        return item;
    }

    /// <summary>The arms the place hands the weapon back through, as a recording.</summary>
    private sealed class RecordingArms : ITFBuilderArms
    {
        public readonly List<string> Asked = new();

        public SwitchOutcome Switch(EntityHandle player, string className) { Asked.Add($"switch {player} {className}"); return default; }

        public bool GiveWeapon(EntityHandle player, string className) { Asked.Add($"give {player} {className}"); return true; }

        public SwitchOutcome SwitchLast(EntityHandle player) { Asked.Add($"last {player}"); return default; }
    }

    /// <summary>A lag session that never records: the plain smacks, as the
    /// composition's idle lag answers them.</summary>
    private sealed class NoLag : ILagCompensation
    {
        public void Start(EntityHandle player) { }

        public void Start(EntityHandle player, in UserCmd cmd) { }

        public void Finish(EntityHandle player) { }

        public bool IsCurrentlyDoingLagCompensation => false;

        public void NoteWeaponFired(EntityHandle player) { }
    }

    /// <summary>
    /// The stubbed player world: every named player resolves from its own
    /// index, standing at the origin, eye at the standing height, facing +X.
    /// </summary>
    private static void StubEngine(BuildingsRig rig, params EntityHandle[] who)
    {
        rig.Engine.ReturnsEachCall("Players.GetHandle", () =>
        {
            int index = (rig.Engine.Last("Players.GetHandle") ?? default).ArgAs<int>(0);
            foreach (EntityHandle handle in who)
                if (handle.EntryIndex == index)
                    return handle;
            return EntityHandle.None;
        });
        rig.Engine.Returns("Players.GetShootOrigin", Eye);
        rig.Engine.Returns("Entities.GetEyeAngles", Vector.Zero);
        rig.Engine.ReturnsEachCall("Entities.GetOrigin", () => Vector.Zero);
    }

    /// <summary>A built sentry of <paramref name="team"/>, its centre where the fact puts it.</summary>
    private static EntityHandle ABuilt(BuildingsRig rig, TFTeam team, Vector center)
    {
        EntityHandle builder = rig.AddBuilder(team);
        var sentry = rig.Spawn<TFSentryGun>(TFSentryGun.MapClass);
        sentry.StartPlacement(builder);
        rig.Clock.Now = 100f;
        sentry.StartBuilding();
        rig.Clock.Now += TFObjectInfo.Of(TFObjectType.Sentrygun)!.BuildTime;
        sentry.OnThink();
        rig.Centers[sentry.Handle] = center;
        return builder;
    }

    /// <summary>A built dispenser of <paramref name="team"/>, its centre where the fact puts it.</summary>
    private static EntityHandle ABuiltDispenser(BuildingsRig rig, TFTeam team, Vector center)
    {
        EntityHandle builder = rig.AddBuilder(team);
        var dispenser = rig.Spawn<TFDispenser>(TFDispenser.MapClass);
        dispenser.StartPlacement(builder);
        rig.Clock.Now = 100f;
        dispenser.StartBuilding();
        rig.Clock.Now += TFObjectInfo.Of(TFObjectType.Dispenser)!.BuildTime;
        dispenser.OnThink();
        rig.Centers[dispenser.Handle] = center;
        return builder;
    }

    /// <summary>
    /// One sapped sentry: the red engineer's at (100, 0, 32), the blue spy's
    /// sapper riding it — its centre on the engineer's swing line — and both
    /// players at the origin facing +X.
    /// </summary>
    private static (BuildingsRig Rig, TFSapper Sapper, TFBaseObject Sentry, EntityHandle Engineer) ASappedBuilding()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle engineer = ABuilt(rig, TFTeam.Red, new Vector(100f, 0f, 32f));
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, engineer, spy);

        Assert.True(Use(rig).PlaceSapper(spy.EntryIndex));

        TFSapper sapper = rig.Buildings().OwnedBy(null, TFObjectType.AttachmentSapper, null).OfType<TFSapper>().Single();
        rig.Centers[sapper.Handle] = new Vector(40f, 0f, 64f);
        var sentry = rig.Buildings().OwnedBy(null, TFObjectType.Sentrygun, null).OfType<TFSentryGun>().Single();
        rig.Centers[sentry.Handle] = new Vector(60f, 0f, 64f);   // the building sits on the swing line
        return (rig, sapper, sentry, engineer);
    }

    /// <summary>
    /// A sentry still building, its centre on its engineer's swing line: the
    /// build started at the clock's 100 and no tick has run yet.
    /// </summary>
    private static (BuildingsRig Rig, TFSentryGun Sentry, EntityHandle Engineer) ABuildingSentry()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle engineer = rig.AddBuilder(TFTeam.Red);
        var sentry = rig.Spawn<TFSentryGun>(TFSentryGun.MapClass);
        sentry.StartPlacement(engineer);
        rig.Clock.Now = 100f;
        sentry.StartBuilding();
        rig.Centers[sentry.Handle] = new Vector(60f, 0f, 64f);
        StubEngine(rig, engineer);
        return (rig, sentry, engineer);
    }

    /// <summary>A built sentry wounded to half, its centre on its engineer's swing line.</summary>
    private static (BuildingsRig Rig, TFSentryGun Sentry, EntityHandle Engineer) AWoundedSentry()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle engineer = ABuilt(rig, TFTeam.Red, new Vector(60f, 0f, 64f));
        var sentry = rig.Buildings().OwnedBy(null, TFObjectType.Sentrygun, null).OfType<TFSentryGun>().Single();
        EntityHandle enemy = rig.AddBuilder(TFTeam.Blue);
        BuildingsRig.Hit(sentry, enemy, 100f, DamageType.Bullet);   // 150 → 50
        StubEngine(rig, engineer);
        rig.Purse.Pockets[MetalName] = 200;
        return (rig, sentry, engineer);
    }

    /// <summary>The engineer's hands on the swung wrench, carrying <paramref name="item"/>.</summary>
    private static void Holds(BuildingsRig rig, EntityHandle engineer, AttributeContainer item)
    {
        rig.Owners.Held[engineer.EntryIndex] = TFWrenchHook.WrenchScript;
        rig.Owners.ByName[engineer.EntryIndex] = new() { [TFWrenchHook.WrenchScript] = item };
    }

    /// <summary>One engineer's pair, built, both ends where the placement facts put them.</summary>
    private static (BuildingsRig Rig, TFTeleporter Entrance, TFTeleporter Exit, EntityHandle Builder) APair()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle builder = rig.AddBuilder(TFTeam.Red);
        var entrance = rig.Spawn<TFTeleporter>(TFTeleporter.MapClass);
        var exit = rig.Spawn<TFTeleporter>(TFTeleporter.MapClass);

        foreach (var (end, mode) in new[] { (entrance, 0), (exit, 1) })
        {
            end.StartPlacement(builder);
            end.SetObjectMode(mode);
            end.StartBuilding();
        }

        rig.Clock.Now += TFObjectInfo.Of(TFObjectType.Teleporter)!.BuildTime;
        entrance.OnThink();
        exit.OnThink();

        rig.Centers[entrance.Handle] = new Vector(100f, 0f, 32f);
        rig.Centers[exit.Handle] = new Vector(90f, 40f, 32f);
        return (rig, entrance, exit, builder);
    }

    /// <summary>The sappers the placement left, by the building they ride.</summary>
    private static TFSapper SapperOn(BuildingsRig rig, TFBaseObject building) =>
        rig.Buildings().OwnedBy(null, TFObjectType.AttachmentSapper, null).OfType<TFSapper>()
           .Single(s => s.BuiltOn == building.Handle);

    //---------------------------------------------------------------------
    // The placement
    //---------------------------------------------------------------------

    [Fact]
    public void The_sapper_slot_plants_on_the_enemy_building_in_front()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle builder = ABuilt(rig, TFTeam.Red, new Vector(100f, 0f, 32f));
        var sentry = rig.Buildings().OwnedBy(null, TFObjectType.Sentrygun, null).OfType<TFSentryGun>().Single();
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, builder, spy);

        Assert.True(Use(rig).PlaceSapper(spy.EntryIndex));

        TFSapper sapper = SapperOn(rig, sentry);
        Assert.Equal(sentry.Handle, sapper.BuiltOn);
        Assert.True(sentry.HasSapper);   // riding: the instant build's OnAddSapper
        Assert.Equal(new Vector(100f, 0f, 32f), rig.Spawner.Placed[sapper.Handle]);
        Assert.Contains(rig.Log.Lines, line => line.Text.Contains("obj_sentrygun sapped", StringComparison.Ordinal));
    }

    [Fact]
    public void A_planted_sapper_leaves_the_hands_for_the_last_weapon()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle builder = ABuilt(rig, TFTeam.Red, new Vector(100f, 0f, 32f));
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, builder, spy);
        var arms = new RecordingArms();

        Assert.True(Use(rig, arms: arms).PlaceSapper(spy.EntryIndex));

        // SwitchOwnersWeaponToLast (tf_weapon_builder.cpp:421): the placed
        // sapper is not held.
        Assert.Equal([$"last {spy}"], arms.Asked);
    }

    [Fact]
    public void A_refused_place_leaves_the_sapper_in_the_hands()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, spy);
        var arms = new RecordingArms();

        Assert.False(Use(rig, arms: arms).PlaceSapper(spy.EntryIndex));

        Assert.Empty(arms.Asked);
    }

    [Fact]
    public void The_sapper_slot_refuses_a_friendly_building()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle builder = ABuilt(rig, TFTeam.Blue, new Vector(100f, 0f, 32f));
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, builder, spy);

        Assert.False(Use(rig).PlaceSapper(spy.EntryIndex));
        Assert.Empty(rig.Buildings().OwnedBy(null, TFObjectType.AttachmentSapper, null));
    }

    [Fact]
    public void The_sapper_slot_refuses_an_already_sapped_building()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle builder = ABuilt(rig, TFTeam.Red, new Vector(100f, 0f, 32f));
        var sentry = rig.Buildings().OwnedBy(null, TFObjectType.Sentrygun, null).OfType<TFSentryGun>().Single();
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, builder, spy);

        Assert.True(Use(rig).PlaceSapper(spy.EntryIndex));
        Assert.False(Use(rig).PlaceSapper(spy.EntryIndex));   // one sapper a building

        Assert.Single(rig.Buildings().OwnedBy(null, TFObjectType.AttachmentSapper, null));
    }

    [Fact]
    public void The_sapper_slot_refuses_a_building_beyond_the_attach_distance()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle builder = ABuilt(rig, TFTeam.Red, new Vector(200f, 0f, 32f));
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, builder, spy);

        Assert.False(Use(rig).PlaceSapper(spy.EntryIndex));
        Assert.Empty(rig.Buildings().OwnedBy(null, TFObjectType.AttachmentSapper, null));
    }

    [Fact]
    public void The_sapper_slot_refuses_a_building_outside_the_view_cone()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        // Beside the spy: the flat dot is 0.707, under the 0.766 cone.
        EntityHandle builder = ABuilt(rig, TFTeam.Red, new Vector(100f, 100f, 32f));
        // Behind him: the dot is -1.
        EntityHandle behind = ABuilt(rig, TFTeam.Red, new Vector(-100f, 0f, 32f));
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, builder, behind, spy);

        Assert.False(Use(rig).PlaceSapper(spy.EntryIndex));
        Assert.Empty(rig.Buildings().OwnedBy(null, TFObjectType.AttachmentSapper, null));
    }

    [Fact]
    public void A_wall_between_ends_the_search()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle builder = ABuilt(rig, TFTeam.Red, new Vector(100f, 0f, 32f));
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, builder, spy);
        rig.BlockedEnds.Add(new Vector(100f, 0f, 32f));   // the eye's line stops short of the building

        Assert.False(Use(rig).PlaceSapper(spy.EntryIndex));
        Assert.Empty(rig.Buildings().OwnedBy(null, TFObjectType.AttachmentSapper, null));
    }

    [Fact]
    public void The_nearest_enemy_building_wins()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle builder = ABuilt(rig, TFTeam.Red, new Vector(100f, 0f, 32f));
        EntityHandle farther = ABuilt(rig, TFTeam.Red, new Vector(150f, 0f, 32f));
        var near = rig.Buildings().OwnedBy(null, TFObjectType.Sentrygun, null)
                      .Single(b => RigVectors.Same(rig.Centers[b.Handle], new Vector(100f, 0f, 32f)));
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, builder, farther, spy);

        Assert.True(Use(rig).PlaceSapper(spy.EntryIndex));

        Assert.Single(rig.Buildings().OwnedBy(null, TFObjectType.AttachmentSapper, null));
        Assert.Equal(near.Handle, SapperOn(rig, near).BuiltOn);
    }

    [Fact]
    public void A_sapped_teleporter_ends_up_sapped_at_both_ends()
    {
        var (rig, entrance, exit, builder) = APair();
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, builder, spy);

        Assert.True(Use(rig).PlaceSapper(spy.EntryIndex));

        Assert.True(entrance.HasSapper);
        Assert.True(exit.HasSapper);
        SapperOn(rig, entrance);
        SapperOn(rig, exit);
    }

    [Fact]
    public void A_still_building_exit_takes_its_pair_sapper()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle builder = rig.AddBuilder(TFTeam.Red);
        var entrance = rig.Spawn<TFTeleporter>(TFTeleporter.MapClass);
        var exit = rig.Spawn<TFTeleporter>(TFTeleporter.MapClass);

        entrance.StartPlacement(builder);
        entrance.SetObjectMode(0);
        entrance.StartBuilding();
        exit.StartPlacement(builder);
        exit.SetObjectMode(1);
        exit.StartBuilding();
        rig.Clock.Now += TFObjectInfo.Of(TFObjectType.Teleporter)!.BuildTime;
        entrance.OnThink();   // the entrance finished; the exit has not thought

        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, builder, spy);
        rig.Centers[entrance.Handle] = new Vector(80f, 0f, 32f);
        rig.Centers[exit.Handle] = new Vector(100f, 0f, 32f);

        Assert.True(Use(rig).PlaceSapper(spy.EntryIndex));

        // Stock's FindMatch gates on nothing built (tf_obj_teleporter.cpp
        // :1282-1326): the still-building exit holds its half of the pair.
        Assert.True(entrance.HasSapper);
        Assert.True(exit.HasSapper);
        SapperOn(rig, entrance);
        SapperOn(rig, exit);
    }

    //---------------------------------------------------------------------
    // The wrench's fix
    //---------------------------------------------------------------------

    [Fact]
    public void A_sapper_takes_only_the_wrenchs_fix()
    {
        var (rig, sapper, _, engineer) = ASappedBuilding();

        // No scope: nothing lands.
        Assert.Equal(0, BuildingsRig.Hit(sapper, engineer, TFSapperUse.WrenchDmgVsSapper, DamageType.Club));
        Assert.Equal(TFSapper.SapperMaxHealth, sapper.Health);

        // A wrong scope: nothing lands either.
        using (rig.Scopes.Push(TFDamageCustom.Backstab, TFWeaponId.Knife, TFKnifeHook.KnifeScript))
            Assert.Equal(0, BuildingsRig.Hit(sapper, engineer, TFSapperUse.WrenchDmgVsSapper, DamageType.Club));
        Assert.Equal(TFSapper.SapperMaxHealth, sapper.Health);

        // The wrench's fix: taken.
        using (rig.Scopes.Push(TFDamageCustom.WrenchFix, TFWeaponId.Wrench, TFWrenchHook.WrenchScript))
            Assert.Equal(TFSapperUse.WrenchDmgVsSapper,
                         BuildingsRig.Hit(sapper, engineer, TFSapperUse.WrenchDmgVsSapper, DamageType.Club));
        Assert.Equal(TFSapper.SapperMaxHealth - TFSapperUse.WrenchDmgVsSapper, sapper.Health);
    }

    /// <summary>
    /// The second acceptance arm of <c>CObjectSapper::OnTakeDamage</c>
    /// (tf_obj_sapper.cpp:562-610): past the wrench's fix, the sapper also
    /// takes the blow of a held weapon bearing <c>set_dmg_apply_to_sapper</c>
    /// — the Homewrecker's and the Maul's arm — and one without stays refused.
    /// </summary>
    [Fact]
    public void A_sapper_takes_the_melee_blow_of_a_weapon_bearing_the_attribute()
    {
        var (rig, sapper, _, engineer) = ASappedBuilding();
        rig.Owners.Held[0] = "tf_weapon_fireaxe";   // the Homewrecker's row
        rig.Owners.Items[0] = rig.AttributeItem("set_dmg_apply_to_sapper",
                                                AttributeDescriptionFormat.Additive, 1f);

        Assert.Equal(35, BuildingsRig.Hit(sapper, engineer, 35f, DamageType.Club));
        Assert.Equal(TFSapper.SapperMaxHealth - 35, sapper.Health);

        // The plain arm stands beside it: no item, no blow lands.
        var (plainRig, plainSapper, _, plainEngineer) = ASappedBuilding();
        Assert.Equal(0, BuildingsRig.Hit(plainSapper, plainEngineer, 35f, DamageType.Club));
    }

    /// <summary>
    /// A Pyro's sapper swing at a sapped teleporter (the Homewrecker's <c>set_dmg_apply_to_sapper</c> arm,
    /// tf_weaponbase_melee.cpp:469-494: the line, then the ±18 hull, ignoring players, onto a friendly object that has a
    /// sapper). The teleporter's box is TELEPORTER_MINS/MAXS, 48 u a side and 12 u tall (tf_obj_teleporter.cpp:34-35), its
    /// origin 48 u off the Pyro's feet, where his 24 u and its 24 u touch. From the floor, his eye 68 u up and aimed at its near
    /// top edge, the 48 u swing's line ends short and the hull reaches its top: the blow lands on the sapper. Stood on it, his
    /// eye 80 u over its origin and aimed down at its far top edge, the hull ends 3 u over its top and nothing is struck (the
    /// live Pybro's miss, 1 of 13 sappers off on ss_ai_tf_jump at c3f1e73487; scripted from the floor at 49 u, 5 of 6).
    /// Crouched (a 45 u eye) the swing lands from on top, its eye 57 u over the origin, and from the floor 66 u off.
    /// The world here is the teleporter's box alone, swept exactly.
    /// </summary>
    [Fact]
    public void A_melee_swing_reaches_a_sapped_teleporters_sapper_from_the_floor_and_not_from_on_top()
    {
        Assert.Equal((true, false), (SwingAtATeleporter(new Vector(0f, 0f, 68f), new Vector(24f, 0f, 12f)),
                                     SwingAtATeleporter(new Vector(58f, 0f, 80f), new Vector(72f, 0f, 12f))));
        Assert.Equal((true, true), (SwingAtATeleporter(new Vector(58f, 0f, 57f), new Vector(72f, 0f, 12f)),
                                    SwingAtATeleporter(new Vector(-18f, 0f, 45f), new Vector(24f, 0f, 12f))));
    }

    /// <summary>
    /// A Homewrecker's 48 u swing from <paramref name="eye"/> aimed at <paramref name="aim"/> on a sapped red teleporter whose origin
    /// is (48, 0, 0): whether the sapper riding it took the blow.
    /// </summary>
    private static bool SwingAtATeleporter(Vector eye, Vector aim)
    {
        var (rig, entrance, _, builder) = APair();
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        EntityHandle pyro = rig.AddBuilder(TFTeam.Red, TFClass.Pyro);
        StubEngine(rig, builder, spy, pyro);
        Assert.True(Use(rig).PlaceSapper(spy.EntryIndex));
        TFSapper sapper = SapperOn(rig, entrance);

        Vector origin = new(48f, 0f, 0f), mins = origin + new Vector(-24f, -24f, 0f), maxs = origin + new Vector(24f, 24f, 12f);
        rig.Centers[entrance.Handle] = origin + new Vector(0f, 0f, 6f);
        Vector to = aim - eye;
        float pitch = MathF.Atan2(-to.Z, MathF.Sqrt(to.X * to.X + to.Y * to.Y)) * (180f / MathF.PI);
        float yaw = MathF.Atan2(to.Y, to.X) * (180f / MathF.PI);
        rig.Engine.Returns("Players.GetShootOrigin", eye);
        rig.Engine.Returns("Entities.GetEyeAngles", new Vector(pitch, yaw, 0f));
        rig.Engine.ReturnsEachCall("WorldQuery.TraceLine", () =>
        {
            EngineCall call = rig.Engine.Last("WorldQuery.TraceLine") ?? default;
            Vector start = call.ArgAs<Vector>(0), end = call.ArgAs<Vector>(1);
            return SweptEntry(start, end, 0f, mins, maxs) is { } f
                ? new TraceResult(true, f, start + (end - start) * f, Vector.Zero, entrance.Handle)
                : default;
        });
        rig.Engine.ReturnsEachCall("WorldQuery.TraceHull", () =>
        {
            EngineCall call = rig.Engine.Last("WorldQuery.TraceHull") ?? default;
            float half = call.ArgAs<Vector>(3).X;
            return SweptEntry(call.ArgAs<Vector>(0), call.ArgAs<Vector>(1), half, mins, maxs) is not null
                ? new HullResult(true, false, entrance.Handle)
                : default;
        });

        Use(rig).MeleeSmack(pyro.EntryIndex, 48f, 35f);
        return rig.Engine.AllOf("Damage.TakeDamage").Any(c => c.ArgAs<EntityHandle>(0) == sapper.Handle);
    }

    /// <summary>
    /// Where along <paramref name="start"/> to <paramref name="end"/> a cube of half width <paramref name="half"/> first meets the
    /// box <paramref name="mins"/>..<paramref name="maxs"/> (the segment against the box widened by it, by slabs), or null.
    /// </summary>
    private static float? SweptEntry(Vector start, Vector end, float half, Vector mins, Vector maxs)
    {
        float enter = 0f, leave = 1f;
        float[] s = [start.X, start.Y, start.Z], d = [end.X - start.X, end.Y - start.Y, end.Z - start.Z];
        float[] lo = [mins.X - half, mins.Y - half, mins.Z - half], hi = [maxs.X + half, maxs.Y + half, maxs.Z + half];
        for (int axis = 0; axis < 3; axis++)
        {
            if (MathF.Abs(d[axis]) < 1e-6f)
            {
                if (s[axis] < lo[axis] || s[axis] > hi[axis])
                    return null;
                continue;
            }

            float a = (lo[axis] - s[axis]) / d[axis], b = (hi[axis] - s[axis]) / d[axis];
            (enter, leave) = (MathF.Max(enter, MathF.Min(a, b)), MathF.Min(leave, MathF.Max(a, b)));
            if (enter > leave)
                return null;
        }

        return enter;
    }

    [Fact]
    public void The_wrenchs_smack_hurts_the_sapper_on_a_friendly_building()
    {
        var (rig, sapper, _, engineer) = ASappedBuilding();

        Assert.Equal(WrenchSmackResult.Useful, Use(rig).WrenchSmack(engineer.EntryIndex, Swing));

        var hit = Assert.Single(rig.Engine.AllOf("Damage.TakeDamage"));
        Assert.Equal(sapper.Handle, hit.ArgAs<EntityHandle>(0));
        Assert.Equal(engineer, hit.ArgAs<EntityHandle>(1));
        Assert.Equal(65f, hit.ArgAs<float>(2));   // WRENCH_DMG_VS_SAPPER
        Assert.Equal(DamageType.Club, hit.ArgAs<DamageType>(3));
    }

    /// <summary>
    /// Stock's swing passes every player (<c>CTraceFilterIgnorePlayers</c>, tf_weapon_wrench.cpp:172): a teammate hugging the gun,
    /// standing on the swing line between the engineer and his sapped sentry, does not take the blow (r5pyr: the port's trace
    /// ignored only the swinger, so an Engineer at his gun blocked the Pybro's swing).
    /// </summary>
    [Fact]
    public void A_player_between_the_swing_and_the_building_does_not_block_it()
    {
        var (rig, sapper, _, engineer) = ASappedBuilding();
        EntityHandle teammate = rig.AddBuilder(TFTeam.Red);
        rig.Centers[teammate] = new Vector(30f, 0f, 64f);   // on the swing line, nearer than the sapper at 40

        Assert.Equal(WrenchSmackResult.Useful, Use(rig).WrenchSmack(engineer.EntryIndex, Swing));
        var hit = Assert.Single(rig.Engine.AllOf("Damage.TakeDamage"));
        Assert.Equal(sapper.Handle, hit.ArgAs<EntityHandle>(0));
    }

    /// <summary>
    /// The second review's A4: two teammates overlapping on the swing line. The seam ignores one player, so a line that swapped its
    /// ignore met the first again from inside the second and ran out of passes: a miss. The building stands 20 u off the line, which
    /// the line reaches and the reach's fallback (18 u) does not, so only the line can find it.
    /// </summary>
    [Fact]
    public void Two_overlapping_players_on_the_swing_line_do_not_block_it()
    {
        var (rig, sapper, sentry, engineer) = ASappedBuilding();
        rig.Centers[sapper.Handle] = new Vector(40f, 20f, 64f);
        rig.Centers[sentry.Handle] = new Vector(60f, 20f, 64f);
        EntityHandle first = rig.AddBuilder(TFTeam.Red), second = rig.AddBuilder(TFTeam.Red);
        rig.Centers[first] = new Vector(20f, 0f, 64f);
        rig.Centers[second] = new Vector(28f, 0f, 64f);   // inside the first's box

        Assert.Equal(WrenchSmackResult.Useful, Use(rig).WrenchSmack(engineer.EntryIndex, Swing));
        var hit = Assert.Single(rig.Engine.AllOf("Damage.TakeDamage"));
        Assert.Equal(sapper.Handle, hit.ArgAs<EntityHandle>(0));
    }

    [Fact]
    public void The_smack_lands_on_the_nearest_sapper_the_swing_reaches()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle engineer = ABuilt(rig, TFTeam.Red, new Vector(100f, 0f, 32f));
        EntityHandle dispenserBuilder = ABuiltDispenser(rig, TFTeam.Red, new Vector(80f, 0f, 32f));
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, engineer, dispenserBuilder, spy);

        // Two sapped buildings: the placement takes the nearest first, then
        // skips it for the farther one.
        Assert.True(Use(rig).PlaceSapper(spy.EntryIndex));
        Assert.True(Use(rig).PlaceSapper(spy.EntryIndex));

        TFDispenser dispenser = rig.Buildings().OwnedBy(null, TFObjectType.Dispenser, null).OfType<TFDispenser>().Single();
        TFSentryGun sentry = rig.Buildings().OwnedBy(null, TFObjectType.Sentrygun, null).OfType<TFSentryGun>().Single();
        TFSapper onDispenser = SapperOn(rig, dispenser);
        TFSapper onSentry = SapperOn(rig, sentry);
        rig.Centers[dispenser.Handle] = new Vector(40f, 0f, 64f);   // the nearer, on the swing line
        rig.Centers[sentry.Handle] = new Vector(60f, 0f, 64f);      // the farther, also on it

        Assert.Equal(WrenchSmackResult.Useful, Use(rig).WrenchSmack(engineer.EntryIndex, Swing));

        // Stock's trace lands the blow on the nearest hit along the swing
        // (tf_weapon_wrench.cpp:170-186) — the dispenser's sapper at 40, not
        // the sentry's at 60 that enumeration order used to hand it.
        var hit = Assert.Single(rig.Engine.AllOf("Damage.TakeDamage"));
        Assert.Equal(onDispenser.Handle, hit.ArgAs<EntityHandle>(0));
    }

    [Fact]
    public void The_wrench_leaves_an_enemy_sapper_alone()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle builder = ABuilt(rig, TFTeam.Blue, new Vector(100f, 0f, 32f));
        var sentry = rig.Buildings().OwnedBy(null, TFObjectType.Sentrygun, null).OfType<TFSentryGun>().Single();
        EntityHandle spy = rig.AddBuilder(TFTeam.Red, TFClass.Spy);   // the red spy saps the blue sentry
        EntityHandle engineer = rig.AddBuilder(TFTeam.Red);
        StubEngine(rig, builder, spy, engineer);

        Assert.True(Use(rig).PlaceSapper(spy.EntryIndex));
        rig.Centers[SapperOn(rig, sentry).Handle] = new Vector(40f, 0f, 64f);

        // The building is the engineer's enemy: OnFriendlyBuildingHit names
        // nothing.
        Assert.Equal(WrenchSmackResult.None, Use(rig).WrenchSmack(engineer.EntryIndex, Swing));
        Assert.Empty(rig.Engine.AllOf("Damage.TakeDamage"));
    }

    [Fact]
    public void The_wrench_leaves_the_enemy_building_alone()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle builder = ABuilt(rig, TFTeam.Blue, new Vector(60f, 0f, 64f));
        EntityHandle engineer = rig.AddBuilder(TFTeam.Red);
        StubEngine(rig, builder, engineer);

        // The building is the engineer's enemy: OnFriendlyBuildingHit names
        // nothing, sapper or no.
        Assert.Equal(WrenchSmackResult.None, Use(rig).WrenchSmack(engineer.EntryIndex, Swing));
        Assert.Empty(rig.Engine.AllOf("Damage.TakeDamage"));
    }

    [Fact]
    public void The_smack_repairs_the_wounded_building_under_it()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle engineer = ABuilt(rig, TFTeam.Red, new Vector(60f, 0f, 64f));   // on the swing line
        var sentry = rig.Buildings().OwnedBy(null, TFObjectType.Sentrygun, null).OfType<TFSentryGun>().Single();
        EntityHandle enemy = rig.AddBuilder(TFTeam.Blue);
        BuildingsRig.Hit(sentry, enemy, 30f, DamageType.Bullet);   // 150 → 120
        StubEngine(rig, engineer);
        rig.Purse.Pockets[MetalName] = 200;

        Assert.Equal(WrenchSmackResult.Useful, Use(rig).WrenchSmack(engineer.EntryIndex, Swing));

        // OnWrenchHit's repair (tf_obj.cpp:2807-2822): 30 health for 10 metal.
        Assert.Equal(150, sentry.Health);
        Assert.Equal(190, rig.Purse.Pockets[MetalName]);
        Assert.Empty(rig.Engine.AllOf("Damage.TakeDamage"));   // no sapper rode: no blow
    }

    [Fact]
    public void The_whack_hurries_the_build_while_it_stands()
    {
        var (rig, sentry, engineer) = ABuildingSentry();

        // OnConstructionHit (tf_obj.cpp:2154-2175) takes the whack;
        // GetConstructionMultiplier's 1 + tf_construction_build_rate_multiplier
        // (:2183, :2200) rides the next tick's slice.
        Assert.Equal(WrenchSmackResult.Useful, Use(rig, constructionRate: ConstructionRate(rig)).WrenchSmack(engineer.EntryIndex, Swing));
        Assert.False(sentry.IsBuilt);

        rig.Clock.Now = 100.5f;
        sentry.OnThink();

        // The half second under the whack builds at 2.5: (150 - 1) * 0.125
        // pays 18 health where a plain half second pays 7.
        Assert.Equal(19, sentry.Health);

        rig.Clock.Now = 109.5f;
        sentry.OnThink();

        // The accrual keeps the boost's share after the window: 0.125 + 9/10
        // finishes a tenth early, where the plain clock stands at 0.95.
        Assert.True(sentry.IsBuilt);
    }

    [Fact]
    public void The_whacks_boost_expires_with_its_second()
    {
        var (rig, sentry, engineer) = ABuildingSentry();

        Assert.Equal(WrenchSmackResult.Useful, Use(rig, constructionRate: ConstructionRate(rig)).WrenchSmack(engineer.EntryIndex, Swing));

        rig.Clock.Now = 100.5f;
        sentry.OnThink();
        Assert.Equal(19, sentry.Health);

        // The window's edge was curtime + 1 (tf_obj.cpp:2160): past 101 the
        // entry is pruned on the walk (:2191) and the next second is plain —
        // 0.125 + 1/10, not the lingering 2.5's 0.375.
        rig.Clock.Now = 101.5f;
        sentry.OnThink();
        Assert.Equal(34, sentry.Health);
    }

    [Fact]
    public void The_whacks_value_is_the_convar_times_the_wrenchs_attribute()
    {
        var (rig, sentry, engineer) = ABuildingSentry();
        Holds(rig, engineer, Item(30061, "mult_construction_value", 2f));

        // GetConstructionValue (tf_weapon_wrench.cpp:334-339): the convar's
        // 1.5 times the swung wrench's mult_construction_value.
        Assert.Equal(WrenchSmackResult.Useful, Use(rig, constructionRate: ConstructionRate(rig), owners: rig.Owners, hooks: rig.Hooks)
                      .WrenchSmack(engineer.EntryIndex, Swing));

        rig.Clock.Now = 100.5f;
        sentry.OnThink();

        // 1 + 3 over the half second: (150 - 1) * 0.2 pays 29 health.
        Assert.Equal(30, sentry.Health);
    }

    [Fact]
    public void The_swung_wrenchs_repair_attribute_scales_the_repair()
    {
        var (rig, sentry, engineer) = AWoundedSentry();
        Holds(rig, engineer, Item(30062, "mult_repair_value", 0.5f));

        Assert.Equal(WrenchSmackResult.Useful, Use(rig, owners: rig.Owners, hooks: rig.Hooks).WrenchSmack(engineer.EntryIndex, Swing));

        // GetRepairAmount's arm (tf_weapon_wrench.cpp:344-349): 100 * 0.5,
        // then the metal ratio's ceil — 17 metal carries the 51 it buys.
        Assert.Equal(101, sentry.Health);
        Assert.Equal(183, rig.Purse.Pockets[MetalName]);
    }

    [Fact]
    public void The_smack_pours_the_upgrade_metal_into_a_whole_one()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle engineer = ABuilt(rig, TFTeam.Red, new Vector(60f, 0f, 64f));
        var sentry = rig.Buildings().OwnedBy(null, TFObjectType.Sentrygun, null).OfType<TFSentryGun>().Single();
        StubEngine(rig, engineer);
        rig.Purse.Pockets[MetalName] = 200;

        Assert.Equal(WrenchSmackResult.Useful, Use(rig).WrenchSmack(engineer.EntryIndex, Swing));

        // Whole and unsapped: the swing's metal goes onto the level's pot
        // (CheckUpgradeOnHit, tf_obj.cpp:2846-2914).
        Assert.Equal(25, sentry.UpgradeMetal);
        Assert.Equal(175, rig.Purse.Pockets[MetalName]);
    }

    /// <summary>
    /// The engine's hull sweep, not the centre: the sentry stands beside the
    /// swing's thin line — its centre past the hull's half-width, its solid
    /// box inside it — and the hull stops on the building, so the whack
    /// lands and the upgrade metal rises by the whack's value (stock's
    /// UTIL_TraceHull, tf_weapon_wrench.cpp:174-177).
    /// </summary>
    [Fact]
    public void The_whack_upgrades_the_sentry_the_swing_hull_stops_on()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle engineer = ABuilt(rig, TFTeam.Red, new Vector(60f, 30f, 64f));   // beside the line, inside the hull
        StubEngine(rig, engineer);
        rig.Purse.Pockets[MetalName] = 200;

        Assert.Equal(WrenchSmackResult.Useful, Use(rig).WrenchSmack(engineer.EntryIndex, Swing));

        var sentry = rig.Buildings().OwnedBy(null, TFObjectType.Sentrygun, null).OfType<TFSentryGun>().Single();

        // CheckUpgradeOnHit (tf_obj.cpp:2846-2914): the whack's metal rides
        // the building the hull stopped on.
        Assert.Equal(25, sentry.UpgradeMetal);
        Assert.Equal(175, rig.Purse.Pockets[MetalName]);
    }

    /// <summary>
    /// Past the swing's reach the hull meets nothing: no building is named,
    /// the whack lands nowhere and the metal stays in the purse.
    /// </summary>
    [Fact]
    public void A_swing_past_the_sentry_hits_nothing()
    {
        var rig = new BuildingsRig();
        rig.StubWorld();
        EntityHandle engineer = ABuilt(rig, TFTeam.Red, new Vector(140f, 0f, 64f));   // past the reach's end
        StubEngine(rig, engineer);
        rig.Purse.Pockets[MetalName] = 200;

        Assert.Equal(WrenchSmackResult.None, Use(rig).WrenchSmack(engineer.EntryIndex, Swing));

        var sentry = rig.Buildings().OwnedBy(null, TFObjectType.Sentrygun, null).OfType<TFSentryGun>().Single();
        Assert.Equal(0, sentry.UpgradeMetal);
        Assert.Equal(200, rig.Purse.Pockets[MetalName]);
    }

    [Fact]
    public void A_sapper_beyond_the_swing_is_unhurt()
    {
        var (rig, sapper, sentry, engineer) = ASappedBuilding();
        rig.Centers[sentry.Handle] = new Vector(40f, 200f, 64f);   // beside the swing line, not on it

        Assert.Equal(WrenchSmackResult.None, Use(rig).WrenchSmack(engineer.EntryIndex, Swing));
        Assert.Empty(rig.Engine.AllOf("Damage.TakeDamage"));
    }

    [Fact]
    public void A_wall_before_the_sapper_stops_the_smack()
    {
        var (rig, sapper, sentry, engineer) = ASappedBuilding();
        // Just past the swing's end, still inside the hull — and the wall
        // the swing's line stops on, short of it.
        rig.Centers[sentry.Handle] = new Vector(Swing + 2f, 0f, 64f);
        rig.BlockedEnds.Add(Eye + new Vector(Swing, 0f, 0f));

        Assert.Equal(WrenchSmackResult.None, Use(rig).WrenchSmack(engineer.EntryIndex, Swing));
        Assert.Empty(rig.Engine.AllOf("Damage.TakeDamage"));
    }

    [Fact]
    public void The_pair_s_sapper_takes_the_same_blow()
    {
        var (rig, entrance, exit, builder) = APair();
        EntityHandle spy = rig.AddBuilder(TFTeam.Blue, TFClass.Spy);
        StubEngine(rig, builder, spy);
        Assert.True(Use(rig).PlaceSapper(spy.EntryIndex));

        TFSapper first = SapperOn(rig, entrance);
        TFSapper second = SapperOn(rig, exit);
        rig.Centers[entrance.Handle] = new Vector(40f, 0f, 64f);   // on the swing line
        rig.Centers[exit.Handle] = new Vector(500f, 300f, 64f);   // well beyond it

        Assert.Equal(WrenchSmackResult.Useful, Use(rig).WrenchSmack(builder.EntryIndex, Swing));

        var hits = rig.Engine.AllOf("Damage.TakeDamage").ToList();
        Assert.Equal(2, hits.Count);
        Assert.All(hits, hit => Assert.Equal(65f, hit.ArgAs<float>(2)));   // WRENCH_DMG_VS_SAPPER
        Assert.All(hits, hit => Assert.Equal(builder, hit.ArgAs<EntityHandle>(1)));
        Assert.Equal(new HashSet<EntityHandle> { first.Handle, second.Handle },
                     hits.Select(hit => hit.ArgAs<EntityHandle>(0)).ToHashSet());
    }

    [Fact]
    public void The_wrenchs_fix_kills_the_sapper_and_frees_the_building()
    {
        var (rig, sapper, sentry, engineer) = ASappedBuilding();

        using (rig.Scopes.Push(TFDamageCustom.WrenchFix, TFWeaponId.Wrench, TFWrenchHook.WrenchScript))
        {
            BuildingsRig.Hit(sapper, engineer, TFSapperUse.WrenchDmgVsSapper, DamageType.Club);
            BuildingsRig.Hit(sapper, engineer, TFSapperUse.WrenchDmgVsSapper, DamageType.Club);
        }

        Assert.True(sapper.IsDead);
        Assert.False(sentry.HasSapper);
        Assert.True(sentry.IsDisabled);   // the SAPPER_REMOVE_DISABLE_TIME stumble
    }

    /// <summary>The lag world's rewind line: the victim's x at <paramref name="tick"/>.</summary>
    private static Vector At(int tick) => new(100f + 10f * (tick - 100), 0f, 0f);

    [Fact]
    public void The_wrench_smack_traces_inside_the_lag_session()
    {
        var (rig, _, _, engineer) = ASappedBuilding();

        var world = new LagWorld();
        world.Add(engineer.EntryIndex);
        world.Players[engineer.EntryIndex] = new LagPlayer(engineer);   // the rig's handle, as the seam names it
        LagPlayer victim = world.Add(4);
        world.Players[engineer.EntryIndex].Latency = 5 * LagWorld.Tick;
        var commands = new PlayerCurrentCommands();
        var lag = new LagCompensation(world, new LagSettings(), commands, new RecordingLog());
        for (int tick = 100; tick <= 110; tick++)
        {
            world.At(tick);
            victim.Origin = At(tick);
            lag.RecordFrame();
        }

        var inside = new List<bool>();
        var seen = new List<Vector>();
        rig.Engine.ReturnsEachCall("WorldQuery.TraceLine", () =>
        {
            inside.Add(lag.IsCurrentlyDoingLagCompensation);
            seen.Add(victim.Origin);
            return new TraceResult(true, 1f, default, default, EntityHandle.None);   // a clear swing line
        });

        var cmd = new UserCmd { TickCount = 105, CommandNumber = 7, Buttons = Attack };
        using (commands.Begin(engineer, in cmd))
            Assert.Equal(WrenchSmackResult.Useful, Use(rig, lag).WrenchSmack(engineer.EntryIndex, Swing));

        Assert.True(Assert.Single(inside));                 // the swing's trace runs inside the session
        Assert.Equal(At(105), Assert.Single(seen));         // the building pick sees the rewound world
        Assert.Equal(At(110), victim.Origin);               // put back after
        Assert.False(lag.IsCurrentlyDoingLagCompensation);
        Assert.Single(rig.Engine.AllOf("Damage.TakeDamage"));   // the blow still lands on the sapper
    }

    [Fact]
    public void Without_the_compensation_the_same_smack_traces_outside_a_session()
    {
        var (rig, _, _, engineer) = ASappedBuilding();

        var world = new LagWorld();
        world.Add(engineer.EntryIndex);
        world.Players[engineer.EntryIndex] = new LagPlayer(engineer);
        LagPlayer victim = world.Add(4);
        world.Players[engineer.EntryIndex].Latency = 5 * LagWorld.Tick;
        var commands = new PlayerCurrentCommands();
        var lag = new LagCompensation(world, new LagSettings(), commands, new RecordingLog());
        for (int tick = 100; tick <= 110; tick++)
        {
            world.At(tick);
            victim.Origin = At(tick);
            lag.RecordFrame();
        }

        var inside = new List<bool>();
        var seen = new List<Vector>();
        rig.Engine.ReturnsEachCall("WorldQuery.TraceLine", () =>
        {
            inside.Add(lag.IsCurrentlyDoingLagCompensation);
            seen.Add(victim.Origin);
            return new TraceResult(true, 1f, default, default, EntityHandle.None);
        });

        var cmd = new UserCmd { TickCount = 105, CommandNumber = 7, Buttons = Attack };
        using (commands.Begin(engineer, in cmd))
            Assert.Equal(WrenchSmackResult.Useful, Use(rig, null).WrenchSmack(engineer.EntryIndex, Swing));

        Assert.False(Assert.Single(inside));
        Assert.Equal(At(110), Assert.Single(seen));         // the trace saw the current spot
        Assert.Single(rig.Engine.AllOf("Damage.TakeDamage"));
    }

    //---------------------------------------------------------------------
    // The links: the wrench hook and the sap command
    //---------------------------------------------------------------------

    /// <summary>The sapper seam as a recording, for the hook and command facts.</summary>
    private sealed class RecordingSappers : ITFSapperState
    {
        public List<(int Owner, float Range)> Smacks { get; } = new();
        public List<(int Owner, float Range, float Amount)> Melecs { get; } = new();
        public int Placements { get; private set; }

        /// <summary>What the next wrench smack answers: true is the building's
        /// own <c>WrenchHit</c> doing its work, false the swing landing on
        /// nothing or on a building that needed nothing.</summary>
        public WrenchSmackResult SmacksAnswer { get; set; } = WrenchSmackResult.Useful;

        public bool PlaceSapper(int ownerIndex)
        {
            Placements++;
            return true;
        }

        public bool FindSappable(int ownerIndex, out EntityHandle building, out Vector point)
        {
            building = EntityHandle.None;
            point = Vector.Zero;
            return false;
        }

        public WrenchSmackResult WrenchSmack(int ownerIndex, float range)
        {
            Smacks.Add((ownerIndex, range));
            return SmacksAnswer;
        }

        /// <summary>The hand-out the server's seam shape: the last smack's
        /// outcome named once — the sound is chosen from the answer the
        /// swing's own ask gave, null when the swing met nothing.</summary>
        public string? TakeWrenchSound(int ownerIndex) => SmacksAnswer switch
        {
            WrenchSmackResult.Useful => TFWrenchHook.SuccessSound,
            WrenchSmackResult.Futile => TFWrenchHook.FailureSound,
            _ => null,
        };

        public bool MeleeSmack(int ownerIndex, float range, float amount)
        {
            Melecs.Add((ownerIndex, range, amount));
            return true;
        }
    }

    [Fact]
    public void The_wrenchs_swing_asks_the_sapper_seam()
    {
        var sappers = new RecordingSappers();
        var world = new TFWeaponWorld(sappers, new TFWrenchHook(sappers));
        var (w, vm) = world.Armed("tf_weapon_wrench", clip: -1, reserve: 0);

        world.Run(w, vm, Attack, now: 10f, seed: 1);
        world.Run(w, vm, 0, now: 10.115f);   // the smack asks nothing: the hit went at the swing

        Assert.Equal(new[] { (TFWeaponWorld.Owner, TFWrenchHook.SmackRange) }, sappers.Smacks);
    }

    [Fact]
    public void No_other_weapon_asks_the_sapper_seam()
    {
        var sappers = new RecordingSappers();
        var world = new TFWeaponWorld(sappers, new TFWrenchHook(sappers));
        var (w, vm) = world.Armed("tf_weapon_bat", clip: -1, reserve: 0);

        world.Run(w, vm, Attack, now: 10f, seed: 1);

        Assert.Empty(sappers.Smacks);
    }

    /// <summary>
    /// Stock's <c>CTFWrench::Smack</c> (:180-193): when the swing lands on a
    /// friendly building, <c>OnFriendlyBuildingHit</c> replaces the usual
    /// smack — the building's hit plays the script's SPECIAL1 for a whack
    /// that did its work, and the plain melee hit (its <c>HitWorld</c>
    /// sound, its world decal) does not also run.
    /// </summary>
    [Fact]
    public void The_building_hit_replaces_the_plain_smack()
    {
        var sappers = new RecordingSappers { SmacksAnswer = WrenchSmackResult.Useful };
        var world = new TFWeaponWorld(sappers, new TFWrenchHook(sappers));
        var (w, vm) = world.Armed("tf_weapon_wrench", clip: -1, reserve: 0);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.MeleeSeed(1500, 10000));
        world.Run(w, vm, 0, now: 10.25f);   // the smack's own frame

        Assert.Equal(new[] { "Weapon_Wrench.Miss", TFWrenchHook.SuccessSound }, world.Arms.Sounds);
        Assert.Empty(world.Effects.Swings);   // the plain melee stays out of the building's way
    }

    /// <summary>
    /// Stock's else (:194-198): a swing that met no friendly building smacks
    /// as usual: the plain melee runs, and neither building sound plays.
    /// </summary>
    [Fact]
    public void The_swing_that_meets_no_building_smacks_as_usual()
    {
        var sappers = new RecordingSappers { SmacksAnswer = WrenchSmackResult.None };
        var world = new TFWeaponWorld(sappers, new TFWrenchHook(sappers));
        var (w, vm) = world.Armed("tf_weapon_wrench", clip: -1, reserve: 0);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.MeleeSeed(1500, 10000));
        world.Run(w, vm, 0, now: 10.25f);

        Assert.Equal(new[] { "Weapon_Wrench.Miss" }, world.Arms.Sounds);
        Assert.Single(world.Effects.Swings);   // BaseClass::Smack's own arm
    }

    /// <summary>
    /// <c>OnFriendlyBuildingHit</c>'s failure arm (:130-139): a whack on a
    /// friendly building that did no work plays SPECIAL2, and the plain melee
    /// still stays out of the building's way.
    /// </summary>
    [Fact]
    public void A_futile_whack_on_a_building_plays_the_failure_sound_alone()
    {
        var sappers = new RecordingSappers { SmacksAnswer = WrenchSmackResult.Futile };
        var world = new TFWeaponWorld(sappers, new TFWrenchHook(sappers));
        var (w, vm) = world.Armed("tf_weapon_wrench", clip: -1, reserve: 0);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.MeleeSeed(1500, 10000));
        world.Run(w, vm, 0, now: 10.25f);

        Assert.Equal(new[] { "Weapon_Wrench.Miss", TFWrenchHook.FailureSound }, world.Arms.Sounds);
        Assert.Empty(world.Effects.Swings);
    }

    [Fact]
    public void AMeleeWithDmgApplyToSapperHitsTheSapperOnAFriendlyBuilding()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = ItemWith("set_dmg_apply_to_sapper",
                                                            AttributeDescriptionFormat.Additive, 1f);
        var (w, vm) = world.Armed("tf_weapon_bat", clip: -1, reserve: 0);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.MeleeSeed(1500, 10000));
        Assert.Empty(world.Sapper.Melecs);   // the ask rides the smack, like the swing's own hit

        world.Run(w, vm, 0, now: 10.25f);

        // The Homewrecker's and the Maul's swing (set_dmg_apply_to_sapper,
        // tf_weaponbase_melee.cpp:469-494): the smack asks the seam for the
        // sapper on the friendly building, at the swing's reach and blow.
        Assert.Equal((TFWeaponWorld.Owner, TFWeaponTypes.SwingRange, 35f),
                     Assert.Single(world.Sapper.Melecs));
        Assert.Single(world.Effects.Swings);   // the swing's own hit stands beside it
    }

    [Fact]
    public void AMeleeWithoutItHitsTheBuilding()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed("tf_weapon_bat", clip: -1, reserve: 0);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.MeleeSeed(1500, 10000));
        world.Run(w, vm, 0, now: 10.25f);

        // Without the attribute the swing runs its plain trace and nothing
        // asks for the sapper.
        Assert.Empty(world.Sapper.Melecs);
        Assert.Single(world.Effects.Swings);
    }

    /// <summary>An item holding one named attribute, the melee tests' shape.</summary>
    private static TF2.Shared.Econ.IAttributeProvider ItemWith(string hook, AttributeDescriptionFormat format,
                                                               float value)
    {
        int defindex = 1;
        var container = new AttributeContainer(null, AttributeProviderType.Generic);
        container.Set(AttributeValue.OfFloat(
            new AttributeDefinition(defindex, "attr " + defindex, hook, format,
                                    AttributeEffectType.Neutral, false, false,
                                    AttributeValueType.Default, MergedKeys.Block("x")), value));
        return container;
    }

    [Fact]
    public void The_sap_command_asks_the_seam()
    {
        var sappers = new RecordingSappers();
        var rig = new BuildingsRig();
        (EntityHandle spy, _) = rig.Players.Add(TFTeam.Blue, TFClass.Spy);
        var command = new TFSapperCommand(sappers, rig.Players, rig.Log);

        Assert.True(command.Handle(spy, "sap", ReadOnlySpan<string>.Empty));
        Assert.Equal(1, sappers.Placements);
    }

    [Fact]
    public void The_sap_command_passes_other_verbs_through()
    {
        var sappers = new RecordingSappers();
        var rig = new BuildingsRig();
        (EntityHandle spy, _) = rig.Players.Add(TFTeam.Blue, TFClass.Spy);
        var command = new TFSapperCommand(sappers, rig.Players, rig.Log);

        Assert.False(command.Handle(spy, "build", ReadOnlySpan<string>.Empty));
        Assert.Equal(0, sappers.Placements);
    }

    [Fact]
    public void The_sap_command_refuses_a_player_who_is_not_a_spy()
    {
        var sappers = new RecordingSappers();
        var rig = new BuildingsRig();
        (EntityHandle soldier, _) = rig.Players.Add(TFTeam.Blue, TFClass.Soldier);
        var command = new TFSapperCommand(sappers, rig.Players, rig.Log);

        // Stock reaches the placement only through the spy's tf_weapon_sapper
        // (CTFWeaponBuilder::PrimaryAttack, tf_weapon_builder.cpp:328-341):
        // no other class holds one.
        Assert.True(command.Handle(soldier, "sap", ReadOnlySpan<string>.Empty));
        Assert.Equal(0, sappers.Placements);
    }

    [Fact]
    public void The_sap_command_refuses_a_dead_spy()
    {
        var sappers = new RecordingSappers();
        var rig = new BuildingsRig();
        (EntityHandle spy, FakeMapPlayer state) = rig.Players.Add(TFTeam.Blue, TFClass.Spy);
        state.Alive = false;
        var command = new TFSapperCommand(sappers, rig.Players, rig.Log);

        Assert.True(command.Handle(spy, "sap", ReadOnlySpan<string>.Empty));
        Assert.Equal(0, sappers.Placements);
    }
}
