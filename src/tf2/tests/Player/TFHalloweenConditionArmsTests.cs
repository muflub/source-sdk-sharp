using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Server.Player;
using TF2.Shared;
using TF2.Shared.Conditions;
using TF2.Shared.Econ;
using TF2.Tests.Weapons;

using Xunit;

namespace TF2.Tests.Player;

/// <summary>
/// The spellbook's two self conditions' server arms (<see cref="TFHalloweenConditionArms"/>) through the condition
/// writer: <c>OnAddHalloweenTiny</c> / <c>OnRemoveHalloweenTiny</c> (tf_player_shared.cpp:5289-5296, :5399-5448) and
/// <c>OnAddHalloweenSpeedBoost</c> / <c>OnRemoveHalloweenSpeedBoost</c> (:5208-5229).
/// </summary>
public sealed class TFHalloweenConditionArmsTests
{
    private static readonly Vector Standing = new(100f, 200f, 0f);

    private sealed class LateHooks : IHooks<ITFConditionHook>
    {
        public List<ITFConditionHook> Hooks { get; } = [];
        public IReadOnlyList<ITFConditionHook> All => Hooks;
        public void Each(string what, Action<ITFConditionHook> call) { foreach (var h in Hooks) call(h); }
    }

    private sealed record Wired(PlayerRig Rig, TFPlayerConditions Conditions, FakeOwners Owners);

    /// <summary>A joined player with a manager the attribute list writes to, the arms in the condition chain, the hull clear everywhere.</summary>
    private static Wired Wire()
    {
        var rig = new PlayerRig();
        rig.Extra.Add(new TFPlayerAttributes(rig.Carriers, rig.Items, rig.Schema, rig.Engine));
        var hooks = new LateHooks();
        var conditions = new TFPlayerConditions(rig.Carriers, rig.Engine, hooks, rig.Engine);
        var owners = new FakeOwners();
        hooks.Hooks.Add(new TFHalloweenConditionArms(conditions, rig.Carriers, rig.Engine, rig.Engine, rig.Engine, rig.Engine,
                                                     rig.Engine, owners));
        rig.Join();
        rig.Items.SetManager(PlayerRig.Index, new AttributeContainer());
        rig.Engine.Returns("Entities.GetOrigin", Standing);
        rig.Engine.Returns("Entities.GetAngles", new Vector(0f, 90f, 0f));
        Clear(rig, _ => true);
        return new Wired(rig, conditions, owners);
    }

    /// <summary>Every hull trace answers clear where <paramref name="clear"/> says so of its end, else starts solid in the world.</summary>
    private static void Clear(PlayerRig rig, Func<Vector, bool> clear) =>
        rig.Engine.ReturnsEachCall("WorldQuery.EntityTraceHull", () =>
        {
            Vector end = rig.Engine.Calls[^1].ArgAs<Vector>(2);
            return clear(end)
                ? new EntityHullTrace(end, false, false, EntityHandle.None, 1f)
                : new EntityHullTrace(end, true, true, EntityHandle.None, 0f);
        });

    private static float Walked(PlayerRig rig, string hookClass) =>
        new AttributeHooks().Float(1f, hookClass, rig.Items.ManagerOf(PlayerRig.Index));

    private static float LastScale(PlayerRig rig)
    {
        var call = rig.Engine.Last("EntityRender.SetModelScale")!.Value;
        Assert.Equal(PlayerRig.Player, call.ArgAs<EntityHandle>(0));
        return call.ArgAs<float>(1);
    }

    //-------------------------------------------------------------------------
    // TF_COND_HALLOWEEN_TINY
    //-------------------------------------------------------------------------

    [Fact]
    public void A_tiny_player_is_set_to_half_scale()
    {
        var w = Wire();

        w.Conditions.Add(PlayerRig.Player, TFCond.HalloweenTiny, 20f);

        Assert.Equal(0.5f, LastScale(w.Rig));   // SetModelScale( 0.5f ), :5292
    }

