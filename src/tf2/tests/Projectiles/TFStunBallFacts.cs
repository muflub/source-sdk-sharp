using SourceSharp.Abi;

using SourceSharp.Shared;
using SourceSharp.Tests;

using TF2.Server.Player;
using TF2.Server.Projectiles;
using TF2.Shared;
using TF2.Shared.Combat;
using TF2.Tests.Combat;
using TF2.Tests.Weapons;

using Xunit;

namespace TF2.Tests.Projectiles;

/// <summary>
/// The Sandman's ball (<c>CTFStunBall</c>, <c>tf_weapon_bat.cpp:600-980</c>): its birth at the ornament's lob, the struck
/// enemy's stun by the time aloft and the love tap (<c>ApplyBallImpactEffectOnVictim</c>, :709-805), and what it leaves
/// alone.
/// </summary>
public sealed class TFStunBallFacts
{
    private const float Now = 10f;

    private static WeaponAttackContext Attack(int owner) => new(default!, null!, null!, 1f, true,
        null!, new WeaponCommand(1, 5, owner));

    private sealed class Rig
    {
        public readonly ProjectileRig Base = new();
        public readonly TFMovementFixtures.Players PlayerData = new();
        public readonly RigConditions Conditions;
        public readonly FakeOwners Owners = new();
        public readonly MeterGiver Giver = new();
        public readonly TFStunStack VictimStun;
        public readonly TFStunBall Ball;

        public Rig()
        {
            Base.Engine.Returns("Clock.Now", Now);
            Base.Engine.Returns("Players.IsAlive", true);
            Conditions = new RigConditions(PlayerData);
            PlayerData.Add(ProjectileRig.Victim.EntryIndex, TFClass.Soldier);
            VictimStun = Base.AttachStun(ProjectileRig.Victim);
            Ball = new TFStunBall(Base.Engine, Base.Motion, Base.Engine, Base.Scopes, Base.HitGroups, Base.Engine, Conditions,
                                  Base.Carriers, Owners, Base.Engine, Giver, new TFWeaponWorld(extras: true).Catalog);
            Ball.BindAreas(TestServices.Areas(Base.Engine));
        }

        /// <summary>The victim a player of team 2, every other handle's team 3 (the thrower's).</summary>
        public void Enemy()
        {
            Base.Engine.ReturnsEachCall("Entities.IsPlayer",
                () => Base.Engine.Calls[^1].Args[0] is EntityHandle h && h == ProjectileRig.Victim);
            Base.Engine.ReturnsEachCall("Players.GetTeam",
                () => Base.Engine.Calls[^1].Args[0] is EntityHandle h && h == ProjectileRig.Victim ? 2 : 3);
        }

        /// <summary>Thrown at <see cref="Now"/>, it touches <paramref name="toucher"/> <paramref name="aloft"/> seconds later.</summary>
        public void HitAfter(float aloft, EntityHandle toucher, bool critical = false)
        {
            Ball.ArmedBy(TFWeaponId.BatWood, "tf_weapon_bat_wood", critical);
            Ball.FiredBy(ProjectileRig.Player, new Vector(0f, 0f, 1f));
            Base.Engine.Returns("Clock.Now", Now + aloft);
            Ball.OnTouch(toucher);
        }

        public EngineCall? Tap => Base.Engine.Last("Damage.TakeDamage");

        /// <summary>A player of <paramref name="cls"/> in slot 7 standing at <paramref name="feet"/>, the only one the server holds.</summary>
        public EntityHandle Standing(TFClass cls, Vector feet)
        {
            var who = new EntityHandle(0x0001_0000u | 7);
            Owners.Classes[7] = cls;
            Base.Engine.ReturnsEachCall("Players.GetHandle", () => Base.Engine.Calls[^1].Args[0] is 7 ? who : EntityHandle.None);
            Base.Engine.ReturnsEachCall("Entities.GetOrigin", () => Base.Engine.Calls[^1].Args[0] is EntityHandle h && h == who ? feet : Vector.Zero);
            return who;
        }
    }

    /// <summary>The bat's carried bar as the giver answers it, and every advance asked of it.</summary>
    private sealed class MeterGiver : SourceSharp.Server.IWeaponGiver
    {
        public float Meter { get; set; }
        public readonly List<(EntityHandle Player, string Weapon, float Seconds)> Advanced = [];

        public bool GiveWeapon(EntityHandle player, string className) => true;

        public int GiveAmmo(EntityHandle player, int count, string ammoName) => count;

