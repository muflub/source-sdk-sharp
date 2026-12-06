using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using SourceSharp.Tests;

using TF2.Server.Player;
using TF2.Server.Projectiles;
using TF2.Shared;
using TF2.Shared.Combat;
using TF2.Shared.Econ;

using TF2.Tests.Buildings;
using Xunit;

namespace TF2.Tests.Projectiles;

/// <summary>
/// Each projectile's hit carries the weapon's own bits
/// (<see cref="TFWeaponDamageTypes"/>): the rocket's blast falls off by half,
/// the demoman's two launchers' is a half-falloff blast, the syringe gun's a
/// near-ramped bullet that pushes nobody.
/// </summary>
public sealed class TFProjectileEntityFacts
{
    /// <summary>A victim 60 units out, in the open, scored at the trace's end.</summary>
    private static ProjectileRig VictimAtSixty()
    {
        var rig = new ProjectileRig();
        rig.Engine.FillsSphere(ProjectileRig.Victim);
        rig.Engine.Returns("Entities.GetWorldSpaceCenter", new Vector(60f, 0f, 0f));
        rig.Engine.Returns("Entities.GetOrigin", default(Vector)); // the blast goes off here
        rig.Engine.Returns("WorldQuery.TraceLine",
                           new TraceResult(true, 1f, new Vector(60f, 0f, 0f), default, EntityHandle.None));
        return rig;
    }

    /// <summary>The same, 100 units out.</summary>
    private static ProjectileRig VictimAtHundred()
    {
        var rig = new ProjectileRig();
        rig.Engine.FillsSphere(ProjectileRig.Victim);
        rig.Engine.Returns("Entities.GetWorldSpaceCenter", new Vector(100f, 0f, 0f));
        rig.Engine.Returns("Entities.GetOrigin", default(Vector));
        rig.Engine.Returns("WorldQuery.TraceLine",
                           new TraceResult(true, 1f, new Vector(100f, 0f, 0f), default, EntityHandle.None));
        return rig;
    }

    /// <param name="member">the channel: the blast asks answered, a
    /// direct-on-touch hit (the syringe) takes the void one.</param>
    private static float SeenDamage(ProjectileRig rig,
                                    string member = "Damage.TakeDamageAnswered")
        => EngineCallFacts.ArgAs<float>(rig.Engine.Last(member), 2);

    /// <summary>The damage the blast dealt <paramref name="victim"/>, by handle.</summary>
    private static float DamageTo(ProjectileRig rig, EntityHandle victim)
        => EngineCallFacts.ArgAs<float>(rig.Engine.Calls.Last(
            c => c.Member == "Damage.TakeDamageAnswered" && victim.Equals(c.Args[0])), 2);

    /// <summary>
    /// The bits the blast dealt <paramref name="victim"/> with, by handle: the
    /// rig's shooter stands in the blast too, and stock's own pass
    /// (<c>RadiusDamage</c>'s second sweep, tf_gamerules.cpp:5661-5714) hits
    /// him after the victim.
    /// </summary>
    private static DamageType BitsTo(ProjectileRig rig, EntityHandle victim)
        => EngineCallFacts.ArgAs<DamageType>(rig.Engine.Calls.Last(
            c => c.Member == "Damage.TakeDamageAnswered" && victim.Equals(c.Args[0])), 3);

    /// <summary>A second player, exactly 100 from the blast along x.</summary>
    private static readonly EntityHandle SecondVictim = new(0x0001_0000u | 6);

    /// <summary>
    /// Per-handle positions on the blast's own height (source z is the
    /// origin's +1); anything unplaced — the attacker's own pass — sits at
    /// the source itself.
    /// </summary>
    private static void Place(ProjectileRig rig, EntityHandle a, Vector aAt, EntityHandle b, Vector bAt)
    {
        rig.Engine.ReturnsEachCall("Entities.GetWorldSpaceCenter", () =>
            rig.Engine.Calls[^1].Args[0] is not EntityHandle h ? new Vector(0f, 0f, 1f)
            : h == a ? aAt : h == b ? bAt : new Vector(0f, 0f, 1f));
        rig.Engine.ReturnsEachCall("Entities.GetOrigin", () =>
            rig.Engine.Calls[^1].Args[0] is not EntityHandle h ? new Vector(0f, 0f, 1f)
            : h == a ? aAt : h == b ? bAt : new Vector(0f, 0f, 1f));
    }

    private static DamageType SeenBits(ProjectileRig rig,
                                        string member = "Damage.TakeDamageAnswered")
        => EngineCallFacts.ArgAs<DamageType>(rig.Engine.Last(member), 3);

    // ==== The direct hit's stun (CheckForStunOnImpact,
    // tf_weaponbase_rocket.cpp:530-559): the touched enemy eats the owner's
    // rocket_specialist level of stun.

    /// <summary>
    /// A launched specialist rocket whose touch's enemy is the victim: the
    /// victim a player on the other team, everyone else the rocket's blue.
    /// </summary>
    private static TFRocket StunRig(ProjectileRig rig, int level)
    {
        rig.Engine.ReturnsEachCall("Entities.IsPlayer", () =>
            rig.Engine.Calls[^1].Args[0] is EntityHandle h && h == ProjectileRig.Victim);
        rig.Engine.ReturnsEachCall("Players.GetTeam", () =>
            rig.Engine.Calls[^1].Args[0] is EntityHandle h && h == ProjectileRig.Victim
                ? (int)TFTeam.Red : (int)TFTeam.Blue);
        // The shockwave's table entry, as the precache swept it.
        rig.Engine.Returns("Precache.ParticleSystemIndex", 7);
        rig.Engine.Returns("Entities.GetOrigin", StunAt);
        rig.Owners.Item = rig.AttributeItem("rocket_specialist", AttributeDescriptionFormat.Additive, level);

        var rocket = rig.Rocket();
        rocket.OnSpawn();
        rocket.ArmedBy(90f, TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher",
                       critical: false, ownerIndex: 3);
        rocket.FiredBy(ProjectileRig.Player, new Vector(1100f, 0f, 0f));
        return rocket;
    }

    /// <summary>Where the stun rig's rocket stands, for the effect's origin.</summary>
    private static readonly Vector StunAt = new(448f, 1368f, 320f);

    [Fact]
    public void The_stun_on_impact_shockwaves_at_the_rocket()
    {
        // CheckForStunOnImpact's last act (tf_weaponbase_rocket.cpp:556-558):
        // a CPVSFilter at GetAbsOrigin and the mvm_soldier_shockwave
        // ParticleEffect there, world-position form — no entity rides the
        // record, Start repeats the origin, the angles stand at zero.
        var rig = new ProjectileRig();
        rig.AttachStun(ProjectileRig.Victim);
        var rocket = StunRig(rig, level: 2);

        rocket.OnTouch(ProjectileRig.Victim);

        var sent = Assert.Single(rig.Temps.Effects);
        Assert.Equal("ParticleEffect", sent.Name);
        Assert.Equal(0f, sent.Delay);
        Assert.Equal(TeFilterKind.Pvs, sent.Filter.Kind);
        Assert.Equal(StunAt, sent.Filter.Origin);
        Assert.Equal(StunAt, sent.Data.Origin);
        Assert.Equal(StunAt, sent.Data.Start);
        Assert.Equal(default(Vector), sent.Data.Angles);
        Assert.Equal(7, sent.Data.HitBox);
        Assert.Equal(1f, sent.Data.Scale);
    }

    [Fact]
    public void The_direct_hit_stuns_the_enemy_for_the_levels_time()
    {
        var rig = new ProjectileRig();
        TFStunStack stuns = rig.AttachStun(ProjectileRig.Victim);
        var rocket = StunRig(rig, level: 2);

        rocket.OnTouch(ProjectileRig.Victim);

        // RemapValClamped(2, 1, 4, 0.5, 0.75) = 0.583333 s, full strength,
        // movement only and no effects, dealt by the owner
        // (tf_weaponbase_rocket.cpp:544-548).
        Assert.NotNull(stuns.ActiveStun);
        Assert.Equal(0.5833f, stuns.ActiveStun!.Duration, 4);
        Assert.Equal(255f, stuns.ActiveStun.Amount, 2);
        Assert.Equal(TFStunFlags.Movement | TFStunFlags.NoEffects, stuns.ActiveStun.Flags);
        Assert.Equal(ProjectileRig.Player, stuns.ActiveStun.Attacker);

        // The feet stop first (SetAbsVelocity(vec3_origin), :547).
        var stopped = rig.Engine.Last("Entities.SetVelocity");
        Assert.NotNull(stopped);
        Assert.Equal(ProjectileRig.Victim, stopped!.ArgAs<EntityHandle>(0));
        Assert.Equal(default(Vector), stopped.ArgAs<Vector>(1));
    }

    [Fact]
    public void The_level_four_stun_lasts_three_quarters_of_a_second()
    {
        var rig = new ProjectileRig();
        TFStunStack stuns = rig.AttachStun(ProjectileRig.Victim);
        var rocket = StunRig(rig, level: 4);

        rocket.OnTouch(ProjectileRig.Victim);

        Assert.Equal(0.75f, stuns.ActiveStun!.Duration, 4);
    }

    [Fact]
    public void The_splash_hit_stuns_nobody()
    {
        var rig = new ProjectileRig();
        TFStunStack stuns = rig.AttachStun(ProjectileRig.Victim);
        var rocket = StunRig(rig, level: 2);

        rocket.OnTouch(EntityHandle.None); // the wall

        Assert.Null(stuns.ActiveStun);
        Assert.Empty(rig.Temps.Effects); // no stun, no shockwave
    }

    [Fact]
    public void The_rocket_without_the_specialist_stuns_nobody()
    {
        var rig = new ProjectileRig();
        TFStunStack stuns = rig.AttachStun(ProjectileRig.Victim);
        var rocket = StunRig(rig, level: 0);

        rocket.OnTouch(ProjectileRig.Victim);

        Assert.Null(stuns.ActiveStun);
        Assert.Empty(rig.Temps.Effects); // no stun, no shockwave
    }