    [Fact]
    public void A_tiny_players_end_sets_him_back_to_full_scale()
    {
        var w = Wire();
        w.Conditions.Add(PlayerRig.Player, TFCond.HalloweenTiny, 20f);

        w.Conditions.Remove(PlayerRig.Player, TFCond.HalloweenTiny);

        Assert.Equal(1f, LastScale(w.Rig));     // :5402
    }

    [Fact]
    public void A_tiny_player_carries_the_voice_pitch_and_the_head_scale()
    {
        var w = Wire();

        w.Conditions.Add(PlayerRig.Player, TFCond.HalloweenTiny, 20f);

        Assert.Equal((1.3f, 3f), (Walked(w.Rig, "voice_pitch_scale"), Walked(w.Rig, "head_scale")));   // :5293-5294
    }

    [Fact]
    public void A_tiny_players_end_takes_the_voice_pitch_and_the_head_scale_off()
    {
        var w = Wire();
        w.Conditions.Add(PlayerRig.Player, TFCond.HalloweenTiny, 20f);

        w.Conditions.Remove(PlayerRig.Player, TFCond.HalloweenTiny);

        Assert.Equal((1f, 1f), (Walked(w.Rig, "voice_pitch_scale"), Walked(w.Rig, "head_scale")));      // :5404-5405
    }

    [Fact]
    public void A_full_size_that_fits_where_he_stands_leaves_him_there()
    {
        var w = Wire();
        w.Conditions.Add(PlayerRig.Player, TFCond.HalloweenTiny, 20f);

        w.Conditions.Remove(PlayerRig.Player, TFCond.HalloweenTiny);

        var trace = Assert.Single(w.Rig.Engine.AllOf("WorldQuery.EntityTraceHull"));
        Assert.Equal((Standing, Standing), (trace.ArgAs<Vector>(1), trace.ArgAs<Vector>(2)));   // :5413
        Assert.Equal(0, w.Rig.Engine.CountOf("Entities.Teleport"));
    }

    [Fact]
    public void A_stuck_full_size_is_moved_to_the_first_offset_that_fits_his_angles_kept()
    {
        // Stuck where he stands and at the first diagonal; the second, (-32, -32, 10), is clear (:5420-5437).
        var w = Wire();
        w.Conditions.Add(PlayerRig.Player, TFCond.HalloweenTiny, 20f);
        Vector second = Standing + new Vector(-32f, -32f, 10f);
        Clear(w.Rig, end => end.Equals(second));

        w.Conditions.Remove(PlayerRig.Player, TFCond.HalloweenTiny);

        var teleport = Assert.Single(w.Rig.Engine.AllOf("Entities.Teleport"));
        Assert.Equal(second, teleport.ArgAs<Vector>(1));
        Assert.Equal(new Vector(0f, 90f, 0f), teleport.ArgAs<Vector?>(2));
        Assert.Equal(0, w.Rig.Engine.CountOf("Damage.Apply"));
    }

    [Fact]
    public void A_full_size_that_fits_nowhere_kills_him()
    {
        var w = Wire();
        w.Conditions.Add(PlayerRig.Player, TFCond.HalloweenTiny, 20f);
        Clear(w.Rig, _ => false);

        w.Conditions.Remove(PlayerRig.Player, TFCond.HalloweenTiny);

        // Where he stands and stock's six offsets were all tried (:5429-5446), then CommitSuicide.
        Assert.Equal(7, w.Rig.Engine.CountOf("WorldQuery.EntityTraceHull"));
        var kill = Assert.Single(w.Rig.Engine.AllOf("Damage.Apply"));
        Assert.Equal(PlayerRig.Player, kill.ArgAs<EntityHandle>(0));
        Assert.Equal(PlayerSelfCommand.SuicideDamage, kill.ArgAs<float>(2));
        Assert.Equal(0, w.Rig.Engine.CountOf("Entities.Teleport"));
    }