        public bool CarriedMeterOf(EntityHandle player, int typeIndex, out float meter, out float stamp)
        {
            (meter, stamp) = (Meter, Now);
            return typeIndex >= 0;
        }

        public void AdvanceCarriedMeter(EntityHandle player, string className, float seconds) => Advanced.Add((player, className, seconds));
    }

    /// <summary>The ball spawns in stock's COLLISION_GROUP_PROJECTILE (CTFStunBall::Spawn, tf_weapon_bat.cpp:669), not the grenade base's group.</summary>
    [Fact]
    public void TheBallSpawnsInTheProjectileGroup()
    {
        var rig = new Rig();
        rig.Ball.OnSpawn();
        EngineCall? set = rig.Base.Engine.Last("EntityPhysics.SetCollisionGroup");
        Assert.True(set is not null, "the ball set no collision group");
        Assert.Equal(CollisionGroup.Projectile, set!.Value.ArgAs<CollisionGroup>(1));
    }

    /// <summary>The bat's alt-fire births the ball at the ornament's lob: ten forward parts to one up, at the physics cap's 2,000 u/s.</summary>
    [Fact]
    public void TheThrowBirthsTheStunBallAtTheLob()
    {
        var rig = new Rig();
        rig.Base.Directory.Instance = rig.Ball;
        rig.Base.Effects.Projectile(Attack(ProjectileRig.Player.EntryIndex), WeaponFixtures.ParseExtra("tf_weapon_bat_wood"),
                                    new ShotDamage(35f), 0f);

        Assert.Equal(TFStunBallDefs.EntityName, rig.Base.Engine.Last("Entities.Create")!.Value.ArgAs<string>(0));
        Vector velocity = rig.Base.Engine.Last("Entities.SetVelocity")!.Value.ArgAs<Vector>(1);
        Assert.Equal(2000f, velocity.Length, 1);
        Assert.Equal(10f, velocity.X / velocity.Z, 3);
        Assert.Equal(TFWeaponId.BatWood, rig.Ball.Weapon);
    }

    /// <summary>Half the flight to the full stun (0.4 s aloft): a 3 s slow of half, movement and the plain sound, the thrower's; the tap is 15.</summary>
    [Fact]
    public void AHalfFlightSlowsTheEnemyThreeSecondsAndTapsFifteen()
    {
        var rig = new Rig();
        rig.Enemy();
        rig.HitAfter(0.4f, ProjectileRig.Victim);

        Assert.NotNull(rig.VictimStun.ActiveStun);
        Assert.Equal(3f, rig.VictimStun.ActiveStun!.Duration, 3);
        Assert.Equal(127.5f, rig.VictimStun.ActiveStun.Amount, 1);
        Assert.Equal(TFStunFlags.Movement | TFStunFlags.Sound, rig.VictimStun.ActiveStun.Flags);
        Assert.Equal(ProjectileRig.Player, rig.VictimStun.ActiveStun.Attacker);
        Assert.Equal(15f, rig.Tap!.ArgAs<float>(2), 3);
    }

    /// <summary>The full flight (a second aloft, past 0.8): 7 s with the special sound, and the tap 22.5.</summary>
    [Fact]
    public void AFullFlightSlowsSevenSecondsAndTapsHalfAgainHarder()
    {
        var rig = new Rig();
        rig.Enemy();
        rig.HitAfter(1f, ProjectileRig.Victim);

        Assert.Equal(7f, rig.VictimStun.ActiveStun!.Duration, 3);
        Assert.Equal(TFStunFlags.Movement | TFStunFlags.SpecialSound, rig.VictimStun.ActiveStun.Flags);
        Assert.Equal(22.5f, rig.Tap!.ArgAs<float>(2), 3);
    }

    /// <summary>A tenth of the flight or less (0.05 s aloft): no stun, the tap all the same.</summary>
    [Fact]
    public void APointBlankHitTapsWithNoStun()
    {
        var rig = new Rig();
        rig.Enemy();
        rig.HitAfter(0.05f, ProjectileRig.Victim);

        Assert.Null(rig.VictimStun.ActiveStun);
        Assert.Equal(15f, rig.Tap!.ArgAs<float>(2), 3);
    }

    /// <summary>The struck enemy's eyes under water: tapped, never stunned (:768).</summary>
    [Fact]
    public void AnEnemyWithHisEyesUnderWaterIsTappedNotStunned()
    {
        var rig = new Rig();
        rig.Enemy();
        rig.Owners.Underwater = true;
        rig.HitAfter(0.4f, ProjectileRig.Victim);

        Assert.Null(rig.VictimStun.ActiveStun);
        Assert.NotNull(rig.Tap);
    }