    [Fact]
    public void The_rockets_touch_explodes_once_at_the_launchers_bits()
    {
        var rig = VictimAtSixty();
        var rocket = rig.Rocket();
        rocket.OnSpawn();
        rocket.ArmedBy(90f, TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher",
                       critical: false, ownerIndex: 0);
        rocket.FiredBy(ProjectileRig.Player, new Vector(1100f, 0f, 0f));

        rocket.OnTouch(EntityHandle.None); // the wall

        Assert.Equal(71.5f, DamageTo(rig, ProjectileRig.Victim), 1f);
        Assert.Equal(TFWeaponDamageTypes.Of(TFWeaponId.Rocketlauncher), BitsTo(rig, ProjectileRig.Victim));
        // The touch removes it once; the explosion does not remove it again.
        Assert.Equal(1, rig.Engine.CountOf("Entities.Remove"));
    }

    [Fact]
    public void The_pipes_fuse_explodes_at_the_demomans_grenade_bits()
    {
        var rig = VictimAtSixty();
        var pipe = rig.Pipebomb();
        pipe.OnSpawn();
        pipe.ThrownBy(ProjectileRig.Player, new Vector(1200f, 0f, 0f), 90f, 146f,
                      TFWeaponId.Grenadelauncher, "tf_weapon_grenadelauncher", critical: false);

        rig.Engine.Returns("Clock.Now", pipe.DetonateAt + 0.05f); // past the fuse
        pipe.OnThink(); // the fuse

        // 60% of 90 at the fuse, half kept at the edge: 54 - 27 * 60/146.
        Assert.Equal(42.9f, DamageTo(rig, ProjectileRig.Victim), 1f);
        // GetWeaponID answers TF_WEAPON_GRENADE_DEMOMAN for a regular pipe
        // (tf_weapon_grenade_pipebomb.cpp:142), whose
        // g_aWeaponDamageTypes row is a half-falloff blast with no
        // DMG_USEDISTANCEMOD (tf_shareddefs.cpp:770).
        Assert.Equal(TFWeaponDamageTypes.Of(TFWeaponId.GrenadeDemoman), BitsTo(rig, ProjectileRig.Victim));
    }

    // ==== The touch's enemy test (PipebombTouch, tf_weapon_grenade_pipebomb.cpp:759):
    // an enemy the game will not damage (m_takedamage == DAMAGE_NO) is passed by.

    /// <summary>
    /// The toucher answers red and everyone else blue: an enemy touch whose
    /// own team the thrower's blue, read per call so the throw-side team
    /// write still sees the thrower.
    /// </summary>
    private static void EnemyTouch(ProjectileRig rig)
    {
        rig.Engine.ReturnsEachCall("Players.GetTeam", () =>
            rig.Engine.Calls[^1].Args[0] is EntityHandle h && h == ProjectileRig.Victim
                ? (int)TFTeam.Red : (int)TFTeam.Blue);
    }

    /// <summary>A thrown pipe, frozen at the enemy's feet: 90 over 146.</summary>
    private static TFPipebomb ThrownPipe(ProjectileRig rig)
    {
        var pipe = rig.Pipebomb();
        pipe.OnSpawn();
        pipe.ThrownBy(ProjectileRig.Player, new Vector(1200f, 0f, 0f), 90f, 146f,
                      TFWeaponId.Grenadelauncher, "tf_weapon_grenadelauncher", critical: false);
        return pipe;
    }

    /// <summary>A managed toucher answering for the enemy, damage-taking as the fact says.</summary>
    private sealed class TouchTarget(bool takesDamage) : ScriptedEntity
    {
        public override bool TakesDamage => takesDamage;
    }

    [Fact]
    public void The_pipes_touch_explodes_on_an_enemy_player()
    {
        // A player's m_takedamage is always damage-taking, so the player arm
        // needs no managed half to ask (:759 passes on IsPlayer alone).
        var rig = VictimAtSixty();
        EnemyTouch(rig);
        rig.Engine.Returns("Entities.IsPlayer", true);
        var pipe = ThrownPipe(rig);

        pipe.OnTouch(ProjectileRig.Victim);

        Assert.Equal(1, rig.Engine.CountOf("Entities.Remove"));
    }

    /// <summary>
    /// PipebombTouch blows up only on an enemy we can damage (tf_weapon_grenade_pipebomb.cpp:757-821): a teammate's
    /// box touch, which the trigger now delivers, leaves the pipe flying.
    /// </summary>
    [Fact]
    public void The_pipes_touch_passes_a_teammate()
    {
        var rig = VictimAtSixty();
        GrenadeContacts.ServerTeams(rig.Engine, (ProjectileRig.Player, TFTeam.Red), (ProjectileRig.Victim, TFTeam.Red));
        var pipe = ThrownPipe(rig);

        pipe.OnTouch(ProjectileRig.Victim);

        Assert.Equal(0, rig.Engine.CountOf("Entities.Remove"));
        Assert.False(rig.Engine.Called("Damage.TakeDamageAnswered"));
    }

    [Fact]
    public void The_pipes_touch_explodes_on_an_enemy_building()
    {
        var rig = new ProjectileRig();
        GrenadeContacts.ServerTeams(rig.Engine, (ProjectileRig.Player, TFTeam.Blue));
        var building = GrenadeContacts.PlacedBuilding(TFTeam.Red);
        rig.Directory.Holds(building.Handle, building);
        var pipe = ThrownPipe(rig);

        pipe.OnTouch(building.Handle);

        Assert.Equal(1, rig.Engine.CountOf("Entities.Remove"));
    }

    /// <summary>A prop that takes damage has no team (the server's GetTeam answers -1): its touch is no enemy's.</summary>
    [Fact]
    public void The_pipes_touch_passes_a_hurtable_prop()
    {
        var rig = new ProjectileRig();
        GrenadeContacts.ServerTeams(rig.Engine, (ProjectileRig.Player, TFTeam.Blue));
        rig.Directory.Instance = new TouchTarget(true);
        var pipe = ThrownPipe(rig);

        pipe.OnTouch(ProjectileRig.Victim);

        Assert.Equal(0, rig.Engine.CountOf("Entities.Remove"));
    }

    [Fact]
    public void The_pipes_touch_passes_an_enemy_that_takes_no_damage()
    {
        // The team alone is not the stock test: an enemy with no managed half
        // to answer for its m_takedamage is not "an enemy we can damage".
        var rig = new ProjectileRig();
        EnemyTouch(rig);
        var pipe = ThrownPipe(rig);

        pipe.OnTouch(ProjectileRig.Victim);

        Assert.Equal(0, rig.Engine.CountOf("Entities.Remove"));
    }

    [Fact]
    public void The_pipes_touch_passes_an_enemy_prop_that_takes_none()
    {
        var rig = new ProjectileRig();
        EnemyTouch(rig);
        rig.Directory.Instance = new TouchTarget(false);
        var pipe = ThrownPipe(rig);

        pipe.OnTouch(ProjectileRig.Victim);

        Assert.Equal(0, rig.Engine.CountOf("Entities.Remove"));
    }

    /// <summary><c>SURF_SKY</c> (<c>bspflags.h:82</c>), as Bolt and the core rocket name it.</summary>
    private const int SurfSky = 0x0004;

    [Fact]
    public void The_pipe_disappears_into_the_skybox()
    {
        // PipebombTouch :730-742: a trace along the velocity — from 32 behind
        // to 32 ahead, MASK_SOLID, the pipe ignored — and if it lands on the
        // skybox the pipe is gone: removed, not exploded.
        var rig = VictimAtSixty();
        EnemyTouch(rig);
        rig.Engine.Returns("Entities.IsPlayer", true);
        rig.Engine.Returns("Entities.GetVelocity", new Vector(1200f, 0f, 0f));
        rig.Engine.Returns("WorldQuery.TraceLineSurface",
                           new SurfaceTraceResult(true, 0.5f, new Vector(0f, 0f, 320f),
                                                  new Vector(0f, 0f, 1f), EntityHandle.None, 0, SurfSky));
        var pipe = ThrownPipe(rig);

        pipe.OnTouch(ProjectileRig.Victim);

        Assert.Equal(1, rig.Engine.CountOf("Entities.Remove"));
        Assert.Equal(0, rig.Engine.CountOf("Damage.TakeDamageAnswered"));
    }

    [Fact]
    public void The_pipes_first_world_contact_scales_its_fuse_damage()
    {
        // VPhysicsCollision :883-885: the first world contact runs
        // SetDamage(GetDamageScaleOnWorldContact() * GetDamage()) — the
        // launcher item's grenade_damage_reduction_on_world_contact hook
        // (:1378-1386) — and the fuse goes off at that damage. The m_bTouched
        // gate makes the scaling happen once, not once per bounce.
        var rig = VictimAtSixty();
        rig.Owners.Item = rig.AttributeItem("grenade_damage_reduction_on_world_contact",
                                            AttributeDescriptionFormat.Percentage, 0.75f);
        var pipe = ThrownPipe(rig);

        pipe.OnTouch(EntityHandle.None);
        pipe.OnTouch(EntityHandle.None);
        rig.Engine.Returns("Clock.Now", pipe.DetonateAt + 0.05f); // past the fuse
        pipe.OnThink(); // the fuse, at the scaled damage

        // 90 * 0.6 (the throw's timer reduction, :476) * 0.75 — a second
        // contact must not take the 0.75 again — half kept at the victim's
        // 60 over 146: 40.5 - 20.25 * 60/146.
        Assert.Equal(32.2f, DamageTo(rig, ProjectileRig.Victim), 1f);
    }

    [Fact]
    public void The_pipes_touch_passes_an_enemy_after_the_world_was_touched()
    {
        // :753-754: once a surface has been touched the pipe is no longer an
        // on-contact bomb — a player walking into a landed pipe does not set
        // it off; it waits for its fuse.
        var rig = VictimAtSixty();
        EnemyTouch(rig);
        rig.Engine.Returns("Entities.IsPlayer", true);
        var pipe = ThrownPipe(rig);

        pipe.OnTouch(EntityHandle.None);    // the first world contact
        pipe.OnTouch(ProjectileRig.Victim); // then an enemy walks into it

        Assert.Equal(0, rig.Engine.CountOf("Damage.TakeDamageAnswered"));
        Assert.Equal(0, rig.Engine.CountOf("Entities.Remove"));
    }

