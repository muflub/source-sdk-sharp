using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Server.Combat;
using TF2.Server.Player;
using TF2.Shared;
using TF2.Shared.Combat;
using TF2.Shared.Econ;

using Xunit;

namespace TF2.Tests.Combat;

/// <summary>
/// The environmental death's credit (<c>CTFPlayer::Event_Killed</c>, tf_player.cpp:12512-12538): a death by a brush
/// entity or the world goes to the victim's last enemy damager (a Pyro who pushed him there) within 5 s.
/// </summary>
public class TFEnvironmentalDeathCreditFacts
{
    private static readonly EntityHandle Pit = new(0x0002_0040u);

    /// <summary>The rig with every player handle its own index's, the pit a valid non-player brush entity.</summary>
    private static CombatRig Rig(string pitModel = "*7")
    {
        var rig = new CombatRig();
        rig.Engine.ReturnsEachCall("Players.GetHandle", () => rig.Engine.Calls[^1].ArgAs<int>(0) switch
        {
            int i when i == CombatRig.Attacker.EntryIndex => CombatRig.Attacker,
            int i when i == CombatRig.Victim.EntryIndex => CombatRig.Victim,
            _ => EntityHandle.None,
        });
        rig.Engine.ReturnsEachCall("Entities.IsValid", () => true);
        rig.Engine.ReturnsEachCall("Entities.IsPlayer", () => rig.Engine.Calls[^1].ArgAs<EntityHandle>(0) != Pit);
        rig.Engine.Returns("EntityRender.GetModelName", pitModel);
        return rig;
    }

    [Fact]
    public void A_pit_death_after_a_push_is_the_pushers()
    {
        var rig = Rig();
        rig.Records.NoteDamager(CombatRig.Victim.EntryIndex, CombatRig.Attacker, rig.Clock.Now - 2f);

        EntityHandle credited = rig.Environment.Credit(CombatRig.Victim, Pit);

        Assert.Equal(CombatRig.Attacker, credited);
        Assert.True(rig.Environment.Credited(CombatRig.Victim.EntryIndex));
    }

    [Fact]
    public void A_fall_death_after_a_push_is_the_pushers()
    {
        var rig = Rig();
        rig.Records.NoteDamager(CombatRig.Victim.EntryIndex, CombatRig.Attacker, rig.Clock.Now - 1f);

        Assert.Equal(CombatRig.Attacker, rig.Environment.Credit(CombatRig.Victim, EntityHandle.None));
    }

    [Fact]
    public void A_push_over_five_seconds_old_earns_nothing()
    {
        var rig = Rig();
        rig.Records.NoteDamager(CombatRig.Victim.EntryIndex, CombatRig.Attacker, rig.Clock.Now - 5.5f);

        Assert.Equal(Pit, rig.Environment.Credit(CombatRig.Victim, Pit));
        Assert.False(rig.Environment.Credited(CombatRig.Victim.EntryIndex));
    }

    [Fact]
    public void A_death_by_a_prop_is_not_environmental()
    {
        var rig = Rig(pitModel: "models/props_gameplay/barrel.mdl");
        rig.Records.NoteDamager(CombatRig.Victim.EntryIndex, CombatRig.Attacker, rig.Clock.Now - 1f);

        Assert.Equal(Pit, rig.Environment.Credit(CombatRig.Victim, Pit));
    }

    [Fact]
    public void A_kill_by_a_player_keeps_its_killer()
    {
        var rig = Rig();
        rig.Records.NoteDamager(CombatRig.Victim.EntryIndex, CombatRig.Attacker, rig.Clock.Now - 1f);

        Assert.Equal(CombatRig.Third, rig.Environment.Credit(CombatRig.Victim, CombatRig.Third));
    }

    [Fact]
    public void A_hazard_under_an_open_blast_is_not_its_own_inflictor()
    {
        var rig = Rig();
        rig.Records.NoteDamager(CombatRig.Victim.EntryIndex, CombatRig.Attacker, rig.Clock.Now - 1f);

        using (rig.Inflictors.Push(new EntityHandle(0x0003_0011u), default))
            Assert.Equal(Pit, rig.Environment.Credit(CombatRig.Victim, Pit));
    }

    [Fact]
    public void The_next_death_forgets_the_last_credit()
    {
        var rig = Rig();
        rig.Records.NoteDamager(CombatRig.Victim.EntryIndex, CombatRig.Attacker, rig.Clock.Now - 1f);
        rig.Environment.Credit(CombatRig.Victim, Pit);

        rig.Environment.Credit(CombatRig.Victim, CombatRig.Third);

        Assert.False(rig.Environment.Credited(CombatRig.Victim.EntryIndex));
    }

