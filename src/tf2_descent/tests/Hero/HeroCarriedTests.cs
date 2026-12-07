using SourceSharp.Abi;
using TF2.Descent.Server.Hero;
using Xunit;

namespace TF2.Descent.Tests.Hero;

/// <summary>
/// A hot reload carries the player (plan_descent_logic L35): the reloaded build's hero takes him
/// up over the hero entity the build before made, so his HUD, belt and skills have a hero again,
/// rather than none until his next activation (the user's empty belt, 2026-12-06).
/// </summary>
public sealed class HeroCarriedTests
{
    [Fact]
    public void A_carried_player_is_a_hero_again_over_his_own_hero_entity_with_his_mana()
    {
        var rig = new HeroRig();
        var before = rig.Join()!;
        Assert.True(before.TrySpendMana(4));
        double mana = before.Mana;

        var (composites, heroes) = rig.Reloaded();
        ((IClientLifecycle)composites).OnClientCarried(HeroRig.Index);

        var after = heroes.Of(HeroRig.Index);
        Assert.NotNull(after);
        Assert.NotSame(before, after);
        Assert.Same(before.State, after!.State);       // the same hero entity, read through its net state
        Assert.Equal(1, rig.Created);                    // no second hero entity
        Assert.Equal(Math.Floor(mana), Math.Floor(after.Mana));
        Assert.Equal(before.Sheet, after.Sheet);
    }

    [Fact]
    public void A_reloaded_build_holds_each_sheet_with_what_it_earned_since_its_checkpoint()
    {
        var rig = new HeroRig();
        var hero = rig.Join()!;
        Assert.True(hero.Apply(s => rig.AtLevel(s, 4)).Ok);
        rig.Sheets.RecordEarned(HeroRig.Index, 120, new Dictionary<string, int> { ["scout"] = 2 });
        var after = new HeroSheets(rig.Rules, rig.Host, rig.Players, rig.Log);

        TF2.Descent.Tests.Reload.CarryRig.Carry(rig.Sheets, after);

        Assert.Equal(rig.Rules.SheetCodec.Write(rig.Sheets.Of(HeroRig.Index)!).Data, rig.Rules.SheetCodec.Write(after.Of(HeroRig.Index)!).Data);
        Assert.Equal(4, after.Of(HeroRig.Index)!.Level);
        Assert.Equal(120, after.Pending(HeroRig.Index).XpEarned);
        Assert.Equal(rig.Sheets.Pending(HeroRig.Index).Kills, after.Pending(HeroRig.Index).Kills);
        Assert.Equal(rig.Sheets.Revision, after.Revision);
    }

    [Fact]
    public void A_reloaded_build_with_no_sheets_carried_makes_a_new_hero()
    {
        // The negative control: without the carry the reloaded build's sheet is a level 1 hero, not the one played.
        var rig = new HeroRig();
        Assert.True(rig.Join()!.Apply(s => rig.AtLevel(s, 4)).Ok);
        var after = new HeroSheets(rig.Rules, rig.Host, rig.Players, rig.Log);

        Assert.Equal(1, after.Of(HeroRig.Index)!.Level);
    }

    [Fact]
    public void A_carried_player_with_no_hero_entity_waits_for_his_next_activation()
    {
        var rig = new HeroRig();

        var (composites, heroes) = rig.Reloaded();
        ((IClientLifecycle)composites).OnClientCarried(HeroRig.Index);

        Assert.Null(heroes.Of(HeroRig.Index));
        Assert.Equal(0, rig.Created);
        Assert.Contains(rig.Log.Lines, l => l.Text.Contains($"player {HeroRig.Index} was carried across the reload with no"));
    }
}
