using TF2.Descent.Rules.Skills;
using TF2.Descent.Rules.Spells;
using TF2.Descent.Server.Skills;
using TF2.Server.Projectiles;

using Xunit;

namespace TF2.Descent.Tests.Skills;

/// <summary>
/// Spells cast from the skill bar (R27, RU6 step 5): a spell the hero has read a tome of
/// sits in a bar slot as a skill does, and its key casts it through the spell rules (its
/// rank, its Smarts requirement, its mana and cooldown) and fires its effects through the
/// same binders; a spell never read is refused the bar, by the runtime and by the audit.
/// </summary>
public sealed class SpellCastTests
{
    private static SkillRig Reader(string spell, int tomes = 1)
    {
        var rig = new SkillRig();
        // A level 2 Soldier with his 5 points in Smarts: 5 + 5 meets rank 1's requirement of 10.
        var hero = rig.Join(level: 2);
        Assert.True(hero.Apply(s => rig.Heroes.Rules.Heroes.Spend(s, "smarts", 5).Sheet).Ok);
        for (int i = 0; i < tomes; i++)
            Assert.True(hero.Apply(s => rig.Heroes.Rules.Spells.ReadTome(s, spell).Sheet).Ok);
        return rig;
    }

    [Fact]
    public void A_read_spell_in_the_bar_casts_its_projectile_for_its_mana()
    {
        var rig = Reader("fireball");
        rig.Slot(1, "fireball");
        var hero = rig.Hero();
        hero.SetMana(100);
        double before = hero.Mana;

        var use = rig.Runtime.Press(SkillRig.Index, 1);

        Assert.Equal((SkillUseKind.Cast, "fireball"), (use.Kind, use.SkillId));
        Assert.Equal(8, use.ManaSpent, 6);   // spells.json fireball manaCost from 8
        Assert.Equal(before - 8, hero.Mana, 6);
        var shot = Assert.Single(rig.World.Spawned);
        Assert.Equal(TFProjectileEntityNames.Flare, shot.ClassName);   // a fire spell flies as a flare
        Assert.Equal(SkillHits.WeaponNameOf("fireball"), shot.WeaponName);
        var resolved = rig.Heroes.Rules.Spells.Resolve(hero.Sheet!, hero.Stats!, "fireball", 1);
        Assert.Equal(resolved.Effects[0]["damage"], shot.Damage, 3);
    }

    [Fact]
    public void A_cast_spell_waits_out_its_cooldown()
    {
        var rig = Reader("fireball");
        rig.Slot(1, "fireball");
        rig.Hero().SetMana(100);

        var first = rig.Runtime.Press(SkillRig.Index, 1);
        rig.Run(1);
        var again = rig.Runtime.Press(SkillRig.Index, 1);
        rig.RunSeconds(2);   // spells.json fireball cooldown 2
        var later = rig.Runtime.Press(SkillRig.Index, 1);

        Assert.Equal(SkillUseKind.Cast, first.Kind);
        Assert.Equal((SkillUseKind.Refused, CastRefusal.OnCooldown), (again.Kind, again.Refusal));
        Assert.Equal(SkillUseKind.Cast, later.Kind);
    }

    [Fact]
    public void A_spell_never_read_is_refused_a_slot()
    {
        var rig = new SkillRig();
        rig.Join();

        string? refused = rig.Runtime.Assign(SkillRig.Index, 1, "fireball");

        Assert.Equal("Fireball is not read", refused);
        Assert.Null(rig.Slots.In(SkillRig.Index, 1));
    }

    [Fact]
    public void The_audit_passes_a_read_spell_in_the_bar_and_fails_one_never_read()
    {
        var rig = Reader("fireball");
        var rules = rig.Heroes.Rules;
        var read = rig.Hero().Sheet!;
        var unread = read with { SpellRanks = read.SpellRanks.Remove("fireball") };

        Assert.True(rules.Heroes.Audit(rules.Heroes.WithSlot(read, 2, "fireball")).Ok);
        Assert.Equal("slot_unlearned", rules.Heroes.Audit(rules.Heroes.WithSlot(unread, 2, "fireball")).Rule);
    }

    [Fact]
    public void A_spells_hits_are_resisted_as_its_damage_type()
    {
        var rig = new SkillRig();

        Assert.Equal("shock", rig.Skills.DamageTypeOf("lightning_ball"));
        Assert.Equal(SpellRules.SpellClass, rig.Heroes.Rules.Spells.AsSkill("lightning_ball").Class);
    }
}