    [Fact]
    public void A_teammate_in_the_way_is_passed()
    {
        // CTraceFilterIgnoreTeammates (:5412): the only thing in the full hull is a teammate, so he stays.
        var w = Wire();
        w.Conditions.Add(PlayerRig.Player, TFCond.HalloweenTiny, 20f);
        var mate = new EntityHandle(0x0001_0000u | 4);
        w.Rig.Engine.Returns("WorldQuery.EntityTraceHull", new EntityHullTrace(Standing, true, false, mate, 0f));
        w.Rig.Engine.Returns("Entities.IsPlayer", true);

        w.Conditions.Remove(PlayerRig.Player, TFCond.HalloweenTiny);

        Assert.Equal(1, w.Rig.Engine.CountOf("WorldQuery.EntityTraceHull"));
        Assert.Equal((0, 0), (w.Rig.Engine.CountOf("Entities.Teleport"), w.Rig.Engine.CountOf("Damage.Apply")));
    }

    [Fact]
    public void A_ducking_player_is_unstuck_in_the_duck_hull()
    {
        var w = Wire();
        w.Owners.Ducking = true;
        w.Conditions.Add(PlayerRig.Player, TFCond.HalloweenTiny, 20f);

        w.Conditions.Remove(PlayerRig.Player, TFCond.HalloweenTiny);

        // VEC_DUCK_HULL_MAX (:5410): 62 tall, not the standing 82.
        Assert.Equal(new Vector(24f, 24f, 62f), Assert.Single(w.Rig.Engine.AllOf("WorldQuery.EntityTraceHull")).ArgAs<Vector>(4));
    }

    //-------------------------------------------------------------------------
    // TF_COND_HALLOWEEN_SPEED_BOOST
    //-------------------------------------------------------------------------

    [Fact]
    public void The_halloween_speed_boost_brings_the_speed_boost()
    {
        var w = Wire();

        w.Conditions.Add(PlayerRig.Player, TFCond.HalloweenSpeedBoost, 20f);

        Assert.True(w.Conditions.InCond(PlayerRig.Player, TFCond.SpeedBoost));   // :5211
    }

    [Fact]
    public void The_halloween_speed_boosts_end_takes_the_speed_boost()
    {
        var w = Wire();
        w.Conditions.Add(PlayerRig.Player, TFCond.HalloweenSpeedBoost, 20f);

        w.Conditions.Remove(PlayerRig.Player, TFCond.HalloweenSpeedBoost);

        Assert.False(w.Conditions.InCond(PlayerRig.Player, TFCond.SpeedBoost));  // :5225
    }

    [Fact]
    public void The_halloween_speed_boost_halves_reloads_and_shot_delays_and_raises_the_jump_by_half()
    {
        var w = Wire();

        w.Conditions.Add(PlayerRig.Player, TFCond.HalloweenSpeedBoost, 20f);

        Assert.Equal((0.5f, 0.5f, 1.5f), (Walked(w.Rig, "hwn_mult_reload_time"), Walked(w.Rig, "hwn_mult_postfiredelay"),
                                         Walked(w.Rig, "mod_jump_height")));   // :5212-5214
    }

    [Fact]
    public void The_halloween_speed_boosts_end_takes_its_attributes_off()
    {
        var w = Wire();
        w.Conditions.Add(PlayerRig.Player, TFCond.HalloweenSpeedBoost, 20f);

        w.Conditions.Remove(PlayerRig.Player, TFCond.HalloweenSpeedBoost);

        Assert.Equal((1f, 1f, 1f), (Walked(w.Rig, "hwn_mult_reload_time"), Walked(w.Rig, "hwn_mult_postfiredelay"),
                                   Walked(w.Rig, "mod_jump_height")));   // :5226-5228
    }
}
