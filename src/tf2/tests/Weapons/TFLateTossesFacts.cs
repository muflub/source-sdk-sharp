using SourceSharp.Abi;
using SourceSharp.Shared;
using SourceSharp.Tests;
using TF2.Server.Weapons;
using TF2.Shared;
using TF2.Tests.Entities;
using Xunit;

namespace TF2.Tests.Weapons;

/// <summary>
/// The jar's toss after its weapon left the hands (<see cref="TFLateTosses"/>; stock's
/// <c>TossJarThink</c>, tf_weapon_jar.cpp:136, :163-196, which neither a switch nor a death cancels):
/// launched by the first frame at or after its time, on a context of that time, for its owner.
/// </summary>
public sealed class TFLateTossesFacts
{
    private sealed class Launches : ITFProjectileEffects
    {
        public readonly List<(string Weapon, float Now, int Owner, bool Crit)> Calls = new();

        public void Projectile(in WeaponAttackContext attack, TFWeaponScript script, ShotDamage shot, float charge)
            => Calls.Add((script.Name, attack.Now, attack.Command.OwnerIndex, shot.Critical));

        public void Detonate(in WeaponAttackContext attack, TFWeaponScript script) { }

        public void ShockAttack(in WeaponAttackContext attack, TFWeaponScript script) { }
    }

    private static readonly TFWeaponScript Jar = new TFWeaponScripts(new RecordingLog(), WeaponFixtures.WithExtras(WeaponFixtures.ShippedWithClasses()))
                                                     .Get("tf_weapon_jar") ?? throw new InvalidOperationException("no jar script");

    private static readonly EntityHandle Thrower = new(0x0002_0000u | 3u), Successor = new(0x0003_0000u | 3u);

    private static WeaponAttackContext Owned(int owner, float now, IWeaponArms? arms = null)
        => new() { Now = now, Command = new WeaponCommand(0, 0, owner), Arms = arms! };

    /// <summary>A slot whose player is <see cref="Thrower"/> until a fact changes it.</summary>
    private static RecordingEngine Slot() => new RecordingEngine().Returns("Players.GetHandle", Thrower);

    [Fact]
    public void A_handed_toss_launches_at_its_time_not_before()
    {
        var launches = new Launches();
        var clock = new FakeClock();
        var tosses = new TFLateTosses(launches, clock, Slot());

        tosses.TossLater(Owned(3, 10.05f), Jar, new ShotDamage(0f, Critical: true), 10.1f);
        tosses.Run(10.08f);
        Assert.Empty(launches.Calls);

        tosses.Run(10.11f);
        Assert.Equal([("tf_weapon_jar", 10.11f, 3, true)], launches.Calls);
        Assert.Equal(0, tosses.Count);

        tosses.Run(10.5f);
        Assert.Single(launches.Calls);
    }

    [Fact]
    public void A_levels_waiting_tosses_end_with_it()
    {
        var launches = new Launches();
        var tosses = new TFLateTosses(launches, new FakeClock(), Slot());
        tosses.TossLater(Owned(3, 10.05f), Jar, default, 10.1f);

        ((IGameLifecycle)tosses).OnLevelShutdown();
        tosses.Run(20f);

        Assert.Empty(launches.Calls);
    }

    /// <summary>
    /// The thrower gone from the slot by the toss's time (an empty slot), or the slot another
    /// player's (a new serial): nothing is launched, stock's GetTFPlayerOwner() refusal (:165-167).
    /// The control: the same player still there, though dead, is launched for.
    /// </summary>
    [Fact]
    public void A_toss_whose_thrower_left_the_slot_is_not_launched()
    {
        foreach (EntityHandle then in new[] { EntityHandle.None, Successor })
        {
            var launches = new Launches();
            var slot = Slot();
            var tosses = new TFLateTosses(launches, new FakeClock(), slot);
            tosses.TossLater(Owned(3, 10.05f), Jar, default, 10.1f);
            slot.Returns("Players.GetHandle", then);
            tosses.Run(10.2f);
            Assert.Empty(launches.Calls);
            Assert.Equal(0, tosses.Count);
        }

        var kept = new Launches();
        var still = new TFLateTosses(kept, new FakeClock(), Slot());
        still.TossLater(Owned(3, 10.05f), Jar, default, 10.1f);
        still.Run(10.2f);
        Assert.Single(kept.Calls);
    }

    /// <summary>
    /// The shot's sound plays at the launch, through the carrier's arms the toss was handed with
    /// (stock's TossJarThink plays it, :172), not at the hand-off: none before the time, one at it.
    /// </summary>
    [Fact]
    public void The_handed_tosss_sound_plays_at_the_launch()
    {
        var arms = new RecordingArms();
        var tosses = new TFLateTosses(new Launches(), new FakeClock(), Slot());
        tosses.TossLater(Owned(3, 10.05f, arms), Jar, new ShotDamage(0f, Critical: true), 10.1f);

        tosses.Run(10.08f);
        Assert.Empty(arms.Sounds);
        tosses.Run(10.1f);

        // The shipped jar scripts sound only the crit ("burst"); a critical toss plays it.
        Assert.Equal(["Weapon_Machete.MissCrit"], arms.Sounds);
    }

    /// <summary>The frame drives the clock: OnThink launches what is due by the game's clock, on a context of that time.</summary>
    [Fact]
    public void The_frame_launches_what_is_due_by_the_game_clock()
    {
        var launches = new Launches();
        var clock = new FakeClock { Now = 10.05f };
        var tosses = new TFLateTosses(launches, clock, Slot());
        tosses.TossLater(Owned(3, 10.05f), Jar, default, 10.1f);

        ((IFrameLifecycle)tosses).OnThink(0.015f);
        Assert.Empty(launches.Calls);
        clock.Now = 10.2f;
        ((IFrameLifecycle)tosses).OnThink(0.015f);

        Assert.Equal(10.2f, Assert.Single(launches.Calls).Now);
    }
}