    [Fact]
    public void The_notice_of_a_credited_pit_death_names_the_pusher_and_no_weapon()
    {
        var rig = new CombatRig();
        rig.Engine.ReturnsEachCall("Players.GetHandle", () =>
            new EntityHandle((uint)(0x0001_0000u + (uint)rig.Engine.Calls[^1].ArgAs<int>(0))));
        rig.Engine.ReturnsEachCall("Entities.IsValid", () => true);
        rig.Engine.ReturnsEachCall("Entities.IsPlayer", () => rig.Engine.Calls[^1].ArgAs<EntityHandle>(0) != Pit);
        rig.Engine.Returns("EntityRender.GetModelName", "*7");
        rig.Records.NoteDamager(CombatRig.Victim.EntryIndex, CombatRig.Attacker, rig.Clock.Now - 1f);
        rig.Records.Note(CombatRig.Victim.EntryIndex,
                         new TFHitRecord(Pit, 1000f, DamageType.Generic, TFCritType.None, TFDamageCustom.TriggerHurt, TFWeaponId.None, "", rig.Clock.Now),
                         damager: false);
        EntityHandle credited = rig.Environment.Credit(CombatRig.Victim, Pit);
        var notice = new TFDeathNotice(rig.Engine, rig.Engine, rig.Records, rig.Clock, rig.Carriers, rig.Level,
                                       new TFDominations(rig.Carriers), rig.Owners, new AttributeHooks(),
                                       rig.Healing, rig.Conditions, rig.Entities, rig.Stats, rig.Environment);
        var fields = new TFDeathNoticeTests.Fields();

        // The core hands the notice the credited attacker, its own inflictor (no blast was open).
        notice.Fill(new DeathNoticeFacts(CombatRig.Victim, credited, credited, credited, "tf_weapon_flamethrower"), fields);

        Assert.Equal(100 + CombatRig.Attacker.EntryIndex, fields.Set["attacker"]);
        Assert.Equal((int)TFDamageCustom.Suicide, fields.Set["customkill"]);
        Assert.Equal("world", fields.Set["weapon"]);
        Assert.Equal(-1, fields.Set["inflictor_entindex"]);
        Assert.Equal((int)DamageType.Generic, fields.Set["damagebits"]);
    }

    /// <summary>The TF credit is ordered in TF2's band: the core's chain takes one hook to an order, so an unordered second mod composes.</summary>
    [Fact]
    public void The_credit_hook_is_ordered_in_tf2s_band()
        => Assert.InRange(new CombatRig().Environment.HookOrder, 999_000, 999_999);

    private static TFDeathNotice NoticeOver(CombatRig rig)
        => new(rig.Engine, rig.Engine, rig.Records, rig.Clock, rig.Carriers, rig.Level,
               new TFDominations(rig.Carriers), rig.Owners, new AttributeHooks(),
               rig.Healing, rig.Conditions, rig.Entities, rig.Stats, rig.Environment);

    private static CombatRig NoticeRig()
    {
        var rig = new CombatRig();
        rig.Engine.ReturnsEachCall("Players.GetHandle", () =>
            new EntityHandle((uint)(0x0001_0000u + (uint)rig.Engine.Calls[^1].ArgAs<int>(0))));
        rig.Engine.ReturnsEachCall("Entities.IsValid", () => true);
        rig.Engine.ReturnsEachCall("Entities.IsPlayer", () => rig.Engine.Calls[^1].ArgAs<EntityHandle>(0) != Pit);
        rig.Engine.Returns("EntityRender.GetModelName", "*7");
        return rig;
    }

    /// <summary>
    /// The notice reads the credit once: a later notice for the same player that asked no credit (a Spy's feigned death
    /// under a rocket, TFSpy's own notice) keeps its rocket's custom kind, not the fall's suicide.
    /// </summary>
    [Fact]
    public void A_later_feigned_notice_is_not_read_as_the_credited_fall()
    {
        var rig = NoticeRig();
        rig.Records.NoteDamager(CombatRig.Victim.EntryIndex, CombatRig.Attacker, rig.Clock.Now - 1f);
        EntityHandle credited = rig.Environment.Credit(CombatRig.Victim, Pit);
        TFDeathNotice notice = NoticeOver(rig);
        notice.Fill(new DeathNoticeFacts(CombatRig.Victim, credited, credited, credited, ""), new TFDeathNoticeTests.Fields());

        rig.Records.Note(CombatRig.Victim.EntryIndex,
                         new TFHitRecord(CombatRig.Attacker, 90f, DamageType.Blast, TFCritType.None, TFDamageCustom.None,
                                         TFWeaponId.Rocketlauncher, "tf_weapon_rocketlauncher", rig.Clock.Now), damager: true);
        var feigned = new TFDeathNoticeTests.Fields();
        notice.Fill(new DeathNoticeFacts(CombatRig.Victim, CombatRig.Attacker, CombatRig.Attacker, CombatRig.Attacker,
                                         "tf_weapon_rocketlauncher"), feigned);

        Assert.Equal((int)TFDamageCustom.None, feigned.Set["customkill"]);
        Assert.NotEqual("world", feigned.Set["weapon"]);
    }

    /// <summary>
    /// A credited fall has no second-damager assister: stock's history holds the hazard first, so its second entry is the
    /// credited pusher himself (tf_gamerules.cpp:12720-12724). An enemy who hit the victim before the push assists nothing.
    /// </summary>
    [Fact]
    public void A_credited_fall_has_no_assister()
    {
        var rig = NoticeRig();
        rig.Records.NoteDamager(CombatRig.Victim.EntryIndex, CombatRig.Third, rig.Clock.Now - 2f);
        rig.Records.NoteDamager(CombatRig.Victim.EntryIndex, CombatRig.Attacker, rig.Clock.Now - 1f);
        EntityHandle credited = rig.Environment.Credit(CombatRig.Victim, Pit);
        var fields = new TFDeathNoticeTests.Fields();

        NoticeOver(rig).Fill(new DeathNoticeFacts(CombatRig.Victim, credited, credited, credited, ""), fields);

        Assert.Equal(100 + CombatRig.Attacker.EntryIndex, fields.Set["attacker"]);
        Assert.Equal(-1, fields.Set["assister"]);
    }
}
