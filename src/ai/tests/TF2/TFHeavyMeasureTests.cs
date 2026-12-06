using SourceSharp.Abi;
using SourceSharp.Ai.TF2;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using SourceSharp.Ai.Tests.Senses;
using SourceSharp.Server;
using TF2.Server.Combat;
using TF2.Server.Entities.Items;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// What the Heavy's round 2 measures read: the damage each player dealt by weapon (the Fat Scout's shotgun share), and his own
/// HUD's Steak lock.
/// </summary>
public sealed class TFHeavyMeasureTests
{
    private static readonly EntityHandle Bot = new(0x0001_0003u), Enemy = new(0x0001_0005u), Third = new(0x0001_0006u);

    private static TFHitRecord Hit(EntityHandle attacker, string weapon) => new(attacker, 30f, default, default, default, default, weapon, 1f);

    /// <summary>
    /// Hits on players are tallied by attacker and by the weapon the damage layer recorded for the hit; a hit whose record is
    /// another attacker's is unnamed, and a player's own blast on himself is not counted.
    /// </summary>
    [Fact]
    public void HitsAreTalliedByTheirAttackersWeapon()
    {
        var records = new TFDamageRecords();
        var tally = new TFWeaponDamageTally(records);
        records.Note(Enemy.EntryIndex, Hit(Bot, "tf_weapon_shotgun_hwg"), damager: true);
        tally.OnPlayerHurt(new PlayerHurt(Enemy, Bot, 40, 110));
        records.Note(Enemy.EntryIndex, Hit(Bot, "tf_weapon_minigun"), damager: true);
        tally.OnPlayerHurt(new PlayerHurt(Enemy, Bot, 9, 101));
        tally.OnPlayerHurt(new PlayerHurt(Enemy, Bot, 9, 92));
        records.Note(Third.EntryIndex, Hit(Enemy, "tf_weapon_scattergun"), damager: true);
        tally.OnPlayerHurt(new PlayerHurt(Third, Bot, 5, 120));
        tally.OnPlayerHurt(new PlayerHurt(Bot, Bot, 50, 150));
        Assert.Equal(new Dictionary<string, long> { ["tf_weapon_shotgun_hwg"] = 40, ["tf_weapon_minigun"] = 18, [TFWeaponDamageTally.Unnamed] = 5 },
                     tally.Of(Bot.EntryIndex));
        Assert.Empty(tally.Of(Enemy.EntryIndex));
    }

    /// <summary>A Heavy's HUD shows the Steak's melee lock as 1 while TF_COND_CANNOT_SWITCH_FROM_MELEE is on him, and 0 when not.</summary>
    [Fact]
    public void TheHeavysHudShowsTheSteaksLock()
    {
        float Lock(bool locked)
        {
            ITFMapPlayers people = FakeEngine.Of<ITFMapPlayers>((m, a) => m.Name switch
            {
                "InCond" => locked && (EntityHandle)a[0]! == Bot && (TFCond)a[1]! == TFCond.CannotSwitchFromMelee,
                "MaxHealth" => 300,
                _ => throw FakeEngine.Unasked(m),
            });
            var into = new List<TFMeter>();
            new TFHeavyMeters(people).Read(Bot, TFClass.HeavyWeapons, into);
            return into.Single(m => m.Name == TFHeavyMeters.SteakLock).Value;
        }

        Assert.Equal((1f, 0f), (Lock(true), Lock(false)));
    }
}
