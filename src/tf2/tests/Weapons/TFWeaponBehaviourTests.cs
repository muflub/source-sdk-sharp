using SourceSharp.Abi;
using SourceSharp.Shared;
using SourceSharp.Tests;

using TF2.Server.Medigun;
using TF2.Server.Weapons;
using TF2.Shared;
using TF2.Shared.Conditions;
using TF2.Shared.Econ;
using TF2.Shared.Player;

using Xunit;

namespace TF2.Tests.Weapons;

/// <summary>
/// <see cref="TFWeaponBehaviour"/> and its <see cref="ITFWeaponHook"/> chain,
/// driven through the core machine over the shipped scripts.
/// </summary>
public sealed class TFWeaponBehaviourTests
{
    private const int Attack = (int)InputButtons.Attack;
    private const string Scattergun = "tf_weapon_scattergun";
    private const string Pistol = "tf_weapon_pistol";

    private sealed class Hook(int order, Func<int, int>? clip = null, Func<float, float>? interval = null,
                              Func<float, float>? damage = null, Func<float, float>? reload = null,
                              bool fire = true) : ITFWeaponHook
    {
        public int Asked;
        public int HookOrder => order;
        public int ModifyClip(in TFWeaponHookContext weapon, int c) => clip is null ? c : clip(c);
        public float ModifyInterval(in TFWeaponHookContext weapon, float i) => interval is null ? i : interval(i);
        public float ModifyDamage(in TFWeaponHookContext weapon, float d) => damage is null ? d : damage(d);
        public float ModifyReloadTime(in TFWeaponHookContext weapon, float d) => reload is null ? d : reload(d);
        public bool BeforeFire(in TFWeaponHookContext weapon, in WeaponAttackContext attack) { Asked++; return fire; }
    }

    private sealed class Throws(int order) : ITFWeaponHook
    {
        public int HookOrder => order;
        public float ModifyDamage(in TFWeaponHookContext weapon, float d) => throw new InvalidOperationException("boom");
    }

    //-------------------------------------------------------------------------
    // The chain
    //-------------------------------------------------------------------------

    [Fact]
    public void The_chain_asks_tf2s_hooks_before_a_later_layers_whatever_their_order()
    {
        var attributes = new TFAttributeWeaponHook(new AttributeHooks());
        var boost = new TFCritBoostHook();
        var late = new Hook(order: 2);
        var early = new Hook(order: 1);

        var chain = TFWeaponHookChain.Of(late, boost, early, attributes);

        // TF2's layer (TF2.Server here) first, by its orders; then this
        // assembly's (TF2.Tests), by theirs — the test hooks' orders are lower.
        Assert.Equal(new ITFWeaponHook[] { attributes, boost, early, late }, chain.All);
    }

    [Fact]
    public void A_layer_is_the_assembly_name_without_its_side()
    {
        Assert.Equal("TF2", TFWeaponHookChain.Layer(typeof(TFWeaponBehaviour).Assembly));
        Assert.Equal("TF2.Tests", TFWeaponHookChain.Layer(typeof(TFWeaponBehaviourTests).Assembly));
    }

    [Fact]
    public void The_chain_folds_each_value_through_every_hook_in_order()
    {
        var chain = TFWeaponHookChain.Of(new Hook(2, damage: d => d * 2f), new Hook(1, damage: d => d + 1f));
        var script = WeaponFixtures.Parse(Scattergun);

        // (6 + 1) * 2: order 1 first.
        Assert.Equal(14f, chain.ModifyDamage(new TFWeaponHookContext(default, script), 6f));
    }

    [Fact]
    public void A_throwing_hook_is_named_and_the_value_before_it_stands()
    {
        var log = new RecordingLog();
        var chain = new TFWeaponHookChain(TFWeaponHookChainHooks(new Hook(1, damage: d => d + 1f), new Throws(2), new Hook(3, damage: d => d * 10f)), log);
        var script = WeaponFixtures.Parse(Scattergun);

        Assert.Equal(70f, chain.ModifyDamage(new TFWeaponHookContext(default, script), 6f));
        Assert.Single(log.Warnings());
        Assert.Contains(nameof(Throws), log.Warnings()[0]);
    }

    private static IHooks<ITFWeaponHook> TFWeaponHookChainHooks(params ITFWeaponHook[] hooks) => new ListHooks(hooks);

    private sealed class ListHooks(ITFWeaponHook[] hooks) : IHooks<ITFWeaponHook>
    {
        public IReadOnlyList<ITFWeaponHook> All => hooks;
        public void Each(string what, Action<ITFWeaponHook> call) { foreach (var h in hooks) call(h); }
    }

    //-------------------------------------------------------------------------
    // The hooks at the machine's points
    //-------------------------------------------------------------------------

    [Fact]
    public void A_clip_hook_is_the_clip_the_machine_spends_and_fills()
    {
        var world = new TFWeaponWorld(new Hook(5, clip: c => c * 2));

        Assert.Equal(12, world.Behaviour(Scattergun).ModifyClipSize(world.Row(Scattergun), world.Row(Scattergun).ClipSize, TFWeaponWorld.Owner));
    }

    [Fact]
    public void An_interval_hook_moves_the_next_shot()
    {
        var world = new TFWeaponWorld(new Hook(5, interval: i => i * 2f));
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        Assert.Equal(10f + 1.25f, w.NextPrimaryAttack, 4);
        Assert.Equal(5, w.Clip);
    }

    /// <summary>
    /// Stock's <c>m_iConsecutiveShots++</c> rides <c>FireBullet</c> itself
    /// (<c>tf_weaponbase_gun.cpp:355</c>), not an effect gate: every prediction
    /// pass — the live one and the replays behind it — counts its shot once, so
    /// the acked slot holds the streak the server's run of the same command
    /// counted. A replay that skipped the cone's ask also skipped the streak
    /// behind it, and the meter stood one press behind the arrival (the
    /// BehaviourMeterB=2|3 miss). The melee answer beside it matches stock's
    /// swing, which reaches neither: a swing is not a <c>FireBullet</c> shot.
    /// </summary>
    [Fact]
    public void The_shot_streak_counts_on_a_replayed_run_like_the_live_one()
    {
        var world = new TFWeaponWorld();
        var (live, liveVm) = world.Armed(Scattergun, clip: 6, reserve: 32);
        world.Run(live, liveVm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));
        Assert.Equal(1f, live.BehaviourMeterB, 4);

