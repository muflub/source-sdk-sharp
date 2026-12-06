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
                                  Base.Carriers, Owners, Base.Engine);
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
    }

    /// <summary>The bat's alt-fire births the ball at the ornament's lob: 32 along the sight, 3,000 u/s, ten forward parts to one up.</summary>
    [Fact]
    public void TheThrowBirthsTheStunBallAtTheLob()
    {
        var rig = new Rig();
        rig.Base.Directory.Instance = rig.Ball;
        rig.Base.Effects.Projectile(Attack(ProjectileRig.Player.EntryIndex), WeaponFixtures.ParseExtra("tf_weapon_bat_wood"),
                                    new ShotDamage(35f), 0f);

        Assert.Equal(TFStunBallDefs.EntityName, rig.Base.Engine.Last("Entities.Create")!.Value.ArgAs<string>(0));
        Vector velocity = rig.Base.Engine.Last("Entities.SetVelocity")!.Value.ArgAs<Vector>(1);
        Assert.Equal(3000f, velocity.Length, 1);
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
}