    [Fact]
    public void The_lochs_shattering_pipe_fizzles_on_its_first_contact()
    {
        // VPhysicsCollision's shatter arm (tf_weapon_grenade_pipebomb.cpp:859-864):
        // the stamped pipe's first collision is Fizzle then Detonate, whose
        // m_bFizzle arm (:606-617) sparks and Destroys — no blast, no fuse.
        // The plain launcher's pipe takes the contact and waits for its fuse.
        var rig = VictimAtSixty();
        rig.Owners.Item = rig.AttributeItem("set_detonate_mode", AttributeDescriptionFormat.Additive, 2);
        var loch = ThrownPipe(rig);
        Assert.True(loch.WallShatter);

        loch.OnTouch(EntityHandle.None);

        Assert.Equal(1, rig.Engine.CountOf("Entities.Remove"));
        Assert.Equal(0, rig.Engine.CountOf("Damage.TakeDamageAnswered"));

        var plain = VictimAtSixty();
        var pipe = ThrownPipe(plain);
        Assert.False(pipe.WallShatter);

        pipe.OnTouch(EntityHandle.None);

        Assert.Equal(0, plain.Engine.CountOf("Entities.Remove"));
    }

    [Fact]
    public void The_launchers_explosion_radius_scales_the_pipes_blast()
    {
        // The pipe's GetDamageRadius is the base one
        // (tf_weaponbase_grenadeproj.cpp:137-142): the thrown radius under the
        // launcher's mult_explosion_radius — the Loch-n-Load's 0.75 of 90 is
        // 109.5, so the fuse's 54 at 60 out keeps 54 - 27 * 60/109.5.
        var rig = VictimAtSixty();
        rig.Owners.Item = rig.AttributeItem("mult_explosion_radius",
                                            AttributeDescriptionFormat.Percentage, 0.75f);
        var pipe = ThrownPipe(rig);

        rig.Engine.Returns("Clock.Now", pipe.DetonateAt + 0.05f); // past the fuse
        pipe.OnThink(); // the fuse

        Assert.Equal(39.2f, DamageTo(rig, ProjectileRig.Victim), 1f);
    }

    [Fact]
    public void The_iron_bombers_fuse_is_the_shorter_one()
    {
        // Spawn's fuse booking (tf_weapon_grenade_pipebomb.cpp:521) through
        // SetDetonateTimerLength (tf_weaponbase_grenadeproj.cpp:481-490): the
        // 2 s fuse under the launcher's fuse_mult — the Iron Bomber's 0.7 —
        // books the think at 1.4.
        var rig = new ProjectileRig();
        rig.Owners.Item = rig.AttributeItem("fuse_mult", AttributeDescriptionFormat.Percentage, 0.7f);
        var pipe = rig.Pipebomb();
        var thinks = new ThinkScheduler();
        pipe.BindThinks(thinks);

        pipe.ThrownBy(ProjectileRig.Player, new Vector(1200f, 0f, 0f), 90f, 146f,
                      TFWeaponId.Grenadelauncher, "tf_weapon_grenadelauncher", critical: false);

        Assert.Equal(1.4f, pipe.DetonateAt - rig.Engine.Answer<float>("Clock.Now"), 4);
        // DetonateThink looks at it every 0.2 s from the spawn (tf_weaponbase_grenadeproj.cpp:294).
        Assert.Equal(TFProjectileDefs.FuseCheckSeconds, Assert.Single(thinks.Bookings()).Time, 4);
    }

    [Fact]
    public void The_iron_bombers_pipe_sinks_its_first_bounce()
    {
        // VPhysicsCollision's no-bounce arm (tf_weapon_grenade_pipebomb.cpp:887-899):
        // grenade_no_bounce on the launcher — the Iron Bomber's — takes the
        // first world contact's bounce to a tenth, the fuse damage scale
        // beside it untouched.
        var rig = VictimAtSixty();
        rig.Owners.Item = rig.AttributeItem("grenade_no_bounce", AttributeDescriptionFormat.Additive, 1);
        var pipe = ThrownPipe(rig);
        rig.Engine.Returns("Entities.GetVelocity", new Vector(600f, 0f, 200f));
        rig.Engine.Returns("WorldQuery.TraceLineSurface",
                           new SurfaceTraceResult(true, 1f, new Vector(600f, 0f, 200f),
                                                  new Vector(0f, 0f, 1f), EntityHandle.None, 0, 0));

        pipe.OnTouch(EntityHandle.None);

        var slowed = rig.Engine.Last("Entities.SetVelocity");
        Assert.NotNull(slowed);
        Assert.Equal(60f, slowed!.ArgAs<Vector>(1).X, 1);
    }

    // ==== The Loose Cannon's ball (PipebombTouch's TF_GL_MODE_CANNONBALL arm,
    // tf_weapon_grenade_pipebomb.cpp:772-817) ====

    /// <summary>The thrown ball: cannonball mode, the cannon's name.</summary>
    private static TFPipebomb ThrownCannonball(ProjectileRig rig)
    {
        var ball = rig.Pipebomb();
        ball.OnSpawn();
        ball.ThrownBy(ProjectileRig.Player, new Vector(1200f, 0f, 0f), 90f, 146f,
                      TFWeaponId.Cannon, "tf_weapon_cannonball", critical: false,
                      TFProjectileDefs.GrenadeModeCannonball);
        return ball;
    }

    [Fact]
    public void The_cannonball_is_the_reshelled_pipe()
    {
        // Spawn's CANNONBALL arm (tf_weapon_grenade_pipebomb.cpp:513-516):
        // the pipe entity carries w_cannonball and the mode stamp the touch
        // and the blast bits read.
        var rig = new ProjectileRig();
        var ball = ThrownCannonball(rig);

        Assert.Equal(TFProjectileDefs.GrenadeModeCannonball, ball.PipebombMode);
        var shell = rig.Engine.Last("EntityRender.SetModel");
        Assert.NotNull(shell);
        Assert.Equal(TFProjectileDefs.CannonballModel, shell!.ArgAs<string>(1));
    }

    [Fact]
    public void The_cannonballs_touch_pushes_the_enemy_and_flies_on()
    {
        // The impact (:776-817): the wound at the distance's remap — the
        // centres 300 apart, the near end's 50 — on the cannon's row, the
        // ground stun and the shove 400 out and 350 up; no blast, the ball
        // flies on (:816), and the second touch on the same body is neither
        // (:779's already-through).
        var rig = new ProjectileRig();
        EnemyTouch(rig);
        rig.Engine.Returns("Entities.IsPlayer", true);
        rig.Engine.ReturnsEachCall("Entities.GetOrigin", () =>
            rig.Engine.Calls[^1].Args[0] is EntityHandle h && h == ProjectileRig.Victim
                ? new Vector(300f, 0f, 0f) : default(Vector));
        rig.Engine.ReturnsEachCall("Entities.GetWorldSpaceCenter", () =>
            rig.Engine.Calls[^1].Args[0] is EntityHandle h && h == ProjectileRig.Victim
                ? new Vector(300f, 0f, 0f) : default(Vector));
        rig.Engine.Returns("Entities.GetBounds",
                           (new Vector(-24f, -24f, 0f), new Vector(24f, 24f, 82f)));
        TFStunStack stuns = rig.AttachStun(ProjectileRig.Victim);
        var ball = ThrownCannonball(rig);

        ball.OnTouch(ProjectileRig.Victim);

        Assert.Equal(50f, SeenDamage(rig, "Damage.TakeDamage"), 1);
        Assert.Equal(TFWeaponDamageTypes.Of(TFWeaponId.Cannon), SeenBits(rig, "Damage.TakeDamage"));
        Assert.NotNull(stuns.ActiveStun);
        Assert.Equal(0.5f, stuns.ActiveStun!.Duration, 3);
        var push = rig.Engine.Last("Entities.ApplyVelocityImpulse");
        Assert.NotNull(push);
        Assert.Equal(new Vector(400f, 0f, 350f), push!.ArgAs<Vector>(1));
        Assert.Equal(0, rig.Engine.CountOf("Entities.Remove"));

        ball.OnTouch(ProjectileRig.Victim);

        Assert.Equal(1, rig.Engine.CountOf("Damage.TakeDamage"));
    }

    [Fact]
    public void The_push_opens_the_donks_window_on_the_shoved_victim()
    {
        // AddDonkVictim (:808-814): the push enters the victim on the
        // thrower's list for tf_double_donk_window — and the second touch, the
        // already-through arm, adds nothing new to it.
        var rig = new ProjectileRig();
        EnemyTouch(rig);
        rig.Engine.Returns("Entities.IsPlayer", true);
        rig.Engine.ReturnsEachCall("Entities.GetOrigin", () =>
            rig.Engine.Calls[^1].Args[0] is EntityHandle h && h == ProjectileRig.Victim
                ? new Vector(300f, 0f, 0f) : default(Vector));
        rig.Engine.ReturnsEachCall("Entities.GetWorldSpaceCenter", () =>
            rig.Engine.Calls[^1].Args[0] is EntityHandle h && h == ProjectileRig.Victim
                ? new Vector(300f, 0f, 0f) : default(Vector));
        rig.Engine.Returns("Entities.GetBounds",
                           (new Vector(-24f, -24f, 0f), new Vector(24f, 24f, 82f)));
        rig.AttachStun(ProjectileRig.Victim);
        rig.Engine.Returns("Clock.Now", 10f);
        var donks = new TFDonkVictims(rig.Carriers, rig.Engine, DeclaredConVars.Fresh<TFDoubleDonkWindowConVar>());
        donks.Attach(ProjectileRig.Player);
        var ball = ThrownCannonball(rig);

        ball.OnTouch(ProjectileRig.Victim);

        Assert.True(donks.Donked(ProjectileRig.Victim));

        rig.Engine.Returns("Clock.Now", 10.6f);

        Assert.False(donks.Donked(ProjectileRig.Victim));
    }

    [Fact]
    public void The_cannonballs_blast_carries_the_cannons_bits()
    {
        // GetWeaponID (tf_weapon_grenade_pipebomb.cpp:137-140): the ball's
        // blast is TF_WEAPON_CANNON's row, where the plain pipe's is the
        // grenade's (:142).
        var rig = VictimAtSixty();
        var ball = ThrownCannonball(rig);

        rig.Engine.Returns("Clock.Now", ball.DetonateAt + 0.05f); // past the fuse
        ball.OnThink(); // the fuse

        Assert.Equal(TFWeaponDamageTypes.Of(TFWeaponId.Cannon), SeenBits(rig));
    }