    /// <summary>An invulnerable (ÜberCharged) enemy is neither stunned nor tapped (:725-726: "Can't stun an invul player").</summary>
    [Fact]
    public void AnInvulnerableEnemyIsNeitherStunnedNorTapped()
    {
        var rig = new Rig();
        rig.Enemy();
        rig.Conditions.Of(ProjectileRig.Victim.EntryIndex)!.Add(TFCond.Invulnerable);
        rig.HitAfter(0.4f, ProjectileRig.Victim);

        Assert.Null(rig.VictimStun.ActiveStun);
        Assert.Null(rig.Tap);
        // Stock returns before the ball is touched (:725-726): it flies on, live.
        Assert.False(rig.Ball.Touched);
    }

    /// <summary>A teammate in the way is flown past (:883): no stun, no tap, the ball still in flight.</summary>
    [Fact]
    public void ATeammateIsFlownPast()
    {
        var rig = new Rig();
        rig.Base.Engine.ReturnsEachCall("Entities.IsPlayer", () => true);
        rig.Base.Engine.ReturnsEachCall("Players.GetTeam", () => 3);
        rig.HitAfter(0.4f, ProjectileRig.Victim);

        Assert.Null(rig.VictimStun.ActiveStun);
        Assert.Null(rig.Tap);
        Assert.False(rig.Ball.Touched);
    }

    /// <summary>The world struck: no harm, and the ball rests there (a touched ball), not removed at the touch.</summary>
    [Fact]
    public void TheWorldStruckLeavesTheBallAtRest()
    {
        var rig = new Rig();
        rig.Enemy();
        rig.HitAfter(0.4f, EntityHandle.None);

        Assert.Null(rig.Tap);
        Assert.True(rig.Ball.Touched);
        Assert.Null(rig.Base.Engine.Last("Entities.Remove"));
    }

    /// <summary>The struck ball is drawn where it rests (stock removes it later; it never hides it).</summary>
    [Fact]
    public void TheRestingBallIsDrawn()
    {
        var rig = new Rig();
        rig.Enemy();
        rig.HitAfter(0.4f, EntityHandle.None);

        Assert.True(rig.Base.Engine.Last("EntityRender.SetVisible")!.Value.ArgAs<bool>(1));
    }

    /// <summary>The ball's launch is stock's flight: 3,000 into a body the physics holds to 2,000 u/s (performance.h:14).</summary>
    [Fact]
    public void TheBallFliesAtThePhysicsCap()
    {
        var rig = new Rig();
        rig.Base.Directory.Instance = rig.Ball;
        rig.Base.Effects.Projectile(Attack(ProjectileRig.Player.EntryIndex), WeaponFixtures.ParseExtra("tf_weapon_bat_wood"),
                                    new ShotDamage(35f), 0f);

        Assert.Equal(2000f, rig.Base.Engine.Last("Entities.SetVelocity")!.Value.ArgAs<Vector>(1).Length, 1);
    }

    /// <summary>A Scout standing on the resting ball with his Sandman's bar at 0.3 takes it back: a whole ball (10 s) on the bar, the ball gone.</summary>
    [Fact]
    public void AScoutPicksUpTheRestingBall()
    {
        var rig = new Rig();
        rig.Enemy();
        rig.HitAfter(0.4f, EntityHandle.None);
        rig.Giver.Meter = 0.3f;
        EntityHandle scout = rig.Standing(TFClass.Scout, Vector.Zero + new Vector(10f, 0f, -20f));
        rig.Ball.OnThink(TFStunBall.PickupContext);

        Assert.Equal((scout, TFStunBallDefs.BatName, 10f), Assert.Single(rig.Giver.Advanced));
        Assert.Equal(rig.Ball.Handle, rig.Base.Engine.Last("Entities.Remove")!.Value.ArgAs<EntityHandle>(0));
    }

    /// <summary>A full bar takes no ball, and the ball lies on (stock: ammo at its maximum, :850-851).</summary>
    [Fact]
    public void AFullBarTakesNoBall()
    {
        var rig = new Rig();
        rig.Enemy();
        rig.HitAfter(0.4f, EntityHandle.None);
        rig.Giver.Meter = 1f;
        rig.Standing(TFClass.Scout, Vector.Zero);
        rig.Ball.OnThink(TFStunBall.PickupContext);

        Assert.Empty(rig.Giver.Advanced);
        Assert.Null(rig.Base.Engine.Last("Entities.Remove"));
    }

