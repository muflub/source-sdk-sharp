using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Server.Projectiles;

using Xunit;

namespace TF2.Tests.Projectiles;

/// <summary>
/// A deflected rocket and energy ball strike the player who fired them (stock's <c>Deflected</c> hands the projectile its
/// new owner, <c>tf_projectile_rocket.cpp:165</c>, before it flies on): the mover's sweep skips the owner it was launched
/// with, so the deflect must name the deflector before it steers the new flight.
/// </summary>
public class TFDeflectOrderFacts
{
    private static void Rig(ProjectileRig rig, ScriptedEntity projectile)
    {
        projectile.Handle = ProjectileRig.ProjectileHandle;
        rig.Directory.Instance = projectile;
        var struck = new TraceResult(true, 0.5f, new Vector(-7.5f, 0f, 0f), new Vector(1f, 0f, 0f), ProjectileRig.Victim);
        rig.Engine.Returns("Entities.GetParent", EntityHandle.None)
                  .Returns("Entities.GetOrigin", Vector.Zero)
                  .Returns("Entities.IsPlayer", true)
                  .ReturnsEachCall("Players.GetTeam", () => rig.Engine.Last("Players.GetTeam")!.ArgAs<EntityHandle>(0) == ProjectileRig.Victim ? 3 : 2)
                  .Returns("WorldQuery.TraceLine", struck)
                  .Returns("WorldQuery.TraceBox", struck)
                  .Ignores("Entities.SetOrigin", "Entities.SetVelocity", "Entities.SetAngles");
        rig.MotionDirectory.Bind(ProjectileRig.ProjectileHandle, projectile);
    }

    [Fact]
    public void A_rocket_sent_back_strikes_the_player_who_fired_it()
    {
        var rig = new ProjectileRig();
        TFRocket rocket = rig.Rocket();
        Rig(rig, rocket);
        rocket.FiredBy(ProjectileRig.Victim, new Vector(1000f, 0f, 0f));
        rocket.DeflectBy(ProjectileRig.Player, new Vector(-1000f, 0f, 0f), deflectorCritBoosted: false);
        rig.Motion.RunFrame(0.015f);

        Assert.Equal(ProjectileRig.Victim, rocket.DirectVictim);
    }

    [Fact]
    public void An_energy_ball_sent_back_strikes_the_player_who_fired_it()
    {
        var rig = new ProjectileRig();
        TFProjectileEnergyBall ball = rig.Ball();
        Rig(rig, ball);
        rig.Engine.Returns("Precache.ParticleSystemIndex", 1);
        ball.FiredBy(ProjectileRig.Victim, new Vector(1000f, 0f, 0f));
        ball.DeflectBy(ProjectileRig.Player, new Vector(-1000f, 0f, 0f), deflectorCritBoosted: false, "tf_weapon_flamethrower");
        Assert.Empty(rig.Temps.Effects);
        rig.Motion.RunFrame(0.015f);

        Assert.NotEmpty(rig.Temps.Effects);
    }
}