    [Fact]
    public void The_cannonballs_charged_fuse_is_the_window_left()
    {
        // FireProjectileInternal's charged fuse
        // (tf_weapon_grenadelauncher.cpp:277-287): the held shot's remaining
        // window replaces the spawn's 2 s, the same SetDetonateTimerLength
        // under the launcher's fuse_mult.
        var rig = new ProjectileRig();
        var ball = rig.Pipebomb();
        var thinks = new ThinkScheduler();
        ball.BindThinks(thinks);
        ball.OnSpawn();
        ball.ThrownBy(ProjectileRig.Player, new Vector(1200f, 0f, 0f), 90f, 146f,
                      TFWeaponId.Cannon, "tf_weapon_cannonball", critical: false,
                      TFProjectileDefs.GrenadeModeCannonball);

        ball.ChargedFuse(1.5f);

        Assert.Equal(1.5f, ball.DetonateAt - rig.Engine.Answer<float>("Clock.Now"), 3);
    }

    [Fact]
    public void The_held_nothing_shot_goes_off_where_it_was_born()
    {
        // :281-286 — a window spent to none detonates the ball at once, at
        // the fuse damage it was born with. Stock's trace to the eye would
        // move the blast behind a wall; born at the muzzle, here it goes off
        // where it stands (the divergence ChargedFuse's doc carries).
        var rig = VictimAtSixty();
        var ball = ThrownCannonball(rig);

        ball.ChargedFuse(0f);

        Assert.Equal(1, rig.Engine.CountOf("Entities.Remove"));
        Assert.Equal(42.9f, DamageTo(rig, ProjectileRig.Victim), 1);
    }

    [Fact]
    public void The_stickys_detonation_carries_the_pipebomb_launchers_bits()
    {
        var rig = VictimAtSixty();
        var sticky = rig.Sticky();
        sticky.OnSpawn();
        sticky.ThrownBy(ProjectileRig.Player, new Vector(2400f, 0f, 0f), 90f, 146f,
                        TFWeaponId.Pipebomblauncher, "tf_weapon_pipebomblauncher", critical: false);
        sticky.OnThink(); // arms

        sticky.Detonate();

        // Never touched the world, so the blast comes in at the air-burst
        // scale (GetDamageRadius, tf_weapon_grenade_pipebomb.cpp:1417-1434):
        // 146 * 0.85 = 124.1, and 90 - 45 * 60/124.1.
        Assert.Equal(68.24f, DamageTo(rig, ProjectileRig.Victim), 1f);
        // GetDamageType (tf_weapon_grenade_pipebomb.cpp:148-162): a
        // remote-detonate pipe within 5 s of its creation ORs
        // DMG_USEDISTANCEMOD onto its row — this sticky was thrown the
        // command before it went, so it is young.
        Assert.Equal(TFWeaponDamageTypes.Of(TFWeaponId.Pipebomblauncher) | TFDamageBits.UseDistanceMod,
                     BitsTo(rig, ProjectileRig.Victim));
    }

    [Fact]
    public void A_stickys_own_pass_takes_the_launcher_scripts_damage_not_the_shots()
    {
        // tf_gamerules.cpp:5669-5671: the thrower's own pass is worth the
        // launcher's m_nDamage, not the shot's. The Sticky Jumper's mult_dmg 0
        // (a 0 shot over the script's 120) and the Quickiebomb's 0.85 (102)
        // push their Demoman as the stock launcher's 120 does; the control,
        // a 102 own pass, is worth less (review r5-dem, finding A).
        float SelfTaken(float shot, float? script)
        {
            var rig = VictimAtSixty();
            var sticky = rig.Sticky();
            sticky.OnSpawn();
            sticky.ThrownBy(ProjectileRig.Player, new Vector(2400f, 0f, 0f), shot, 146f,
                            TFWeaponId.Pipebomblauncher, "tf_weapon_pipebomblauncher", critical: false, scriptDamage: script);
            sticky.OnThink(); // arms
            sticky.Detonate();
            return DamageTo(rig, ProjectileRig.Player);
        }

        float stock = SelfTaken(120f, null), quickieShot = SelfTaken(102f, null);
        Assert.True(quickieShot < stock, $"the control: a 102 own pass is worth less than 120 ({quickieShot} against {stock})");
        Assert.Equal(stock, SelfTaken(102f, 120f), 2);
        Assert.Equal(stock, SelfTaken(0f, 120f), 2);
    }

    [Fact]
    public void A_pipes_own_pass_takes_the_launcher_scripts_damage_not_the_shots()
    {
        // The same pass for the grenade launcher's pipe (tf_gamerules.cpp:5669-5671):
        // the Loch-n-Load's mult_dmg shot pushes as the script's 100.
        float SelfTaken(float shot, float? script)
        {
            var rig = VictimAtSixty();
            var pipe = rig.Pipebomb();
            pipe.OnSpawn();
            pipe.ThrownBy(ProjectileRig.Player, new Vector(1200f, 0f, 0f), shot, 146f,
                          TFWeaponId.Grenadelauncher, "tf_weapon_grenadelauncher", critical: false, scriptDamage: script);
            rig.Engine.Returns("Clock.Now", pipe.DetonateAt + 0.05f); // past the fuse
            pipe.OnThink(); // the fuse
            return DamageTo(rig, ProjectileRig.Player);
        }

        float stock = SelfTaken(100f, null), shot = SelfTaken(120f, null);
        Assert.True(shot > stock, $"the control: a 120 own pass is worth more than 100 ({shot} against {stock})");
        Assert.Equal(stock, SelfTaken(120f, 100f), 2);
    }

    [Fact]
    public void A_deflected_pipes_own_pass_takes_the_deflectors_weapons_script_damage()
    {
        // tf_weapon_grenade_pipebomb.cpp:1249: a deflected pipe's launcher is the
        // deflector's weapon, and its blast's own pass takes that weapon's
        // m_nDamage (tf_weaponbase_grenadeproj.cpp:387, tf_gamerules.cpp:5669-5671):
        // a Pyro's flame thrower's 170, not the grenade launcher's 100 (review
        // r5-dem round 2, finding 5). The control: deflected with no damage
        // given, the pipe's own 100.
        float SelfTaken(bool deflected, float? script)
        {
            var rig = VictimAtSixty();
            var pipe = rig.Pipebomb();
            pipe.OnSpawn();
            pipe.ThrownBy(deflected ? ProjectileRig.Victim : ProjectileRig.Player, new Vector(1200f, 0f, 0f), 100f, 146f,
                          TFWeaponId.Grenadelauncher, "tf_weapon_grenadelauncher", critical: false, scriptDamage: deflected ? 100f : script);
            if (deflected)
                pipe.DeflectedBy(ProjectileRig.Player, deflectorCritBoosted: false, "tf_weapon_flamethrower", script);
            rig.Engine.Returns("Clock.Now", pipe.DetonateAt + 0.05f);
            pipe.OnThink();
            return DamageTo(rig, ProjectileRig.Player);
        }

        float deflected = SelfTaken(true, 170f), own = SelfTaken(true, null);
        Assert.True(deflected > own, $"the control: 170's pass is worth more than 100's ({deflected} against {own})");
        Assert.Equal(SelfTaken(false, 170f), deflected, 2);
        Assert.Equal(SelfTaken(false, 100f), own, 2);
    }

    [Fact]
    public void The_stickybomb_jumpers_practice_bomb_detonates_on_the_bare_row()
    {
        // GetDamageType's gate (tf_weapon_grenade_pipebomb.cpp:153): only the
        // remote-detonate mode ORs DMG_USEDISTANCEMOD — the jumper's practice
        // bomb (TF_GL_MODE_REMOTE_DETONATE_PRACTICE, Create :446-450) reads
        // the bare row however young.
        var rig = VictimAtSixty();
        var sticky = rig.Sticky();
        sticky.OnSpawn();
        sticky.ThrownBy(ProjectileRig.Player, new Vector(2400f, 0f, 0f), 90f, 146f,
                        TFWeaponId.Pipebomblauncher, "tf_weapon_pipebomblauncher", critical: false,
                        TFProjectileDefs.GrenadeModeRemoteDetonatePractice);
        sticky.OnThink(); // arms

        sticky.Detonate();

        Assert.Equal(TFWeaponDamageTypes.Of(TFWeaponId.Pipebomblauncher), SeenBits(rig));
    }

    [Fact]
    public void The_syringes_touch_hurts_with_the_syringe_guns_bits()
    {
        var rig = new ProjectileRig();
        var syringe = rig.Syringe();
        syringe.OnSpawn();
        syringe.ArmedBy(TFWeaponId.SyringegunMedic, "tf_weapon_syringegun_medic", critical: false);

        syringe.OnTouch(ProjectileRig.Victim);

        // The syringe's hurt is direct on touch, not a blast: the void channel.
        Assert.Equal(TFProjectileDefs.SyringeDamage,
                     SeenDamage(rig, "Damage.TakeDamage"), 1f);
        // A bullet that ramps up near and applies no physics force.
        Assert.Equal(TFWeaponDamageTypes.Of(TFWeaponId.SyringegunMedic),
                     SeenBits(rig, "Damage.TakeDamage"));
    }