    /// <summary>Only a Scout picks it up (:851): a Soldier on the ball takes nothing.</summary>
    [Fact]
    public void ASoldierTakesNoBall()
    {
        var rig = new Rig();
        rig.Enemy();
        rig.HitAfter(0.4f, EntityHandle.None);
        rig.Giver.Meter = 0.3f;
        rig.Standing(TFClass.Soldier, Vector.Zero);
        rig.Ball.OnThink(TFStunBall.PickupContext);

        Assert.Empty(rig.Giver.Advanced);
    }

    /// <summary>A Scout beside the ball, out of its touch (60 u off), takes nothing.</summary>
    [Fact]
    public void AScoutBesideTheBallTakesNothing()
    {
        var rig = new Rig();
        rig.Enemy();
        rig.HitAfter(0.4f, EntityHandle.None);
        rig.Giver.Meter = 0.3f;
        rig.Standing(TFClass.Scout, Vector.Zero + new Vector(60f, 0f, 0f));
        rig.Ball.OnThink(TFStunBall.PickupContext);

        Assert.Empty(rig.Giver.Advanced);
    }

    /// <summary>A ball still in flight (never touched) is no pickup (:849: only a touched ball).</summary>
    [Fact]
    public void ABallInFlightIsNoPickup()
    {
        var rig = new Rig();
        rig.Ball.ArmedBy(TFWeaponId.BatWood, "tf_weapon_bat_wood", false);
        rig.Ball.FiredBy(ProjectileRig.Player, new Vector(0f, 0f, 1f));
        rig.Giver.Meter = 0.3f;
        rig.Standing(TFClass.Scout, Vector.Zero);
        rig.Ball.OnThink(TFStunBall.PickupContext);

        Assert.Empty(rig.Giver.Advanced);
    }

    /// <summary>The ball's room (CanCreateBall's trace, :434-449): the box asked from 50 over the feet to 32 along the aim, brushes only.</summary>
    [Fact]
    public void TheRoomIsTracedFromFiftyUpToThirtyTwoOut()
    {
        var rig = new Rig();
        rig.Base.Engine.Returns("WorldQuery.TraceHull", new HullResult(false, false, EntityHandle.None));
        Assert.True(rig.Base.Effects.BallRoom(Attack(ProjectileRig.Player.EntryIndex)));
        EngineCall trace = rig.Base.Engine.Last("WorldQuery.TraceHull")!.Value;
        Assert.Equal((new Vector(0f, 0f, 50f), new Vector(32f, 0f, 50f), new Vector(8f, 8f, 8f), TraceMask.Brushes),
                     (trace.ArgAs<Vector>(0), trace.ArgAs<Vector>(1), trace.ArgAs<Vector>(3), trace.ArgAs<TraceMask>(4)));
    }

    /// <summary>The box struck the world (the entity at index 0) or started in solid: no room.</summary>
    [Fact]
    public void AWallLeavesNoRoom()
    {
        var rig = new Rig();
        rig.Base.Engine.Returns("WorldQuery.TraceHull", new HullResult(true, false, new EntityHandle(0u)));
        bool wall = rig.Base.Effects.BallRoom(Attack(ProjectileRig.Player.EntryIndex));
        rig.Base.Engine.Returns("WorldQuery.TraceHull", new HullResult(false, true, EntityHandle.None));
        bool inside = rig.Base.Effects.BallRoom(Attack(ProjectileRig.Player.EntryIndex));
        Assert.Equal((false, false), (wall, inside));
    }

    /// <summary>A door in the box leaves no room ("Don't let the player bat through doors"); another brush entity (a func_brush) does.</summary>
    [Fact]
    public void ADoorLeavesNoRoomAnotherBrushDoes()
    {
        var door = new EntityHandle(0x0002_0000u | 40);
        bool Room(string className)
        {
            var rig = new Rig();
            rig.Base.Engine.Returns("WorldQuery.TraceHull", new HullResult(true, false, door));
            rig.Base.Engine.Returns("Entities.GetClassName", className);
            return rig.Base.Effects.BallRoom(Attack(ProjectileRig.Player.EntryIndex));
        }

        Assert.Equal((false, false, true), (Room("func_door"), Room("func_door_rotating"), Room("func_brush")));
    }
}