        var (replay, replayVm) = world.Armed(Scattergun, clip: 6, reserve: 32);
        world.Run(replay, replayVm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000), live: false);
        Assert.Equal(live.BehaviourMeterB, replay.BehaviourMeterB, 4);

        // The swing's answer beside it: neither run of a melee press reaches
        // the streak, both sides alike — stock counts only FireBullet shots.
        var (swing, swingVm) = world.Armed("tf_weapon_bat", clip: -1, reserve: 0);
        world.Run(swing, swingVm, Attack, now: 10f);
        Assert.Equal(0f, swing.BehaviourMeterB, 4);
        var (swingReplay, swingReplayVm) = world.Armed("tf_weapon_bat", clip: -1, reserve: 0);
        world.Run(swingReplay, swingReplayVm, Attack, now: 10f, live: false);
        Assert.Equal(0f, swingReplay.BehaviourMeterB, 4);
    }

    private static AttributeContainer PercentageItem(int defIndex, string hook, float value)
    {
        var item = new AttributeContainer();
        item.Set(AttributeValue.OfFloat(new AttributeDefinition(defIndex, "attr " + defIndex, hook, AttributeDescriptionFormat.Percentage,
                                                                AttributeEffectType.Positive, false, false, AttributeValueType.Default,
                                                                MergedKeys.Block("x")), value));
        return item;
    }

    /// <summary>An attribute the stock formats as a switch: an additive value
    /// over the hook's zero base, the way <c>CALL_ATTRIB_HOOK_INT</c> reads it.</summary>
    private static AttributeContainer AdditiveItem(int defIndex, string hook, float value)
    {
        var item = new AttributeContainer();
        item.Set(AttributeValue.OfFloat(new AttributeDefinition(defIndex, "attr " + defIndex, hook, AttributeDescriptionFormat.Additive,
                                                                AttributeEffectType.Positive, false, false, AttributeValueType.Default,
                                                                MergedKeys.Block("x")), value));
        return item;
    }

    /// <summary>
    /// <c>CTFWeaponBase::GetMaxClip1</c> (<c>tf_weaponbase.cpp:571-575</c>) scales
    /// the row's clip by the carried item's <c>mult_clipsize</c>: asked with the
    /// owner, the hook chain reaches that player's item — the same answer the
    /// machine spends down from and fills up to.
    /// </summary>
    [Fact]
    public void An_items_clip_size_scales_the_clip_the_machine_spends_and_fills()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9101, "mult_clipsize", 2f);

        Assert.Equal(12, world.Behaviour(Scattergun).ModifyClipSize(world.Row(Scattergun), world.Row(Scattergun).ClipSize, TFWeaponWorld.Owner));
    }

    /// <summary>The predicted carrier a panic fact hands the hook: bound so the
    /// class read answers, with the class the table holds the maximum for.</summary>
    private static TFPlayerNetState HealthCarrier(TFClass playerClass)
    {
        var state = new TFPlayerNetState();
        state.BindLocal();
        state.SetClass(playerClass);
        return state;
    }

    /// <summary>
    /// <c>CTFWeaponBase::ApplyFireDelay</c> (<c>tf_weaponbase.cpp:1895-1898</c>)
    /// scales the fire delay by the item's <c>mult_postfiredelay</c>: the machine
    /// asks about the command's owner, so the clock rides the item through the
    /// catch-up loop.
    /// </summary>
    [Fact]
    public void An_items_post_fire_delay_moves_the_next_shot()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9102, "mult_postfiredelay", 2f);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        Assert.Equal(10f + 1.25f, w.NextPrimaryAttack, 4);   // TimeFireDelay 0.625, doubled
        Assert.Equal(5, w.Clip);
    }

    /// <summary>
    /// The halloween speed boost's fire rate: <c>CALL_ATTRIB_HOOK_FLOAT_ON_OTHER( pPlayer, flFireDelay,
    /// hwn_mult_postfiredelay )</c> (tf_weaponbase_gun.cpp:103), read off the player's own manager after the
    /// item's delay.
    /// </summary>
    [Fact]
    public void A_players_manager_halloween_fire_rate_halves_the_next_shot()
    {
        var world = new TFWeaponWorld();
        world.Owners.Managers[TFWeaponWorld.Owner] = PercentageItem(9120, "hwn_mult_postfiredelay", 0.5f);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        Assert.Equal(10f + 0.3125f, w.NextPrimaryAttack, 4);   // TimeFireDelay 0.625, halved
    }

    /// <summary>
    /// Index 0 is nobody, not entity 0 to be found: an ownerless ask (a bare
    /// give, a world-side tick) scales from nothing. The item parked behind
    /// index 0 carries both hooks, so a wiring that asks the owners for
    /// nobody's owner is caught on either arm.
    /// </summary>
    [Fact]
    public void The_clip_and_interval_points_scale_from_nothing_without_an_owner()
    {
        var world = new TFWeaponWorld();
        var atZero = PercentageItem(9103, "mult_clipsize", 2f);
        atZero.Set(AttributeValue.OfFloat(
            new AttributeDefinition(9104, "attr 9104", "mult_postfiredelay", AttributeDescriptionFormat.Percentage,
                                    AttributeEffectType.Positive, false, false, AttributeValueType.Default,
                                    MergedKeys.Block("x")), 2f));
        world.Owners.Items[0] = atZero;

        var behaviour = world.Behaviour(Scattergun);
        var row = world.Row(Scattergun);

        Assert.Equal(6, behaviour.ModifyClipSize(row, row.ClipSize, ownerIndex: 0));
        Assert.Equal(row.Interval, behaviour.ModifyFireInterval(row, row.Interval, ownerIndex: 0), 4);
    }

    [Fact]
    public void A_vetoing_hook_stops_the_shot_and_every_hook_is_still_asked()
    {
        var veto = new Hook(5, fire: false);
        var after = new Hook(6);
        var world = new TFWeaponWorld(veto, after);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f);

        Assert.Empty(world.Arms.Bullets);
        Assert.Equal(6, w.Clip);
        Assert.Equal(1, veto.Asked);
        Assert.Equal(1, after.Asked);
    }

    //-------------------------------------------------------------------------
    // The shot
    //-------------------------------------------------------------------------

    [Fact]
    public void A_scattergun_shot_is_ten_pellets_at_the_scripts_six()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        var shot = Assert.Single(world.Arms.Bullets);
        Assert.Equal(10, shot.Pellets);
        Assert.Equal(new ShotDamage(6f, false), shot.Shot);
        Assert.Equal(10.625f, w.NextPrimaryAttack, 4);
    }

    [Fact]
    public void A_crit_boosted_owners_shot_is_flagged_and_not_tripled()
    {
        var world = new TFWeaponWorld();
        world.Owners.Of(TFWeaponWorld.Owner).Add(TFCond.CritboostedUserBuff);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        Assert.Equal(new ShotDamage(6f, true), Assert.Single(world.Arms.Bullets).Shot);
    }

    /// <summary>
    /// <c>CTFWeaponBaseGun::GetWeaponSpread</c>'s first arm
    /// (<c>tf_weaponbase_gun.cpp:844-847</c>, Tomislav, the Back Scatter): the
    /// held item's <c>mult_spread_scale</c> scales the cone's sine before the
    /// pellets sample it, so a doubled item fires at the angle of twice the
    /// script sine (<c>asin(0.0675 × 2)</c>), not a widened sample of the plain
    /// cone.
    /// </summary>
    [Fact]
    public void An_items_spread_scale_widens_the_shot_whole_before_the_pellets()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9105, "mult_spread_scale", 2f);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        var shot = Assert.Single(world.Arms.Bullets);
        Assert.Equal(TFWeaponTypes.SpreadDegrees(0.135f), shot.Spread, 4);
    }

    /// <summary>
    /// The same shot under a scale of one keeps the script cone the row was
    /// dressed with: the walk multiplies, so the identity is the plain cone.
    /// </summary>
    [Fact]
    public void Without_a_spread_scale_the_shot_keeps_the_scripts_cone()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9106, "mult_spread_scale", 1f);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        var shot = Assert.Single(world.Arms.Bullets);
        Assert.Equal(TFWeaponTypes.SpreadDegrees(0.0675f), shot.Spread, 4);
    }

    /// <summary>
    /// <c>CTFWeaponBaseGun::GetWeaponSpread</c>' second arm
    /// (<c>tf_weaponbase_gun.cpp:866-872</c>, the Panic Attack): the item's
    /// <c>panic_attack_negative</c> scales the cone by the owner's health
    /// fraction between 20 and 90 percent. At the band's bottom (the scout's
    /// 25 of its 125) the remap sits on the attribute itself, so the sine is
    /// the plain cone's times the value (<c>asin(0.0675 × 0.4)</c>).
    /// </summary>
    [Fact]
    public void AHurtOwnersPanicAttackScalesTheConeToTheItemsValue()
    {
        var world = new TFWeaponWorld(new FakePredictedData { Carrier = HealthCarrier(TFClass.Scout) });
        world.Engine.Returns("Entities.GetHealth", 25);
        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9107, "panic_attack_negative", 0.4f);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        var shot = Assert.Single(world.Arms.Bullets);
        Assert.Equal(TFWeaponTypes.SpreadDegrees(0.027f), shot.Spread, 4);
    }

    /// <summary>
    /// The panic cone's health read goes through the owner's REAL handle,
    /// serial and all: a hover after a changelevel leaves the slot's handle
    /// carrying one, and a bare index crosses the handle table as another
    /// slot, so the cone would take the full-health band.
    /// </summary>
    [Fact]
    public void AHurtOwnersPanicAttackReadsTheHealthThroughTheSerialHandle()
    {
        var world = new TFWeaponWorld(new FakePredictedData { Carrier = HealthCarrier(TFClass.Scout) });

        // The serial handle for the slot, and the health only that handle reads.
        var serial = new EntityHandle(0x0001_0000u | (uint)TFWeaponWorld.Owner);
        world.Engine.ReturnsEachCall("Players.GetHandle",
            () => new EntityHandle(0x0001_0000u | (uint)world.Engine.Calls[^1].ArgAs<int>(0)));
        world.Engine.ReturnsEachCall("Entities.GetHealth",
            () => world.Engine.Calls[^1].ArgAs<EntityHandle>(0) == serial ? 25 : 125);

        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9107, "panic_attack_negative", 0.4f);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        // 25/125 is the band's bottom, so the sine is the plain cone's times 0.4.
        var shot = Assert.Single(world.Arms.Bullets);
        Assert.Equal(TFWeaponTypes.SpreadDegrees(0.027f), shot.Spread, 4);
    }

    /// <summary>
    /// The same arm at the band's top (<c>:870</c>'s clamp): a scout at 113 of
    /// its 125 sits past the 90 percent end, so the remap answers one and the
    /// cone stays the plain script cone the row was dressed with.
    /// </summary>
    [Fact]
    public void AnAlmostFullPanicOwnerKeepsThePlainCone()
    {
        var world = new TFWeaponWorld(new FakePredictedData { Carrier = HealthCarrier(TFClass.Scout) });
        world.Engine.Returns("Entities.GetHealth", 113);
        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9108, "panic_attack_negative", 0.4f);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        var shot = Assert.Single(world.Arms.Bullets);
        Assert.Equal(TFWeaponTypes.SpreadDegrees(0.0675f), shot.Spread, 4);
    }

    /// <summary>
    /// Halfway through the band (<c>:870</c>, the soldier at 110 of its 200):
    /// the remap lands halfway between the attribute and one, so the cone
    /// tightens to the plain sine's 0.7 — the scale a wrong band or an
    /// unclamped walk would move.
    /// </summary>
    [Fact]
    public void AHalfHurtPanicOwnerGetsTheHalfwayCone()
    {
        var world = new TFWeaponWorld(new FakePredictedData { Carrier = HealthCarrier(TFClass.Soldier) });
        world.Owners.Classes[TFWeaponWorld.Owner] = TFClass.Soldier;
        world.Engine.Returns("Entities.GetHealth", 110);
        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9109, "panic_attack_negative", 0.4f);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        var shot = Assert.Single(world.Arms.Bullets);
        Assert.Equal(TFWeaponTypes.SpreadDegrees(0.04725f), shot.Spread, 4);
    }

    [Fact]
    public void The_server_and_a_client_roll_one_command_alike()
    {
        int crit = TFWeaponWorld.GunSeed(0, 200);
        var server = new TFWeaponWorld();
        var client = new TFWeaponWorld();

        var (sw, svm) = server.Armed(Scattergun, clip: 6, reserve: 32);
        var (cw, cvm) = client.Armed(Scattergun, clip: 6, reserve: 32);

        var onServer = server.Behaviour(Scattergun).ModifyShot(server.Attack(sw, svm, 10f, crit), default);
        var onClient = client.Behaviour(Scattergun).ModifyShot(client.Attack(cw, cvm, 10f, crit), default);

        Assert.Equal(new ShotDamage(6f, true), onServer);
        Assert.Equal(onServer, onClient);
    }

    //-------------------------------------------------------------------------
    // The observed rate (CanFireRandomCriticalShot, tf_weaponbase.cpp:4630-4664):
    // the server measures the owner's round's random-crit share of their ranged
    // damage, sets it on the weapon state and refuses the random crit past the
    // chance by the tenth; a side without the round's numbers — stock's client,
    // ours the owners that answer null — compares the stored value alone. The
    // scattergun's chance is the plain 0.02, so the tolerance is 0.12.
    //-------------------------------------------------------------------------

    [Fact]
    public void An_owner_whose_random_crits_are_over_the_tolerance_is_refused_the_next_one()
    {
        // (300/3) / (100 + 700) = 0.125 past 0.12: the drawn crit is refused
        // and the draw alone never repeats what the bucket already paid for.
        int crit = TFWeaponWorld.GunSeed(0, 200);
        var world = new TFWeaponWorld();
        world.Owners.RoundStats = (Total: 1000, RandomCrit: 300);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        var shot = world.Behaviour(Scattergun).ModifyShot(world.Attack(w, vm, 10f, crit), default);

        Assert.Equal(new ShotDamage(6f, false), shot);
        // Stock's Set runs before the compare, so the refusal records the rate too.
        Assert.Equal(0.125f, w.ObservedCritChance, 4);
    }

    [Fact]
    public void An_owner_under_the_tolerance_rolls_the_random_crit_and_records_the_rate()
    {
        // (250/3) / (83.3 + 750) = 0.1 under 0.12: the crit rides, and the
        // measured rate lands on the weapon state for the owner's client.
        int crit = TFWeaponWorld.GunSeed(0, 200);
        var world = new TFWeaponWorld();
        world.Owners.RoundStats = (Total: 1000, RandomCrit: 250);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        var shot = world.Behaviour(Scattergun).ModifyShot(world.Attack(w, vm, 10f, crit), default);

        Assert.Equal(new ShotDamage(6f, true), shot);
        Assert.Equal(0.1f, w.ObservedCritChance, 4);
    }

    [Fact]
    public void A_side_without_the_rounds_numbers_compares_the_stored_rate_and_sets_nothing()
    {
        // Stock's client arm (:4656-4658) reads the networked member and never
        // Sets it; ours is the owners' default null. The stored 0.125 still
        // refuses, but the state the measure would have written stays.
        int crit = TFWeaponWorld.GunSeed(0, 200);
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);
        w.ObservedCritChance = 0.125f;

        var shot = world.Behaviour(Scattergun).ModifyShot(world.Attack(w, vm, 10f, crit), default);

        Assert.Equal(new ShotDamage(6f, false), shot);
        Assert.Equal(0.125f, w.ObservedCritChance, 4);
    }

    [Fact]
    public void A_replay_answers_the_commands_first_roll_and_pays_nothing_again()
    {
        int crit = TFWeaponWorld.GunSeed(0, 200);
        var client = new TFWeaponWorld();
        var behaviour = client.Behaviour(Scattergun);
        var (w, vm) = client.Armed(Scattergun, clip: 6, reserve: 32);
        var bucket = client.Parts.Buckets.For(TFWeaponWorld.WeaponEntity, w.WeaponTypeId, 300f);

        var first = behaviour.ModifyShot(client.Attack(w, vm, 10f, crit), default);
        float paid = bucket.Tokens;

        // Rolled again, the bucket (20 left) would refuse the 540 the second
        // request costs; the replay answers the first roll instead.
        var replay = behaviour.ModifyShot(client.Attack(w, vm, 10f, crit, live: false), default);

        Assert.Equal(new ShotDamage(6f, true), first);
        Assert.Equal(first, replay);
        Assert.Equal(paid, bucket.Tokens);
        Assert.Equal(1, bucket.SeedRequests);
    }

    [Fact]
    public void A_replay_of_a_command_never_rolled_here_leaves_the_bucket_alone()
    {
        var client = new TFWeaponWorld();
        var (w, vm) = client.Armed(Scattergun, clip: 6, reserve: 32);
        var bucket = client.Parts.Buckets.For(TFWeaponWorld.WeaponEntity, w.WeaponTypeId, 300f);

        // The seed says crit, so the roll reaches the bucket (a copy of it).
        client.Behaviour(Scattergun).ModifyShot(client.Attack(w, vm, 10f, TFWeaponWorld.GunSeed(0, 200), live: false), default);

        Assert.Equal(300f, bucket.Tokens);
        Assert.Equal(1, bucket.Checks);
        Assert.Equal(0, bucket.SeedRequests);
    }

    [Fact]
    public void With_random_crits_off_the_seed_that_crit_does_not()
    {
        int crit = TFWeaponWorld.GunSeed(0, 200);
        var world = new TFWeaponWorld();
        world.Settings.Current = new TFCritSettings { RandomCrits = false };
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        Assert.Equal(new ShotDamage(6f), world.Behaviour(Scattergun).ModifyShot(world.Attack(w, vm, 10f, crit), default));
    }

    [Fact]
    public void An_items_damage_bonus_scales_the_shot()
    {
        var world = new TFWeaponWorld();
        var item = new AttributeContainer();
        item.Set(AttributeValue.OfFloat(new AttributeDefinition(9001, "damage bonus", "mult_dmg", AttributeDescriptionFormat.Percentage,
                                                               AttributeEffectType.Positive, false, false, AttributeValueType.Default,
                                                               MergedKeys.Block("x")), 1.5f));
        world.Owners.Items[TFWeaponWorld.Owner] = item;
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        Assert.Equal(new ShotDamage(9f), world.Behaviour(Scattergun).ModifyShot(world.Attack(w, vm, 10f, TFWeaponWorld.GunSeed(200, 10000)), default));
    }

    /// <summary>mult_dmg_disguised (the Enforcer), stock's disguised branch of
    /// <c>GetProjectileDamage</c> (<c>tf_weaponbase_gun.cpp:913-917</c>): while the
    /// owner wears the disguise, the multiplier rides onto the shot.</summary>
    [Fact]
    public void A_disguised_owners_shot_takes_the_disguised_multiplier()
    {
        var world = new TFWeaponWorld();
        var item = new AttributeContainer();
        item.Set(AttributeValue.OfFloat(new AttributeDefinition(9002, "disguise bonus", "mult_dmg_disguised", AttributeDescriptionFormat.Percentage,
                                                               AttributeEffectType.Positive, false, false, AttributeValueType.Default,
                                                               MergedKeys.Block("x")), 1.5f));
        world.Owners.Items[TFWeaponWorld.Owner] = item;
        world.Owners.Of(TFWeaponWorld.Owner).Add(TFCond.Disguised);   // stock's InCond(TF_COND_DISGUISED), :913
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        // Base 6 times the x1.5 multiplier of the walk (:916).
        Assert.Equal(new ShotDamage(9f), world.Behaviour(Scattergun).ModifyShot(world.Attack(w, vm, 10f, TFWeaponWorld.GunSeed(200, 10000)), default));
    }

    /// <summary>The gate of stock's arm (:913-914): with no disguise on the
    /// owner the multiplier does not ride, whatever the item says.</summary>
    [Fact]
    public void An_undisguised_owners_shot_ignores_the_disguised_multiplier()
    {
        var world = new TFWeaponWorld();
        var item = new AttributeContainer();
        item.Set(AttributeValue.OfFloat(new AttributeDefinition(9002, "disguise bonus", "mult_dmg_disguised", AttributeDescriptionFormat.Percentage,
                                                               AttributeEffectType.Positive, false, false, AttributeValueType.Default,
                                                               MergedKeys.Block("x")), 1.5f));
        world.Owners.Items[TFWeaponWorld.Owner] = item;
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        Assert.Equal(new ShotDamage(6f), world.Behaviour(Scattergun).ModifyShot(world.Attack(w, vm, 10f, TFWeaponWorld.GunSeed(200, 10000)), default));
    }

    [Fact]
    public void A_damage_hook_reaches_the_arms()
    {
        var world = new TFWeaponWorld(new Hook(5, damage: d => d + 4f));
        var (w, vm) = world.Armed(Pistol, clip: 12, reserve: 36);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        Assert.Equal(new ShotDamage(19f), Assert.Single(world.Arms.Bullets).Shot);
    }

    //-------------------------------------------------------------------------
    // The single-shell reload
    //-------------------------------------------------------------------------

    [Fact]
    public void An_empty_scattergun_loads_one_shell_after_the_start_and_one_more_each_half_second()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        Assert.True(w.InReload);
        Assert.Equal(TFWeaponBehaviour.ModeReloadingSingly, w.BehaviourMode & TFWeaponBehaviour.ModeReloadingSingly);

        // TimeReloadStart 0.1 + TimeReload 0.5.
        world.Run(w, vm, 0, now: 10.55f);
        Assert.Equal(0, w.Clip);
        world.Run(w, vm, 0, now: 10.6f);
        Assert.Equal(1, w.Clip);
        Assert.Equal(31, w.Reserve);
        world.Run(w, vm, 0, now: 11.05f);
        Assert.Equal(1, w.Clip);
        world.Run(w, vm, 0, now: 11.1f);
        Assert.Equal(2, w.Clip);
        Assert.True(w.InReload);
    }

    [Fact]
    public void A_single_shell_reload_ends_full_and_hands_back_to_the_machine()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, 0, now: 10f);
        for (float t = 10.05f; t < 14f; t += 0.05f)
            world.Run(w, vm, 0, now: t);

        Assert.Equal(6, w.Clip);
        Assert.Equal(26, w.Reserve);
        Assert.False(w.InReload);
        Assert.Equal(0, w.BehaviourMode & TFWeaponBehaviour.ModeReloadingSingly);
    }

    [Fact]
    public void A_single_shell_reload_stops_when_the_reserve_runs_out()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 2);

        world.Run(w, vm, 0, now: 10f);
        for (float t = 10.05f; t < 14f; t += 0.05f)
            world.Run(w, vm, 0, now: t);

        Assert.Equal(2, w.Clip);
        Assert.Equal(0, w.Reserve);
        Assert.False(w.InReload);
    }

    [Fact]
    public void The_trigger_with_a_shell_in_aborts_the_reload_and_fires()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, 0, now: 10f);
        world.Run(w, vm, 0, now: 10.6f);
        Assert.Equal(1, w.Clip);

        world.Run(w, vm, Attack, now: 10.7f);
        Assert.False(w.InReload);
        Assert.Empty(world.Arms.Bullets);

        world.Run(w, vm, Attack, now: 10.72f, seed: TFWeaponWorld.GunSeed(200, 10000));
        Assert.Single(world.Arms.Bullets);
        Assert.Equal(0, w.Clip);
    }

    [Fact]
    public void An_empty_click_reload_is_taken_over_one_shell_at_a_time()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        // The trigger on an empty clip: the machine's own reload, without Reload.
        world.Run(w, vm, Attack, now: 10f);
        Assert.True(w.InReload);
        Assert.Equal(TFWeaponBehaviour.ModeReloadingSingly, w.BehaviourMode & TFWeaponBehaviour.ModeReloadingSingly);

        world.Run(w, vm, 0, now: 10.6f);
        Assert.Equal(1, w.Clip);
    }

    [Fact]
    public void A_whole_clip_reload_with_no_animation_waits_the_scripts_reload_time()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Pistol, clip: 0, reserve: 36);

        world.Run(w, vm, 0, now: 10f);
        Assert.True(w.InReload);
        world.Run(w, vm, 0, now: 10.45f);
        Assert.Equal(0, w.Clip);
        world.Run(w, vm, 0, now: 10.5f);
        Assert.Equal(12, w.Clip);
        Assert.Equal(24, w.Reserve);
    }

    /// <summary>
    /// TF_RELOAD_FINISH's gate (tf_weaponbase.cpp:2064): only a gun that does
    /// not overload ends its shell-by-shell load on full-or-empty. The Beggar's
    /// Bazooka's <c>can_overload</c> (<c>CanOverload</c>, tf_weaponbase.cpp:1887-1893)
    /// holds the reload open at the full clip, sampled on every tick from the
    /// first full one — and the held trigger's press then carries rounds out
    /// through the abort arm, which is its finish.
    /// </summary>
    [Fact]
    public void An_overloading_single_shell_loader_holds_the_reload_open_at_a_full_clip()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = AdditiveItem(9121, "can_overload", 1f);
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        bool heldAtFull = false;
        for (float t = 10.05f; t < 14f; t += 0.05f)
        {
            world.Run(w, vm, buttons: 0, now: t);
            if (w.Clip >= 6)   // every tick from the first full one: sampled, not just the last
            {
                Assert.True(w.InReload);
                heldAtFull = true;
            }
        }

        Assert.True(heldAtFull);     // the clip did come full inside the window
        Assert.Equal(6, w.Clip);
        Assert.True(w.InReload);
    }

    /// <summary>The press that carries the rounds out: with the reload held
    /// open, a press with a shell in hand finishes it (the abort arm,
    /// tf_weaponbase.cpp:2398-2425) and the next command fires.</summary>
    [Fact]
    public void The_press_after_the_held_reload_finishes_the_overload_and_fires()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = AdditiveItem(9122, "can_overload", 1f);
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        for (float t = 10.05f; t < 14f; t += 0.05f)
            world.Run(w, vm, buttons: 0, now: t);
        Assert.True(w.InReload);                       // held open by the attribute

        world.Run(w, vm, Attack, now: 14.05f);         // the abort arm
        Assert.False(w.InReload);

        world.Run(w, vm, Attack, now: 14.07f, seed: TFWeaponWorld.GunSeed(200, 10000));
        Assert.Single(world.Arms.Bullets);             // the press carried a round out
        Assert.Equal(5, w.Clip);
    }

    /// <summary>Without the attribute the loader finishes on full exactly as
    /// before the overload arm (:2064's plain gate).</summary>
    [Fact]
    public void A_plain_single_shell_loader_still_finishes_at_a_full_clip()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        for (float t = 10.05f; t < 14f; t += 0.05f)
            world.Run(w, vm, buttons: 0, now: t);

        Assert.Equal(6, w.Clip);
        Assert.False(w.InReload);
    }

    /// <summary>
    /// The held load of the rocket gun (<c>ReloadsSingly</c> with
    /// <c>IncrementAmmo</c>, tf_weaponbase.cpp:2043-2075 and :2097-2117):
    /// the clip starts empty and each cycle of the held load moves ONE round
    /// from the reserve into the clip — after the script's start-plus-round
    /// time, then one <c>TimeReload</c> later each — until the clip is full
    /// (the script's clip size through <c>ModifyClip</c>), where a plain gun
    /// finishes; rounds beyond the cap are never loaded.
    /// </summary>
    [Fact]
    public void The_held_load_moves_one_round_from_the_reserve_at_a_time_up_to_the_cap()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed("tf_weapon_rocketlauncher", clip: 0, reserve: 32);

        // The empty press opens the machine's load (the empty-click arm).
        world.Run(w, vm, Attack, now: 10f);
        Assert.True(w.InReload);
        Assert.Equal(0, w.Clip);

        // The first round lands after TimeReloadStart + TimeReload (:893): 10.93.
        world.Run(w, vm, buttons: 0, now: 10.9f);
        Assert.Equal(0, w.Clip);                       // not yet: the cycle is still running
        world.Run(w, vm, buttons: 0, now: 10.95f);
        Assert.Equal(1, w.Clip);                       // one round, and its price out of the reserve
        Assert.Equal(31, w.Reserve);

        // Each next one a TimeReload later on the timer's own chain.
        world.Run(w, vm, buttons: 0, now: 11.8f);      // past 11.76
        Assert.Equal(2, w.Clip);
        world.Run(w, vm, buttons: 0, now: 12.65f);     // past 12.59
        Assert.Equal(3, w.Clip);
        world.Run(w, vm, buttons: 0, now: 13.5f);      // past 13.42 — the cap: the script's clip size 4
        Assert.Equal(4, w.Clip);

        world.Run(w, vm, buttons: 0, now: 14.4f);      // holding longer loads nothing past the cap
        Assert.Equal(4, w.Clip);
        Assert.Equal(28, w.Reserve);
        Assert.False(w.InReload);                      // and the plain gun finishes on full (:2064)
    }

    /// <summary>
    /// What the live press saw: whatever the hold loaded, ONE press carries
    /// out exactly one rocket (<c>PrimaryAttack</c>, tf_weaponbase_gun.cpp:77-216),
    /// each press's round priced out of the loaded clip.
    /// </summary>
    [Fact]
    public void One_press_after_the_held_load_carries_out_one_rocket()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed("tf_weapon_rocketlauncher", clip: 0, reserve: 32);

        world.Run(w, vm, Attack, now: 10f);
        foreach (var now in new[] { 10.95f, 11.8f, 12.65f, 13.5f, 14.4f })
            world.Run(w, vm, buttons: 0, now);         // the hold loads to the cap: four rounds, then finishes
        Assert.Equal(4, w.Clip);
        Assert.False(w.InReload);

        world.Run(w, vm, Attack, now: 15f, seed: TFWeaponWorld.GunSeed(200, 10000));
        Assert.Single(world.Effects.Projectiles);       // one press, one rocket
        Assert.Equal(3, w.Clip);

        // The next press after the script's fire delay (0.8) carries the next one.
        world.Run(w, vm, Attack, now: 16f, seed: TFWeaponWorld.GunSeed(201, 10001));
        Assert.Equal(2, world.Effects.Projectiles.Count);
        Assert.Equal(2, w.Clip);
    }

    /// <summary>The Beggar's <c>can_overload</c> on the rocket gun holds the
    /// load open at the full clip and loads nothing past it — the cap is the
    /// script's clip size with the item's <c>mult_clipsize</c> over it
    /// (<c>IncrementAmmo</c>'s check, tf_weaponbase.cpp:2110), and the press
    /// still carries out one rocket at a time.</summary>
    [Fact]
    public void The_overloaded_rocket_gun_loads_to_the_cap_and_holds_the_load_open()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = AdditiveItem(9123, "can_overload", 1f);
        var (w, vm) = world.Armed("tf_weapon_rocketlauncher", clip: 0, reserve: 32);

        world.Run(w, vm, Attack, now: 10f);
        foreach (var now in new[] { 10.95f, 11.8f, 12.65f, 13.5f, 14.4f, 15.4f })
            world.Run(w, vm, buttons: 0, now);

        Assert.Equal(4, w.Clip);       // loaded to the cap...
        Assert.True(w.InReload);       // ...and held open by the attribute (:2064)
    }

    // The viewmodel animations of a single-shell reload, stock's
    // CTFWeaponBase::ReloadSingly arms: the start when the reload begins
    // (tf_weaponbase.cpp:1978), the reload again with each shell (:2013) and
    // the finish once the clip is full (:2080).
    private const int StartSeq = 21;
    private const int ReloadSeq = 22;
    private const int FinishSeq = 23;

    private (TFWeaponWorld World, WeaponNetState W, ViewModelNetState Vm) ArmedForReloadAnims()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);
        world.Arms.Sequences[WeaponAnim.ReloadStart] = StartSeq;
        world.Arms.Sequences[WeaponAnim.Reload] = ReloadSeq;
        world.Arms.Sequences[WeaponAnim.ReloadFinish] = FinishSeq;
        return (world, w, vm);
    }

    [Fact]
    public void A_singly_reload_opens_on_the_reload_start_animation()
    {
        var (world, w, vm) = ArmedForReloadAnims();

        world.Run(w, vm, buttons: 0, now: 10f);

        Assert.True(w.InReload);
        Assert.Equal(StartSeq, vm.Sequence);
    }

    [Fact]
    public void A_singly_replays_the_reload_with_each_shell()
    {
        var (world, w, vm) = ArmedForReloadAnims();

        world.Run(w, vm, 0, now: 10f);
        int startParity = vm.AnimationParity;

        // The first shell (TimeReloadStart 0.1 + TimeReload 0.5): the reload
        // animation restarts for the wait that loads the next one.
        world.Run(w, vm, 0, now: 10.6f);
        Assert.Equal(1, w.Clip);
        Assert.Equal(ReloadSeq, vm.Sequence);
        Assert.NotEqual(startParity, vm.AnimationParity);

        world.Run(w, vm, 0, now: 11.1f);
        Assert.Equal(2, w.Clip);
        Assert.Equal(ReloadSeq, vm.Sequence);
    }

    [Fact]
    public void A_singly_reload_ends_on_the_reload_finish_animation()
    {
        var (world, w, vm) = ArmedForReloadAnims();

        world.Run(w, vm, 0, now: 10f);
        for (float t = 10.05f; t < 14f; t += 0.05f)
            world.Run(w, vm, 0, now: t);

        Assert.Equal(6, w.Clip);
        Assert.False(w.InReload);
        Assert.Equal(FinishSeq, vm.Sequence);
    }

    /// <summary>
    /// The whole-clip reload's clock is the viewmodel's reload animation,
    /// finished 0.2 s early — stock's <c>DefaultReload</c>
    /// (<c>tf_weaponbase.cpp:2223-2227</c>): <c>SequenceDuration() - 0.2</c>,
    /// not the script's <c>TimeReload</c> the no-animation path takes.
    /// </summary>
    [Fact]
    public void A_viewmodel_reload_animation_times_the_whole_clip_reload_short_of_its_end()
    {
        var world = new TFWeaponWorld();
        world.Arms.ReloadSeconds = 1.5f;
        var (w, vm) = world.Armed(Pistol, clip: 0, reserve: 36);

        world.Run(w, vm, 0, now: 10f);

        Assert.True(w.InReload);
        Assert.Equal(11.3f, w.NextPrimaryAttack, 4);    // 1.5 - 0.2
        Assert.Equal(11.3f, w.TimeWeaponIdle, 4);
    }

    /// <summary>
    /// The chain scales the animation's clock — stock hands
    /// <c>SequenceDuration() - 0.2</c> to <c>SetReloadTimer</c>
    /// (<c>tf_weaponbase.cpp:2238</c>) — so a x2 reload hook lands on 1.3, the
    /// led time, not the anim's whole 1.5.
    /// </summary>
    [Fact]
    public void The_reload_hooks_scale_the_animation_clock_short_of_its_end()
    {
        var world = new TFWeaponWorld(new Hook(5, reload: d => d * 2f));
        world.Arms.ReloadSeconds = 1.5f;
        var (w, vm) = world.Armed(Pistol, clip: 0, reserve: 36);

        world.Run(w, vm, 0, now: 10f);

        Assert.Equal(12.6f, w.NextPrimaryAttack, 4);    // (1.5 - 0.2) x 2
    }

    /// <summary>
    /// The animation plays the base time over the whole clock, stock's
    /// <c>SetPlaybackRate(flBaseReloadTime / flReloadTime)</c>
    /// (<c>tf_weaponbase.cpp:2320-2327</c>): the 1.5 s anim runs over the
    /// 1.3 s clock, ending with it.
    /// </summary>
    [Fact]
    public void The_reload_animation_plays_at_the_base_over_the_clocked_time()
    {
        var world = new TFWeaponWorld();
        world.Arms.ReloadSeconds = 1.5f;
        var (w, vm) = world.Armed(Pistol, clip: 0, reserve: 36);

        world.Run(w, vm, 0, now: 10f);

        Assert.Equal(1.5f / 1.3f, vm.PlaybackRate, 4);
    }

    //-------------------------------------------------------------------------
    // SetReloadTimer's arms (tf_weaponbase.cpp:2266-2331)
    //-------------------------------------------------------------------------

    /// <summary>
    /// <c>CTFWeaponBase::SetReloadTimer</c> scales the reload by the item's
    /// <c>mult_reload_time</c> (:2274): every one of the single-shell reload's
    /// script clocks — the first round's start-plus-round and each round's
    /// interval, stock's <c>UpdateReloadTimers</c> (:2248-2261) — waits the
    /// item's fraction.
    /// </summary>
    [Fact]
    public void An_items_reload_time_scales_the_single_shell_reload()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9110, "mult_reload_time", 0.5f);
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        Assert.True(w.InReload);

        world.Run(w, vm, 0, now: 10.25f);
        Assert.Equal(0, w.Clip);
        world.Run(w, vm, 0, now: 10.3f);
        Assert.Equal(1, w.Clip);        // (0.1 + 0.5) x 0.5
        world.Run(w, vm, 0, now: 10.5f);
        Assert.Equal(1, w.Clip);
        world.Run(w, vm, 0, now: 10.55f);
        Assert.Equal(2, w.Clip);        // one TimeReload x 0.5 later
    }

    /// <summary>
    /// The arm beside it — <c>mult_reload_time_hidden</c> (:2275), the hidden
    /// variant no other hook reaches: an item's alone.
    /// </summary>
    [Fact]
    public void An_items_hidden_reload_time_scales_the_single_shell_reload()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9111, "mult_reload_time_hidden", 0.5f);
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        world.Run(w, vm, 0, now: 10.25f);
        Assert.Equal(0, w.Clip);
        world.Run(w, vm, 0, now: 10.3f);
        Assert.Equal(1, w.Clip);
    }

    /// <summary><c>fast_reload</c> (:2276), the third of the item's three arms.</summary>
    [Fact]
    public void An_items_fast_reload_attribute_scales_the_single_shell_reload()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9112, "fast_reload", 0.5f);
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        world.Run(w, vm, 0, now: 10.25f);
        Assert.Equal(0, w.Clip);
        world.Run(w, vm, 0, now: 10.3f);
        Assert.Equal(1, w.Clip);
    }

    /// <summary>
    /// The player's own attribute manager — <c>CALL_ATTRIB_HOOK_FLOAT_ON_OTHER
    /// (pPlayer, flReloadTime, hwn_mult_reload_time)</c> (:2277), read through
    /// <c>ITFWeaponOwners.ManagerOf</c>, the same carrier answer the max-ammo
    /// walk reaches.
    /// </summary>
    [Fact]
    public void A_players_manager_reload_time_scales_the_single_shell_reload()
    {
        var world = new TFWeaponWorld();
        world.Owners.Managers[TFWeaponWorld.Owner] = PercentageItem(9113, "hwn_mult_reload_time", 0.5f);
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        world.Run(w, vm, 0, now: 10.25f);
        Assert.Equal(0, w.Clip);
        world.Run(w, vm, 0, now: 10.3f);
        Assert.Equal(1, w.Clip);
    }

    /// <summary>
    /// The king branch's condition half: <c>InCond( TF_COND_KING_BUFFED )</c>
    /// takes three quarters of the reload (:2305-2308); the branch's other
    /// entry, carrying the king rune, has no state to read yet. The condition
    /// is a predicted bit, so both sides scale the same clock.
    /// </summary>
    [Fact]
    public void A_king_buffed_player_reloads_in_three_quarters_the_time()
    {
        var world = new TFWeaponWorld();
        world.Owners.Of(TFWeaponWorld.Owner).Add(TFCond.KingBuffed);
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        world.Run(w, vm, 0, now: 10.4f);
        Assert.Equal(0, w.Clip);
        world.Run(w, vm, 0, now: 10.45f);
        Assert.Equal(1, w.Clip);        // (0.1 + 0.5) x 0.75
    }

    /// <summary>
    /// The while-healed arm (:2313-2317): one healer on the shooter and their
    /// own walk's <c>mult_reload_time_while_healed</c> scales the reload, the
    /// link stock scales last of the live arms.
    /// </summary>
    [Fact]
    public void A_singly_healed_shooter_reloads_by_the_manager_hook()
    {
        var world = new TFWeaponWorld(new TFHealedReloadHook(new FixedHealers(1), new AttributeHooks()));
        world.Owners.Managers[TFWeaponWorld.Owner] = PercentageItem(9116, "mult_reload_time_while_healed", 0.5f);
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        world.Run(w, vm, 0, now: 10.25f);
        Assert.Equal(0, w.Clip);
        world.Run(w, vm, 0, now: 10.3f);
        Assert.Equal(1, w.Clip);        // (0.1 + 0.5) x 0.5
    }

    /// <summary>Two healers are not one: the arm is stock's exact count.</summary>
    [Fact]
    public void Two_healers_leave_the_reload_unhooked()
    {
        var world = new TFWeaponWorld(new TFHealedReloadHook(new FixedHealers(2), new AttributeHooks()));
        world.Owners.Managers[TFWeaponWorld.Owner] = PercentageItem(9117, "mult_reload_time_while_healed", 0.5f);
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        world.Run(w, vm, 0, now: 10.3f);
        Assert.Equal(0, w.Clip);        // unscaled, the first shell waits for 10.6
        world.Run(w, vm, 0, now: 10.6f);
        Assert.Equal(1, w.Clip);
    }

    /// <summary>The healing as the reload arm sees it: only the healer count.</summary>
    private sealed class FixedHealers(int count) : ITFPlayerHealing
    {
        public int NumHealers(int patientIndex) => count;

        public IEnumerable<int> HealerIndexes(int patientIndex) => [];

        public void Heal(EntityHandle patient, EntityHandle healer, float healRate, float now,
                         float overhealBonus = ITFPlayerHealing.StandardOverhealBonus,
                         float decayMult = ITFPlayerHealing.StandardOverhealDecayMult,
                         bool dispenserHeal = false, int scorer = -1)
            => throw new InvalidOperationException();
        public float StopHealing(EntityHandle patient, EntityHandle healer, float now) => throw new InvalidOperationException();
        public void RecalculateChargeEffects(EntityHandle player, float now) => throw new InvalidOperationException();
        public void NoteReleasing(int playerIndex, bool releasing, int chargeType = 0) => throw new InvalidOperationException();
        public int MaxBuffedHealth(EntityHandle patient, bool ignoreHealthOverMax = false) => throw new InvalidOperationException();
        public bool CanReceiveMedigunChargeEffect(EntityHandle player) => throw new InvalidOperationException();
        public void RemoveChargeEffect(EntityHandle player) => throw new InvalidOperationException();
        public void TestAndExpireChargeEffect(EntityHandle player, float now) => throw new InvalidOperationException();
        public void TickPatient(EntityHandle patient, float now, float frametime) => throw new InvalidOperationException();
        public void Extinguished(EntityHandle patient) => throw new InvalidOperationException();
    }

    /// <summary>
    /// Stock floors the scaled reload at 0.00001 s (<c>MAX( , 0.00001f )</c>,
    /// :2319) so an attribute cannot make it zero: a fully zeroed reload still
    /// loads a shell at the next command, never hangs and never loads the
    /// whole clip at once.
    /// </summary>
    [Fact]
    public void A_zeroed_reload_still_loads_its_shells_instead_of_hanging()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9114, "mult_reload_time", 0f);
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        Assert.True(w.InReload);

        world.Run(w, vm, 0, now: 10.05f);
        Assert.Equal(1, w.Clip);        // the floored start-plus-round is due
        Assert.True(w.InReload);        // the machine's own finish stays held off
    }

    /// <summary>
    /// The whole-clip path's no-animation arm — stock's <c>Reload</c> takes
    /// the script's <c>TimeReload</c> and runs it through
    /// <c>SetReloadTimer</c> (:2231, :2259) — waits the item's fraction too.
    /// </summary>
    [Fact]
    public void An_items_reload_time_scales_the_whole_clip_script_reload()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9115, "mult_reload_time", 0.5f);
        var (w, vm) = world.Armed(Pistol, clip: 0, reserve: 36);

        world.Run(w, vm, buttons: 0, now: 10f);
        Assert.True(w.InReload);
        world.Run(w, vm, 0, now: 10.2f);
        Assert.Equal(0, w.Clip);
        world.Run(w, vm, 0, now: 10.25f);
        Assert.Equal(12, w.Clip);       // TimeReload 0.5, halved
        Assert.Equal(24, w.Reserve);
    }

    /// <summary>A mod's hook reaches the reload's duration, the point the chain owns.</summary>
    [Fact]
    public void A_reload_hook_scales_the_reload_through_the_chain()
    {
        var world = new TFWeaponWorld(new Hook(5, reload: d => d * 0.5f));

        Assert.Equal(0.25f, world.Behaviour(Scattergun).ModifyReloadTime(world.Row(Scattergun), 0.5f, TFWeaponWorld.Owner), precision: 4);

        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);
        world.Run(w, vm, buttons: 0, now: 10f);
        world.Run(w, vm, 0, now: 10.25f);
        Assert.Equal(0, w.Clip);
        world.Run(w, vm, 0, now: 10.3f);
        Assert.Equal(1, w.Clip);
    }

    //-------------------------------------------------------------------------
    // Aiming and the source
    //-------------------------------------------------------------------------

    [Fact]
    public void A_weapon_that_does_not_aim_clears_the_owners_aiming()
    {
        var world = new TFWeaponWorld();
        var conditions = world.Owners.Of(TFWeaponWorld.Owner);
        conditions.Add(TFCond.Aiming);
        var (w, vm) = world.Armed(Pistol, clip: 12, reserve: 36);

        world.Run(w, vm, 0, now: 10f);

        Assert.False(conditions.Has(TFCond.Aiming));
    }

    [Fact]
    public void Every_gun_and_shotgun_row_resolves_its_behaviour()
    {
        var world = new TFWeaponWorld();

        foreach (string name in new[] { Scattergun, Pistol, "tf_weapon_smg", "tf_weapon_revolver", "tf_weapon_shotgun_soldier" })
            Assert.IsAssignableFrom<TFWeaponBehaviour>(world.Behaviour(name));
        Assert.DoesNotContain(world.Log.Warnings(), l => l.Contains("tf2.gun") || l.Contains("tf2.shotgun"));
    }

    [Fact]
    public void A_gun_shots_tail_asks_the_muzzle_flash_the_launchers_do()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 12);

        world.Run(w, vm, Attack, now: 10f);

        // The behaviour tail the machine runs after its shot (PrimaryAttack's
        // end): DoFireEffects' muzzle flash — the same ask the launchers'
        // FireProjectile tail makes, the script's effect at the hands' muzzle.
        Assert.Equal(("tf_weapon_scattergun", "muzzle_scattergun"),
                     Assert.Single(world.Arms.Flashes));
        Assert.Single(world.Arms.Bullets);
    }

    //-------------------------------------------------------------------------
    // The Force-a-Nature's two reads (tf_weapon_shotgun.cpp:299-309, tf_fx_shared.cpp:305)
    //-------------------------------------------------------------------------

    /// <summary>
    /// <c>CALL_ATTRIB_HOOK_FLOAT_ON_OTHER( pWeapon, nBulletsPerShot, mult_bullets_per_shot )</c>
    /// (<c>tf_fx_shared.cpp:305</c>, the line above the pellet loop at :307): the
    /// item's multiplier rides on the pellets one shot throws, so the volley the
    /// arms hear is the script's count scaled, not the script's count.
    /// </summary>
    [Fact]
    public void BulletsPerShotScalesThePellets()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = PercentageItem(9120, "mult_bullets_per_shot", 2f);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        Assert.Equal(20, Assert.Single(world.Arms.Bullets).Pellets);
    }

    /// <summary>
    /// The same loop without the item's attribute: the script's own ten pellets,
    /// the multiplier asked of nothing.
    /// </summary>
    [Fact]
    public void Without_the_multiplier_the_shot_keeps_the_scripts_pellets()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);

        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));

        Assert.Equal(10, Assert.Single(world.Arms.Bullets).Pellets);
    }

    /// <summary>
    /// <c>CTFScatterGun::Reload</c> (<c>tf_weapon_shotgun.cpp:299-309</c>): the
    /// item's <c>set_scattergun_no_reload_single</c> over zero turns the gun's own
    /// <c>m_bReloadsSingly</c> off, so the reload lands the whole clip at once on
    /// the whole-clip clock — the script's <c>TimeReload</c>, the anim's lead
    /// aside — instead of one shell at a time.
    /// </summary>
    [Fact]
    public void NoReloadSingleReloadsTheWholeClipAtOnce()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = AdditiveItem(9121, "set_scattergun_no_reload_single", 1f);
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        Assert.True(w.InReload);
        Assert.Equal(0, w.BehaviourMode & TFWeaponBehaviour.ModeReloadingSingly);

        world.Run(w, vm, 0, now: 10.45f);
        Assert.Equal(0, w.Clip);
        world.Run(w, vm, 0, now: 10.5f);
        Assert.Equal(6, w.Clip);        // all six together, not one every half second
        Assert.Equal(26, w.Reserve);
        Assert.False(w.InReload);
    }

    /// <summary>
    /// The stock scattergun without the item's attribute keeps the constructor's
    /// <c>m_bReloadsSingly</c> (<c>tf_weapon_shotgun.cpp:68</c>): the reload
    /// starts on the start animation's clock and loads one shell per round time.
    /// </summary>
    [Fact]
    public void AStockScattergunReloadsShellByShell()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Scattergun, clip: 0, reserve: 32);

        world.Run(w, vm, buttons: 0, now: 10f);
        Assert.True(w.InReload);
        Assert.Equal(TFWeaponBehaviour.ModeReloadingSingly, w.BehaviourMode & TFWeaponBehaviour.ModeReloadingSingly);

        world.Run(w, vm, 0, now: 10.6f);
        Assert.Equal(1, w.Clip);        // one shell only — the whole clip is not loaded yet
        Assert.True(w.InReload);
    }

    //-------------------------------------------------------------------------
    // The consecutive-shot cone (mult_spread_scales_consecutive, tf_weaponbase_gun.cpp:874-882)
    //-------------------------------------------------------------------------

    /// <summary>
    /// <c>mult_spread_scales_consecutive</c>
    /// (<c>tf_weaponbase_gun.cpp:874-882</c>): the stock comment's entry is the
    /// second shot — the count lands after the shot is generated (:355), so the
    /// first keeps the plain cone and the second walks the
    /// <c>RemapValClamped(count, 1, 5, 1.125, 1.5)</c> of :879, the clamp's top
    /// reached at the count of five, the sixth shot. Six presses sample every
    /// value the arm answers.
    /// </summary>
    [Fact]
    public void The_consecutive_shot_scale_widens_the_cone_from_the_second_shot_on()
    {
        var world = new TFWeaponWorld();
        world.Owners.Items[TFWeaponWorld.Owner] = AdditiveItem(9130, "mult_spread_scales_consecutive", 1f);
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);
        int seed = TFWeaponWorld.GunSeed(200, 10000);

        float[] scalers = [1f, 1.125f, 1.21875f, 1.3125f, 1.40625f, 1.5f];
        float now = 10f;
        for (int k = 0; k < scalers.Length; k++)
        {
            world.Run(w, vm, Attack, now, seed);
            Assert.Equal(k + 1, world.Arms.Bullets.Count);     // the press fired its shot, every tick
            Assert.Equal(TFWeaponTypes.SpreadDegrees(0.0675f * scalers[k]), world.Arms.Bullets[^1].Spread, 4);
            now += 1f;
        }
    }

    /// <summary>
    /// The same six presses without the item's attribute: stock's gate at :876
    /// asks the hook over zero and stays out, so every shot keeps the script's
    /// plain cone and the streak is nobody's business.
    /// </summary>
    [Fact]
    public void Without_the_attribute_every_shot_keeps_the_plain_cone()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);
        int seed = TFWeaponWorld.GunSeed(200, 10000);

        world.Run(w, vm, Attack, now: 10f, seed);
        Assert.Equal(TFWeaponTypes.SpreadDegrees(0.0675f), world.Arms.Bullets[^1].Spread, 4);

        world.Run(w, vm, Attack, now: 12f, seed);
        Assert.Equal(TFWeaponTypes.SpreadDegrees(0.0675f), world.Arms.Bullets[^1].Spread, 4);

        world.Run(w, vm, Attack, now: 14f, seed);
        Assert.Equal(TFWeaponTypes.SpreadDegrees(0.0675f), world.Arms.Bullets[^1].Spread, 4);
    }

    /// <summary>
    /// The machine's ground-contact tail (<c>GroundConditions</c>, stock's
    /// <c>ConditionThink</c> parachute pair removal,
    /// <c>tf_player_shared.cpp:3124-3131</c>) runs on the command frame: with
    /// the owner airborne the pair stands (:907's gate), and once grounded the
    /// next command's tail takes the pair off the carrier (:3130-3131) — the
    /// live chute closing on landing, through the real press.
    /// </summary>
    [Fact]
    public void LandingThroughTheMachineRemovesTheParachutePairFromTheCarrier()
    {
        var world = new TFWeaponWorld();
        var conditions = world.Owners.Of(TFWeaponWorld.Owner);
        conditions.Add(TFCond.ParachuteActive);
        conditions.Add(TFCond.ParachuteDeployed);

        // Airborne at the press: the gate keeps the pair (:907).
        world.Owners.Airborne = true;
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);
        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));
        Assert.True(conditions.Has(TFCond.ParachuteActive));
        Assert.True(conditions.Has(TFCond.ParachuteDeployed));

        // Grounded on the next command: the pair goes with the landing.
        world.Owners.Airborne = false;
        world.Run(w, vm, Attack, now: 11f, seed: TFWeaponWorld.GunSeed(200, 10000));
        Assert.False(conditions.Has(TFCond.ParachuteActive));
        Assert.False(conditions.Has(TFCond.ParachuteDeployed));
    }
}

/// <summary>The TF gun timer: <c>CTFWeaponBaseGun::PrimaryAttack</c>'s curtime + delay.</summary>
public sealed class TFGunCadenceTests
{
    [Fact]
    public void A_held_smg_fires_a_fire_delay_from_each_shot_on_the_tick()
    {
        var world = new TFWeaponWorld();
        var (w, vm) = world.Armed("tf_weapon_smg", clip: 25, reserve: 75);
        int seed = TFWeaponWorld.GunSeed(200, 10000);

        // 0.1 s at 15 ms ticks: every seventh tick, so 70 ticks hold 10 shots
        // (the core's catch-up would fit 11).
        for (int k = 0; k < 70; k++)
            world.Run(w, vm, (int)InputButtons.Attack, 10f + k * 0.015f, seed);

        Assert.Equal(10, world.Arms.Bullets.Count);
        Assert.Equal(15, w.Clip);
    }
}