    [Fact]
    public void The_rockets_blast_is_stocks_radius_even_when_the_script_names_one()
    {
        // CTFBaseRocket::GetRadius (tf_weaponbase_rocket.cpp:579-582) is
        // TF_ROCKET_RADIUS, scaled only by the mult_explosion_radius
        // attribute — the weapon script's DamageRadius is not a source. A
        // script naming 200 still blasts at the stock 146: the 60-out victim
        // keeps 90 - 45 * 60/146 = 71.5.
        var rig = VictimAtSixty();
        var rocket = rig.Rocket();
        rocket.OnSpawn();
        rocket.ArmedBy(90f, TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher", critical: false, ownerIndex: 3);
        rocket.FiredBy(ProjectileRig.Player, new Vector(1100f, 0f, 0f));

        rocket.OnTouch(EntityHandle.None);

        Assert.Equal(71.5f, DamageTo(rig, ProjectileRig.Victim), 1f);
    }

    [Fact]
    public void A_rockets_own_pass_takes_the_weapon_scripts_damage_not_the_shots()
    {
        // tf_gamerules.cpp:5669-5671: with an RJ radius set, the shooter's own
        // pass is worth the launcher's m_nDamage, not the shot's, so a Direct
        // Hit's mult_dmg 1.25 (a 112.5 shot over a script's 90) hurts its
        // Soldier as the stock launcher's 90 does.
        float SelfTaken(float shot, float? script)
        {
            var rig = VictimAtSixty();
            var rocket = rig.Rocket();
            rocket.OnSpawn();
            rocket.ArmedBy(shot, TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher_directhit", critical: false, ownerIndex: 3,
                           scriptDamage: script);
            rocket.FiredBy(ProjectileRig.Player, new Vector(1100f, 0f, 0f));
            rocket.OnTouch(EntityHandle.None);
            return DamageTo(rig, ProjectileRig.Player);
        }

        float stock = SelfTaken(90f, null), shot = SelfTaken(112.5f, null), script = SelfTaken(112.5f, 90f);
        Assert.True(shot > stock, $"the control: a 112.5 own pass is worth more than 90 ({shot} against {stock})");
        Assert.Equal(stock, script, 2);
    }

    [Fact]
    public void A_deflected_rockets_own_pass_takes_the_original_launchers_script_damage()
    {
        // A Pyro sends a Direct Hit rocket back: its own pass now falls on the
        // Pyro (the deflector is the attacker, tf_projectile_rocket.cpp:165),
        // but the blast's weapon is still GetOriginalLauncher()
        // (tf_weaponbase_rocket.cpp:509; CBaseProjectile::SetLauncher keeps
        // the first launcher, baseprojectile.cpp:105-107), so the pass is worth
        // the Soldier's launcher script's 90 (tf_gamerules.cpp:5669-5671), not
        // the 112.5 shot nor anything of the Pyro's flamethrower.
        float PyroTaken(float shot, float? script)
        {
            var rig = VictimAtSixty();
            var rocket = rig.Rocket();
            rocket.OnSpawn();
            rocket.ArmedBy(shot, TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher_directhit", critical: false, ownerIndex: 3,
                           scriptDamage: script);
            rocket.FiredBy(ProjectileRig.Victim, new Vector(1100f, 0f, 0f));
            rocket.DeflectBy(ProjectileRig.Player, new Vector(-1100f, 0f, 0f), deflectorCritBoosted: false);
            rocket.OnTouch(EntityHandle.None);
            return DamageTo(rig, ProjectileRig.Player);
        }

        float stock = PyroTaken(90f, null), shot = PyroTaken(112.5f, null), script = PyroTaken(112.5f, 90f);
        Assert.True(shot > stock, $"the control: the deflector's pass at 112.5 is worth more than at 90 ({shot} against {stock})");
        Assert.Equal(stock, script, 2);
    }

    [Fact]
    public void A_deflected_rockets_blast_reads_the_first_launchers_item()
    {
        // The blast's weapon is GetOriginalLauncher() (tf_weaponbase_rocket.cpp:509),
        // the Soldier's launcher however the rocket was sent back
        // (baseprojectile.cpp:105-107), so its hooks read his item. A 0.5
        // mult_dmg_falloff on it (stock's quirk adds it to the half falloff:
        // no falloff) gives the victim at 60 the full 90; the same on the
        // Pyro's flamethrower is not read, and the victim keeps 71.5.
        float VictimTaken(int owner, string weapon)
        {
            var rig = VictimAtSixty();
            IAttributeProvider falloff = rig.AttributeItem("mult_dmg_falloff", AttributeDescriptionFormat.Percentage, 0.5f);
            // The Soldier's launcher is an item either way (a plain one when the hook is on the Pyro's): a launcher with
            // no item is no launcher, and the deflector's would become the first (review r5-sol4 finding 3).
            IAttributeProvider plain = rig.AttributeItem("mult_explosion_radius", AttributeDescriptionFormat.Percentage, 1f);
            rig.Owners.ItemBy = (index, name) => index == owner && name == weapon ? falloff
                : index == 3 && name == "tf_weapon_rocketlauncher" ? plain : null;
            var rocket = rig.Rocket();
            rocket.OnSpawn();
            rocket.ArmedBy(90f, TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher", critical: false, ownerIndex: 3);
            rocket.FiredBy(ProjectileRig.Victim, new Vector(1100f, 0f, 0f));
            rocket.DeflectBy(ProjectileRig.Player, new Vector(-1100f, 0f, 0f), deflectorCritBoosted: false);
            rocket.OnTouch(EntityHandle.None);
            return DamageTo(rig, ProjectileRig.Victim);
        }

        // The rig's Entities.GetIndex answers 1 (the Pyro), its active weapon tf_flamethrower.
        Assert.Equal(71.5f, VictimTaken(1, "tf_flamethrower"), 1f);
        Assert.Equal(90f, VictimTaken(3, "tf_weapon_rocketlauncher"), 1f);
    }

    [Fact]
    public void The_launchers_explosion_radius_attribute_scales_the_blast()
    {
        // GetRadius (tf_weaponbase_rocket.cpp:581-582): mult_explosion_radius
        // on the launcher, under TF_ROCKET_RADIUS. 0.3 of it — the Direct
        // Hit's value — is 43.8, which does not reach a player whose box
        // starts 76 out (the sphere query is a box test, and stock's
        // CalcNearestPoint retest is what spares them).
        var rig = VictimAtHundred();
        rig.Engine.Returns("Entities.GetBounds", (new Vector(-24f, -24f, 0f), new Vector(24f, 24f, 82f)));
        Place(rig, ProjectileRig.Victim, new Vector(100f, 0f, 1f),
              ProjectileRig.Victim, new Vector(100f, 0f, 1f));
        rig.Owners.Item = rig.AttributeItem("mult_explosion_radius",
                                            AttributeDescriptionFormat.Percentage, 0.3f);
        var rocket = rig.Rocket();
        rocket.OnSpawn();
        rocket.ArmedBy(90f, TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher", critical: false, ownerIndex: 3);
        rocket.FiredBy(ProjectileRig.Player, new Vector(1100f, 0f, 0f));

        rocket.OnTouch(EntityHandle.None);

        // The shooter, unplaced at the source, takes his own pass: the blast
        // went off, and its 43.8 spared the victim.
        var hits = rig.Engine.AllOf("Damage.TakeDamageAnswered").ToArray();
        Assert.Contains(hits, c => c.ArgAs<EntityHandle>(0) == ProjectileRig.Player);
        Assert.DoesNotContain(hits, c => c.ArgAs<EntityHandle>(0) == ProjectileRig.Victim);
    }

    [Fact]
    public void A_deflected_rockets_radius_reads_the_deflectors_weapon()
    {
        // The radius is the one m_hLauncher read in the blast
        // (tf_weaponbase_rocket.cpp:582), and Deflected moves m_hLauncher to
        // the Pyro's weapon (tf_projectile_rocket.cpp:154): a Direct Hit's 0.3
        // on the Soldier's launcher spares the victim whose box starts 76 out
        // while the Soldier's rocket flies (the control), and once the Pyro
        // sends it back the stock 146 reaches him (review r5-sol4 finding 2).
        bool VictimHit(bool deflected)
        {
            var rig = VictimAtHundred();
            rig.Engine.Returns("Entities.GetBounds", (new Vector(-24f, -24f, 0f), new Vector(24f, 24f, 82f)));
            Place(rig, ProjectileRig.Victim, new Vector(100f, 0f, 1f),
                  ProjectileRig.Victim, new Vector(100f, 0f, 1f));
            IAttributeProvider directHit = rig.AttributeItem("mult_explosion_radius", AttributeDescriptionFormat.Percentage, 0.3f);
            rig.Owners.ItemBy = (index, name) => index == 3 && name == "tf_weapon_rocketlauncher" ? directHit : null;
            var rocket = rig.Rocket();
            rocket.OnSpawn();
            rocket.ArmedBy(90f, TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher", critical: false, ownerIndex: 3);
            rocket.FiredBy(ProjectileRig.Player, new Vector(1100f, 0f, 0f));
            if (deflected)
                rocket.DeflectBy(ProjectileRig.Player, new Vector(-1100f, 0f, 0f), deflectorCritBoosted: false);
            rocket.OnTouch(EntityHandle.None);
            return rig.Engine.AllOf("Damage.TakeDamageAnswered").Any(c => c.ArgAs<EntityHandle>(0) == ProjectileRig.Victim);
        }

        Assert.False(VictimHit(deflected: false), "the control: the Soldier's 0.3 spares him");
        Assert.True(VictimHit(deflected: true));
    }

    [Fact]
    public void A_refused_blast_hit_pushes_nobody()
    {
        // ApplyPushFromDamage runs inside OnTakeDamage_Alive (tf_player.cpp:10232):
        // damage the victim refuses never reaches the push, so a refused hit
        // pushes nobody. The seam answered nothing, so today a refusal still
        // pushed; TakeDamageAnswered answers what landed and a zero keeps the
        // player standing. The self pass is refused too (IsPlayer true puts
        // the attacker through its own pass), so no impulse goes out at all.
        var rig = VictimAtSixty();
        rig.Engine.Returns("Entities.IsPlayer", true);
        rig.Engine.Returns("Damage.TakeDamageAnswered", 0);
        var rocket = rig.Rocket();
        rocket.OnSpawn();
        rocket.ArmedBy(90f, TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher",
                       critical: false, ownerIndex: 0);
        rocket.FiredBy(ProjectileRig.Player, new Vector(1100f, 0f, 0f));

        rocket.OnTouch(EntityHandle.None);

        // the stimulus reached it: the victim in the sweep and the attacker
        // in its own pass — both asks, both refused, neither pushed.
        Assert.Equal(2, rig.Engine.CountOf("Damage.TakeDamageAnswered"));
        Assert.Equal(0, rig.Engine.CountOf("Entities.ApplyVelocityImpulse"));
    }

    [Fact]
    public void The_rocket_specialist_widens_a_direct_hit_blast()
    {
        // GetRadius's specialist arm (tf_weaponbase_rocket.cpp:587-599):
        // rocket_specialist on the owner and a direct hit on an enemy player
        // widen the blast by RemapValClamped(level, 1, 4, 1.15, 1.6) — level
        // 2 is 1.3, so 189.8. The direct hit itself is scored at distance
        // zero and keeps the full 90 either way; the widening shows on a
        // second victim 100 out, who the stock 146 leaves
        // 90 - 45 * 100/146 = 59.2 and the widened blast
        // 90 - 45 * 100/189.8 = 66.3.
        var rig = VictimAtSixty();
        rig.Engine.FillsSphere(ProjectileRig.Victim, SecondVictim);
        Place(rig, ProjectileRig.Victim, new Vector(60f, 0f, 1f),
              SecondVictim, new Vector(100f, 0f, 1f));
        // An integer hook attribute rides the float walk as an additive one
        // (stock's ApplyAttribute has no int format): 0 + 2 = level 2.
        rig.Owners.Item = rig.AttributeItem("rocket_specialist",
                                            AttributeDescriptionFormat.Additive, 2f);
        rig.Engine.Returns("Entities.IsPlayer", true);
        rig.Engine.ReturnsEachCall("Players.GetTeam", () =>
            rig.Engine.Calls[^1].Args[0] is EntityHandle h && h == ProjectileRig.Victim
                ? (int)TFTeam.Red : (int)TFTeam.Blue);
        // The direct hit stuns, and the stun's shockwave asks the table.
        rig.Engine.Returns("Precache.ParticleSystemIndex", 7);
        var rocket = rig.Rocket();
        rocket.OnSpawn();
        rocket.ArmedBy(90f, TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher", critical: false, ownerIndex: 3);
        rocket.FiredBy(ProjectileRig.Player, new Vector(1100f, 0f, 0f));

        rocket.OnTouch(ProjectileRig.Victim); // the direct hit

        Assert.Equal(90f, DamageTo(rig, ProjectileRig.Victim), 0.1f);
        Assert.Equal(66.29f, DamageTo(rig, SecondVictim), 0.1f);
    }

    [Fact]
    public void A_blast_jumping_air_strikes_rocket_blasts_at_0_80_of_the_radius()
    {
        // GetRadius's airstrike arm (tf_weaponbase_rocket.cpp:602-613): an
        // owner in TF_COND_BLASTJUMPING whose item keys the Air Strike
        // (rocketjump_attackrate_bonus answering anything but one) takes
        // 0.80 of the radius — 116.8, so the 100-out victim keeps
        // 90 - 45 * 100/116.8 = 51.5 of the grounded 59.2.
        var rig = VictimAtHundred();
        rig.Engine.Returns("Entities.GetBounds", (new Vector(-24f, -24f, 0f), new Vector(24f, 24f, 82f)));
        Place(rig, ProjectileRig.Victim, new Vector(100f, 0f, 1f),
              ProjectileRig.Victim, new Vector(100f, 0f, 1f));
        rig.Owners.Item = rig.AttributeItem("rocketjump_attackrate_bonus",
                                            AttributeDescriptionFormat.Percentage, 2f);
        rig.RocketConds.BlastJumping = true;
        var rocket = rig.Rocket();
        rocket.OnSpawn();
        rocket.ArmedBy(90f, TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher_airstrike",
                       critical: false, ownerIndex: 3);
        rocket.FiredBy(ProjectileRig.Player, new Vector(1100f, 0f, 0f));

        rocket.OnTouch(EntityHandle.None);

        Assert.Equal(51.47f, DamageTo(rig, ProjectileRig.Victim), 0.1f);
    }

    [Fact]
    public void The_blast_radius_stands_without_the_jump_and_the_attribute_together()
    {
        // The same arm's negatives (:604, :609): the condition and the
        // keying attribute must both hold. The grounded Air Strike and the
        // stock launcher fired mid-jump keep the stock 146 — the 100-out
        // victim keeps 59.2 either way.
        var grounded = VictimAtHundred();
        grounded.Engine.Returns("Entities.GetBounds", (new Vector(-24f, -24f, 0f), new Vector(24f, 24f, 82f)));
        Place(grounded, ProjectileRig.Victim, new Vector(100f, 0f, 1f),
              ProjectileRig.Victim, new Vector(100f, 0f, 1f));
        grounded.Owners.Item = grounded.AttributeItem("rocketjump_attackrate_bonus",
                                                      AttributeDescriptionFormat.Percentage, 2f);
        var groundedRocket = grounded.Rocket();
        groundedRocket.OnSpawn();
        groundedRocket.ArmedBy(90f, TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher_airstrike",
                               critical: false, ownerIndex: 3);
        groundedRocket.FiredBy(ProjectileRig.Player, new Vector(1100f, 0f, 0f));
        groundedRocket.OnTouch(EntityHandle.None);

        var plainJumping = VictimAtHundred();
        plainJumping.Engine.Returns("Entities.GetBounds", (new Vector(-24f, -24f, 0f), new Vector(24f, 24f, 82f)));
        Place(plainJumping, ProjectileRig.Victim, new Vector(100f, 0f, 1f),
              ProjectileRig.Victim, new Vector(100f, 0f, 1f));
        plainJumping.RocketConds.BlastJumping = true;
        var plainRocket = plainJumping.Rocket();
        plainRocket.OnSpawn();
        plainRocket.ArmedBy(90f, TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher",
                            critical: false, ownerIndex: 3);
        plainRocket.FiredBy(ProjectileRig.Player, new Vector(1100f, 0f, 0f));
        plainRocket.OnTouch(EntityHandle.None);

        Assert.Equal(59.17f, DamageTo(grounded, ProjectileRig.Victim), 0.1f);
        Assert.Equal(59.17f, DamageTo(plainJumping, ProjectileRig.Victim), 0.1f);
    }

    /// <summary>
    /// A sticky in flight at 2400 u/s along +x from 448, the victim scored
    /// red and the thrower blue, and the thrower's own angular velocity to
    /// read back. The clock stands at 10, where <see cref="ProjectileRig.Sticky"/>
    /// leaves it — the same tick the bomb was thrown.
    /// </summary>
    private static (ProjectileRig Rig, TFStickybomb Sticky) StickyInFlight()
    {
        var rig = new ProjectileRig();
        var sticky = rig.Sticky();
        sticky.OnSpawn();
        sticky.ThrownBy(ProjectileRig.Player, new Vector(2400f, 0f, 0f), 90f, 146f,
                        TFWeaponId.Pipebomblauncher, "tf_weapon_pipebomblauncher", critical: false);
        rig.Engine.Returns("Frame.GetFrameTime", 1f / 66f);
        rig.Engine.Returns("Entities.GetVelocity", new Vector(2400f, 0f, 0f));
        rig.Engine.Returns("Entities.GetOrigin", new Vector(448f, 1368f, 300f));
        rig.Engine.Returns("Entities.GetAngularVelocity", new Vector(40f, 0f, 0f));
        rig.Engine.Returns("WorldQuery.TraceLine",
                           new TraceResult(true, 0.5f, new Vector(640f, 1368f, 300f),
                                           new Vector(-1f, 0f, 0f), ProjectileRig.Victim));
        // The victim and the thrower are players: the ray returns only what has a team.
        rig.Engine.ReturnsEachCall("Entities.IsPlayer", () =>
            rig.Engine.Calls[^1].Args[0] is EntityHandle h && (h == ProjectileRig.Victim || h == ProjectileRig.Player));
        return (rig, sticky);
    }

    private static Vector SeenVelocity(ProjectileRig rig)
        => EngineCallFacts.ArgAs<Vector>(rig.Engine.Last("Entities.SetVelocity"), 1);

    private static Vector SeenAngular(ProjectileRig rig)
        => EngineCallFacts.ArgAs<Vector>(rig.Engine.Last("Entities.SetAngularVelocity"), 1);

    [Fact]
    public void The_stickys_ray_cast_bounces_an_enemy_player_reflected_elastic_and_halved()
    {
        // VPhysicsUpdate's server branch (tf_weaponbase_grenadeproj.cpp:774-793):
        // the ray reaches one tick ahead (start + vel * frametime, :738) and
        // the enemy hit reflects the velocity off the normal (:781), absorbs
        // the 0.45 elasticity (:784) and is half again (:786-789): 2400
        // straight at a -x wall of player reflects to -2400, then -1080, then
        // -540. The angular velocity is reversed and halved (:791).
        var (rig, sticky) = StickyInFlight();
        rig.Engine.ReturnsEachCall("Players.GetTeam", () =>
            rig.Engine.Calls[^1].Args[0] is EntityHandle h && h == ProjectileRig.Victim
                ? (int)TFTeam.Red : (int)TFTeam.Blue);

        sticky.OnPhysicsUpdate();

        Assert.Equal(new Vector(448f + 2400f / 66f, 1368f, 300f),
                     EngineCallFacts.ArgAs<Vector>(rig.Engine.Last("WorldQuery.TraceLine"), 1));
        Assert.Equal(new Vector(-540f, 0f, 0f), SeenVelocity(rig));
        Assert.Equal(new Vector(-20f, 0f, 0f), SeenAngular(rig));
    }

    [Fact]
    public void The_stickys_ray_cast_absorbs_the_elasticity_off_a_collidable_teammate()
    {
        // bHitFriendly (tf_weaponbase_grenadeproj.cpp:741): the same
        // reflection, but no enemy halving — the teammate keeps -1080 of the
        // 2400 — and CanCollideWithTeammates (baseprojectile.h:53) only past
        // its 0.25 s delay, so the clock is moved on first.
        var (rig, sticky) = StickyInFlight();
        rig.Engine.ReturnsEachCall("Players.GetTeam", () => (int)TFTeam.Blue);
        rig.Engine.Returns("Clock.Now", 11f); // past the collide delay

        sticky.OnPhysicsUpdate();

        Assert.Equal(new Vector(-1080f, 0f, 0f), SeenVelocity(rig));
        Assert.Equal(new Vector(-20f, 0f, 0f), SeenAngular(rig));
    }

    [Fact]
    public void A_teammate_within_stocks_collide_delay_leaves_the_sticky_alone()
    {
        // ResetCollideWithTeammates (baseprojectile.cpp:213-229): the first
        // 0.25 s of life answers no, so a young sticky's ray passes a
        // teammate without a bounce.
        var (rig, sticky) = StickyInFlight();
        rig.Engine.ReturnsEachCall("Players.GetTeam", () => (int)TFTeam.Blue);

        int launched = rig.Engine.CountOf("Entities.SetVelocity"); // ThrownBy's own
        sticky.OnPhysicsUpdate(); // the clock still stands at the throw

        Assert.Equal(launched, rig.Engine.CountOf("Entities.SetVelocity"));
        Assert.Equal(0, rig.Engine.CountOf("Entities.SetAngularVelocity"));
    }

    [Fact]
    public void Nothing_in_the_way_leaves_the_stickys_velocity_unchanged()
    {
        var (rig, sticky) = StickyInFlight();
        rig.Engine.Returns("WorldQuery.TraceLine",
                           new TraceResult(false, 1f, default, default, EntityHandle.None));

        int launched = rig.Engine.CountOf("Entities.SetVelocity"); // ThrownBy's own
        sticky.OnPhysicsUpdate();

        Assert.Equal(launched, rig.Engine.CountOf("Entities.SetVelocity"));
        Assert.Equal(0, rig.Engine.CountOf("Entities.SetAngularVelocity"));
    }

    /// <summary>
    /// The pipe's side of the shared ray: both bombs are the same stock
    /// entity class, so <c>VPhysicsUpdate</c> runs for the pipe too. A pipe
    /// in flight at 2400 u/s along +x from 448, the victim scored red and
    /// the thrower blue, angular velocity to read back, and the clock at 10
    /// where the throw leaves it.
    /// </summary>
    private static (ProjectileRig Rig, TFPipebomb Pipe) PipeInFlight()
    {
        var rig = new ProjectileRig();
        rig.Engine.Returns("Clock.Now", 10f); // before the throw reads it
        var pipe = rig.Pipebomb();
        pipe.OnSpawn();
        pipe.ThrownBy(ProjectileRig.Player, new Vector(2400f, 0f, 0f), 90f, 146f,
                      TFWeaponId.Pipebomblauncher, "tf_weapon_pipebomblauncher", critical: false);
        rig.Engine.Returns("Frame.GetFrameTime", 1f / 66f);
        rig.Engine.Returns("Entities.GetVelocity", new Vector(2400f, 0f, 0f));
        rig.Engine.Returns("Entities.GetOrigin", new Vector(448f, 1368f, 300f));
        rig.Engine.Returns("Entities.GetAngularVelocity", new Vector(40f, 0f, 0f));
        rig.Engine.Returns("WorldQuery.TraceLine",
                           new TraceResult(true, 0.5f, new Vector(640f, 1368f, 300f),
                                           new Vector(-1f, 0f, 0f), ProjectileRig.Victim));
        // The victim and the thrower are players: the ray returns only what has a team.
        rig.Engine.ReturnsEachCall("Entities.IsPlayer", () =>
            rig.Engine.Calls[^1].Args[0] is EntityHandle h && (h == ProjectileRig.Victim || h == ProjectileRig.Player));
        // A clear surface: the touch's sky check (PipebombTouch :730-742) finds no sky.
        rig.Engine.Returns("WorldQuery.TraceLineSurface",
                           new SurfaceTraceResult(true, 1f, default, default, EntityHandle.None, 0, 0));
        return (rig, pipe);
    }

    [Fact]
    public void The_pipes_ray_cast_bounces_a_latched_pipe_off_an_enemy_player_elastic_and_halved()
    {
        // CTFWeaponBaseGrenadeProj::VPhysicsUpdate serves both bombs
        // (tf_weaponbase_grenadeproj.cpp:716-795): the ray reaches one tick
        // ahead (start + vel * frametime, :738) and the enemy hit reflects
        // the velocity off the normal (:781), absorbs the 0.45 elasticity
        // (:784) and is half again (:786-789): 2400 straight at a -x wall of
        // player reflects to -2400, then -1080, then -540. The angular
        // velocity is reversed and halved (:791). The pipe has struck the
        // world first, so the ray's touch of the enemy (:774) no longer sets
        // it off (the latch, :753-754) and the bounce is what is left.
        var (rig, pipe) = PipeInFlight();
        rig.Engine.ReturnsEachCall("Players.GetTeam", () =>
            rig.Engine.Calls[^1].Args[0] is EntityHandle h && h == ProjectileRig.Victim
                ? (int)TFTeam.Red : (int)TFTeam.Blue);
        PhysicsEvent world = WorldImpact(pipe);
        pipe.OnVPhysicsCollision(in world, 0);

        pipe.OnPhysicsUpdate();

        Assert.Equal(new Vector(448f + 2400f / 66f, 1368f, 300f),
                     EngineCallFacts.ArgAs<Vector>(rig.Engine.Last("WorldQuery.TraceLine"), 1));
        Assert.Equal(new Vector(-540f, 0f, 0f), SeenVelocity(rig));
        Assert.Equal(new Vector(-20f, 0f, 0f), SeenAngular(rig));
    }

    [Fact]
    public void The_pipes_ray_cast_absorbs_the_elasticity_off_a_collidable_teammate()
    {
        // The enemy halving is the enemy arm only (:786-789): the teammate
        // keeps -1080 of the 2400, and the ray stops for one only past the
        // 0.25 s collide delay (baseprojectile.h:53), so the clock moves
        // past it first.
        var (rig, pipe) = PipeInFlight();
        rig.Engine.ReturnsEachCall("Players.GetTeam", () => (int)TFTeam.Blue);
        rig.Engine.Returns("Clock.Now", 11f); // past the collide delay

        pipe.OnPhysicsUpdate();

        Assert.Equal(new Vector(-1080f, 0f, 0f), SeenVelocity(rig));
        Assert.Equal(new Vector(-20f, 0f, 0f), SeenAngular(rig));
    }

    [Fact]
    public void A_teammate_within_stocks_collide_delay_leaves_the_pipe_alone()
    {
        // ResetCollideWithTeammates (baseprojectile.cpp:213-229): the first
        // 0.25 s of life answers no, so a young pipe's ray passes a
        // teammate without a bounce.
        var (rig, pipe) = PipeInFlight();
        rig.Engine.ReturnsEachCall("Players.GetTeam", () => (int)TFTeam.Blue);

        int launched = rig.Engine.CountOf("Entities.SetVelocity"); // ThrownBy's own
        pipe.OnPhysicsUpdate(); // the clock still stands at the throw

        Assert.Equal(launched, rig.Engine.CountOf("Entities.SetVelocity"));
        Assert.Equal(0, rig.Engine.CountOf("Entities.SetAngularVelocity"));
    }

    [Fact]
    public void Nothing_in_the_way_leaves_the_pipes_velocity_unchanged()
    {
        var (rig, pipe) = PipeInFlight();
        rig.Engine.Returns("WorldQuery.TraceLine",
                           new TraceResult(false, 1f, default, default, EntityHandle.None));

        int launched = rig.Engine.CountOf("Entities.SetVelocity"); // ThrownBy's own
        pipe.OnPhysicsUpdate();

        Assert.Equal(launched, rig.Engine.CountOf("Entities.SetVelocity"));
        Assert.Equal(0, rig.Engine.CountOf("Entities.SetAngularVelocity"));
    }

    // ---- stock's fuse look and the solved impact (lane r2s4, review r2s4-2 item 6)

    /// <summary>Before the timer the fuse's look books the next one 0.2 s on and sets nothing off (DetonateThink :447-454).</summary>
    [Fact]
    public void The_pipes_fuse_look_before_the_timer_waits_another_fifth()
    {
        var rig = VictimAtSixty();
        var pipe = ThrownPipe(rig);
        var thinks = new ThinkScheduler();
        pipe.BindThinks(thinks);

        rig.Engine.Returns("Clock.Now", pipe.DetonateAt - 0.1f);
        pipe.OnThink();

        Assert.Equal(0, rig.Engine.CountOf("Damage.TakeDamageAnswered"));
        Assert.Equal(TFProjectileDefs.FuseCheckSeconds, Assert.Single(thinks.Bookings()).Time, 4);
    }

    private static PhysicsEvent WorldImpact(TFPipebomb pipe) => new()
    {
        KindRaw = (uint)PhysicsEventKind.PostCollision,
        Flags = PhysicsEvent.FlagCollision,
        Entity0 = pipe.Handle.Value,
        Entity1 = PhysicsEvent.NoEntity,
        Static1 = 1,
    };

    /// <summary>The solved world impact is the pipe's first contact: its fuse damage scaled once (VPhysicsCollision :883-885).</summary>
    [Fact]
    public void The_pipes_world_impact_scales_its_fuse_damage_once()
    {
        var rig = VictimAtSixty();
        rig.Owners.Item = rig.AttributeItem("grenade_damage_reduction_on_world_contact",
                                            AttributeDescriptionFormat.Percentage, 0.75f);
        var pipe = ThrownPipe(rig);
        PhysicsEvent ev = WorldImpact(pipe);

        pipe.OnVPhysicsCollision(in ev, 0);
        pipe.OnVPhysicsCollision(in ev, 0);
        rig.Engine.Returns("Clock.Now", pipe.DetonateAt + 0.05f);
        pipe.OnThink();

        Assert.Equal(32.2f, DamageTo(rig, ProjectileRig.Victim), 1f);
    }

    /// <summary>After a solved impact an enemy's touch no longer sets the pipe off (the touched latch, :753-754, :900).</summary>
    [Fact]
    public void After_a_world_impact_an_enemys_touch_passes()
    {
        var rig = VictimAtSixty();
        EnemyTouch(rig);
        rig.Engine.Returns("Entities.IsPlayer", true);
        var pipe = ThrownPipe(rig);
        PhysicsEvent ev = WorldImpact(pipe);

        pipe.OnVPhysicsCollision(in ev, 0);
        pipe.OnTouch(ProjectileRig.Victim);

        Assert.Equal(0, rig.Engine.CountOf("Damage.TakeDamageAnswered"));
        Assert.Equal(0, rig.Engine.CountOf("Entities.Remove"));
    }

    /// <summary>A grenade-taking training prop (spawnflag 512) struck by an untouched pipe sets it off at once, the timer far off (:863-868).</summary>
    [Fact]
    public void A_training_prop_sets_off_an_untouched_pipe_at_once()
    {
        var rig = VictimAtSixty();
        var pipe = ThrownPipe(rig);
        var prop = new EntityHandle(0x0002_0000u | 9);
        rig.Engine.Returns("Entities.GetClassName", "training_prop_dynamic");
        rig.Engine.Returns("Entities.GetSpawnFlags", TFStickybomb.GrenadeCollisionSpawnFlag);
        PhysicsEvent ev = WorldImpact(pipe) with { Entity1 = prop.Value, Static1 = 0 };

        pipe.OnVPhysicsCollision(in ev, 0);
        pipe.OnThink();

        Assert.True(rig.Engine.CountOf("Damage.TakeDamageAnswered") > 0);
    }

    /// <summary>The same prop without the spawnflag is a bounce: the pipe waits for its timer.</summary>
    [Fact]
    public void A_training_prop_without_the_flag_is_a_bounce()
    {
        var rig = VictimAtSixty();
        var pipe = ThrownPipe(rig);
        var prop = new EntityHandle(0x0002_0000u | 9);
        rig.Engine.Returns("Entities.GetClassName", "training_prop_dynamic");
        rig.Engine.Returns("Entities.GetSpawnFlags", 0);
        PhysicsEvent ev = WorldImpact(pipe) with { Entity1 = prop.Value, Static1 = 0 };

        pipe.OnVPhysicsCollision(in ev, 0);
        pipe.OnThink();

        Assert.Equal(0, rig.Engine.CountOf("Damage.TakeDamageAnswered"));
    }

    /// <summary>A side naming nothing that is not static is no one's (:856-857): no latch, so an enemy's touch still sets the pipe off.</summary>
    [Fact]
    public void A_sideless_moving_body_leaves_the_pipe_untouched()
    {
        var rig = VictimAtSixty();
        EnemyTouch(rig);
        rig.Engine.Returns("Entities.IsPlayer", true);
        var pipe = ThrownPipe(rig);
        PhysicsEvent ev = WorldImpact(pipe) with { Static1 = 0 };

        pipe.OnVPhysicsCollision(in ev, 0);
        pipe.OnTouch(ProjectileRig.Victim);

        Assert.True(rig.Engine.CountOf("Damage.TakeDamageAnswered") > 0);
    }

    // ---- the enemy's contact (lane r2s4, coordinator round after review r2s4-2)

    /// <summary>
    /// The ray's Touch first (tf_weaponbase_grenadeproj.cpp:774): an enemy player one tick ahead sets the pipe off through
    /// PipebombTouch, as stock's grenades meet players (they never collide with them, tf_gamerules.cpp:18053-18060).
    /// </summary>
    [Fact]
    public void The_pipes_ray_touches_an_enemy_player_and_sets_it_off()
    {
        var (rig, pipe) = PipeInFlight();
        EnemyTouch(rig);
        rig.Engine.Returns("Entities.IsPlayer", true);
        rig.Engine.Returns("Entities.GetClassName", "player");

        pipe.OnPhysicsUpdate();

        Assert.Equal(1, rig.Engine.CountOf("Entities.Remove"));
        Assert.Equal(0, rig.Engine.CountOf("Entities.SetAngularVelocity")); // gone, so not bounced
    }

    /// <summary>The ray is entities-only (CTraceFilterCollisionGrenades, :667): the world one tick ahead is no bounce.</summary>
    [Fact]
    public void The_pipes_ray_passes_the_world()
    {
        var (rig, pipe) = PipeInFlight();
        rig.Engine.ReturnsEachCall("Players.GetTeam", () => (int)TFTeam.Blue);
        rig.Engine.Returns("Clock.Now", 11f); // past the collide delay, where a friend bounces it
        rig.Engine.Returns("Entities.GetClassName", "worldspawn");
        rig.Engine.Returns("WorldQuery.TraceLine",
                           new TraceResult(true, 0.5f, new Vector(640f, 1368f, 300f), new Vector(-1f, 0f, 0f), new EntityHandle(0u)));

        pipe.OnPhysicsUpdate();

        Assert.Equal(0, rig.Engine.CountOf("Entities.SetAngularVelocity"));
    }

    /// <summary>The ray skips another projectile, which has no team here (stock's filter skips the grenade and rocket groups).</summary>
    [Fact]
    public void The_pipes_ray_passes_another_projectile()
    {
        var (rig, pipe) = PipeInFlight();
        rig.Engine.ReturnsEachCall("Players.GetTeam", () => (int)TFTeam.Blue);
        rig.Engine.Returns("Clock.Now", 11f);
        rig.Engine.Returns("Entities.GetClassName", "tf_projectile_rocket");
        rig.Engine.Returns("WorldQuery.TraceLine",
                           new TraceResult(true, 0.5f, new Vector(640f, 1368f, 300f), new Vector(-1f, 0f, 0f),
                                           new EntityHandle(0x0002_0000u | 11)));

        pipe.OnPhysicsUpdate();

        Assert.Equal(0, rig.Engine.CountOf("Entities.SetAngularVelocity"));
    }

    private static PhysicsEvent PlayerCollision(TFPipebomb pipe, EntityHandle player) => new()
    {
        KindRaw = (uint)PhysicsEventKind.PostCollision,
        Flags = PhysicsEvent.FlagCollision,
        Entity0 = pipe.Handle.Value,
        Entity1 = player.Value,
    };

    /// <summary>
    /// An enemy it can damage that is no player (a building) sets the pipe off at once (VPhysicsCollision :877-881): the
    /// next think detonates it, the timer far off.
    /// </summary>
    [Fact]
    public void An_enemy_building_sets_the_pipe_off_at_once()
    {
        var (rig, pipe, building) = PipeBy(TFTeam.Red);
        PhysicsEvent ev = PlayerCollision(pipe, building.Handle);

        pipe.OnVPhysicsCollision(in ev, 0);
        pipe.OnThink();

        Assert.True(rig.Engine.CountOf("Damage.TakeDamageAnswered") > 0);
    }

    /// <summary>A building of the pipe's own team is a bounce: the pipe waits for its timer.</summary>
    [Fact]
    public void A_friendly_building_is_a_bounce()
    {
        var (rig, pipe, building) = PipeBy(TFTeam.Blue);
        PhysicsEvent ev = PlayerCollision(pipe, building.Handle);

        pipe.OnVPhysicsCollision(in ev, 0);
        pipe.OnThink();

        Assert.Equal(0, rig.Engine.CountOf("Damage.TakeDamageAnswered"));
    }

    /// <summary>
    /// A Prop-kind <c>prop_physics</c> takes damage and has no team (the server's GetTeam answers -1): its collision is a
    /// bounce, not an enemy's (stock's arm asks the team first, :877).
    /// </summary>
    [Fact]
    public void A_prop_physics_that_takes_damage_is_a_bounce()
    {
        var rig = VictimAtSixty();
        GrenadeContacts.ServerTeams(rig.Engine, (ProjectileRig.Player, TFTeam.Blue));
        rig.Directory.Instance = new TouchTarget(true);
        rig.Engine.Returns("Entities.GetClassName", "prop_physics");
        var pipe = ThrownPipe(rig);
        PhysicsEvent ev = PlayerCollision(pipe, new EntityHandle(0x0002_0000u | 7));

        pipe.OnVPhysicsCollision(in ev, 0);
        pipe.OnThink();

        Assert.Equal(0, rig.Engine.CountOf("Damage.TakeDamageAnswered"));
    }

    /// <summary>A Blue pipe on the victim's rig with a building of <paramref name="buildingTeam"/> in the directory.</summary>
    private static (ProjectileRig Rig, TFPipebomb Pipe, TestBuilding Building) PipeBy(TFTeam buildingTeam)
    {
        var rig = VictimAtSixty();
        GrenadeContacts.ServerTeams(rig.Engine, (ProjectileRig.Player, TFTeam.Blue), (ProjectileRig.Victim, TFTeam.Red));
        TestBuilding building = GrenadeContacts.PlacedBuilding(buildingTeam);
        rig.Directory.Holds(building.Handle, building);
        rig.Engine.Returns("Entities.GetClassName", "obj_sentrygun");
        return (rig, ThrownPipe(rig), building);
    }

    /// <summary>A <c>prop_dynamic</c> one tick ahead has no team: the ray neither sets the pipe off nor bounces it.</summary>
    [Theory]
    [InlineData("prop_dynamic")]
    [InlineData("tf_ammo_pack")]
    public void The_pipes_ray_passes_what_has_no_team(string className)
    {
        var (rig, pipe) = PipeInFlight();
        GrenadeContacts.ServerTeams(rig.Engine, (ProjectileRig.Player, TFTeam.Blue));
        rig.Directory.Instance = new TouchTarget(true);
        rig.Engine.Returns("Clock.Now", 11f); // past the collide delay
        rig.Engine.Returns("Entities.GetClassName", className);

        pipe.OnPhysicsUpdate();

        Assert.Equal(0, rig.Engine.CountOf("Entities.Remove"));
        Assert.Equal(0, rig.Engine.CountOf("Entities.SetAngularVelocity"));
    }

    /// <summary>An enemy building one tick ahead: the ray's touch sets the pipe off.</summary>
    [Fact]
    public void The_pipes_ray_touches_an_enemy_building_and_sets_it_off()
    {
        var (rig, pipe) = PipeInFlight();
        GrenadeContacts.ServerTeams(rig.Engine, (ProjectileRig.Player, TFTeam.Blue));
        TestBuilding building = GrenadeContacts.PlacedBuilding(TFTeam.Red);
        rig.Directory.Instance = building;
        rig.Engine.Returns("Entities.GetClassName", "obj_sentrygun");

        pipe.OnPhysicsUpdate();

        Assert.Equal(1, rig.Engine.CountOf("Entities.Remove"));
    }

    /// <summary>The sticky's ray passes the world one tick ahead (entities only, :667): no bounce off it.</summary>
    [Fact]
    public void The_stickys_ray_passes_the_world()
    {
        var (rig, sticky) = StickyInFlight();
        rig.Engine.ReturnsEachCall("Players.GetTeam", () => (int)TFTeam.Blue);
        rig.Engine.Returns("Clock.Now", 11f);
        rig.Engine.Returns("WorldQuery.TraceLine",
                           new TraceResult(true, 0.5f, new Vector(640f, 1368f, 300f), new Vector(-1f, 0f, 0f), new EntityHandle(0u)));

        sticky.OnPhysicsUpdate();

        Assert.Equal(0, rig.Engine.CountOf("Entities.SetAngularVelocity"));
    }
}
