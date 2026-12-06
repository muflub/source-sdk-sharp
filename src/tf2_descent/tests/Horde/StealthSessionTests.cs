using TF2.Descent.Server.Hero;
using TF2.Descent.Server.Horde.Session;

using Xunit;

using static TF2.Descent.Tests.Horde.HordeFixtures;

namespace TF2.Descent.Tests.Horde;

/// <summary>
/// The Stealth spell in robot sight (plan_descent_logic §8.6, 2026-12-05): the server's horde
/// hands a hero that <c>IHeroVisibility.Unseen</c> names to the brains veiled as the respawn
/// grace's <c>Hidden</c>, so the robot that held him in plain sight loses him at once, as
/// stock's bots ignore a stealthed enemy (tf_bot_vision.cpp:281-288).
/// </summary>
public sealed class StealthSessionTests
{
    private const float Distance = 240f;

    private sealed class Rig
    {
        public Rig()
        {
            HordeSession? session = null;
            Clock = new RigClock(null);
            Horde = new ServerHordeRig(null, brains: r =>
            {
                session = new HordeSession(new RecordingMotion(), new CountingActions(), r.SightWorld, r.Heroes, new RigRules(), Clock,
                                           new NoLandings(), new HordeWorkers(), DeclaredConVars.Holding<HordeAiSyncConVar>("1"),
                                           DeclaredConVars.Holding<HordeAiThreadsConVar>("1"), DeclaredConVars.Fresh<HordeAiRecordConVar>(),
                                           new RigMod(Path.GetTempPath()), r.Log, new RigAttackWorld(), r.Nav(clock: Clock), r.Motion,
                                           new RespawnGraces(), Visibility);
                return session;
            });
            Clock.Rig = Horde;
            Session = session!;
            var (_, body) = Horde.Lent("soldier");
            Body = body.Index;
            Horde.Heroes.Put(Horde.Level, Centre(0) + At(0, Distance));
            Horde.Tick();
        }

        public ServerHordeRig Horde { get; }
        public HordeSession Session { get; }
        public RigClock Clock { get; }
        public RigVisibility Visibility { get; } = new();
        public int Body { get; }
        public bool Sees => Session.Brains!.Vision.Holds(Body, 0);
    }

    [Fact]
    public void A_robot_that_sees_the_hero_loses_him_once_he_is_stealthed()
    {
        var rig = new Rig();
        rig.Horde.Tick(120);
        bool before = rig.Sees;

        rig.Visibility.Stealthed = true;
        rig.Horde.Tick(2);

        Assert.Equal((true, false), (before, rig.Sees));
    }

    [Fact]
    public void The_robot_sees_him_again_when_the_stealth_ends()
    {
        var rig = new Rig();
        rig.Visibility.Stealthed = true;
        rig.Horde.Tick(120);
        bool stealthed = rig.Sees;

        rig.Visibility.Stealthed = false;
        rig.Horde.Tick(120);

        Assert.Equal((false, true), (stealthed, rig.Sees));
    }
}
