/*
 * The Arsenal across a hot reload and a departure.
 *
 * The live bug (daily gate, 2026-10-05): the Arsenal kept every player's carry
 * -- owned weapons and clips, ammo pools, the active and last weapon, and the
 * handles of the carried ss_weapon/predicted_viewmodel pair -- in a dictionary no
 * reload carried. After cs_sv_reload every player owned nothing in managed
 * code; touching a weapon pickup they already owned then "took" it as new and
 * built a second ss_weapon and predicted_viewmodel beside the first two, which the
 * hot-reload step's census read as 2 entities gained. And a departing player's
 * pair stayed in the world with its owner gone, where stock's
 * CMultiplayRules::ClientDisconnected removes all their items and their view
 * models.
 */

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using Xunit;

using static SourceSharp.Tests.TestServices;

namespace SourceSharp.Tests;

public class ArsenalReloadTests
{
    private static readonly EntityHandle Player = new(0x0001_0001u);

    private sealed record World(Arsenal Arsenal, RecordingEngine Engine,
                                WeaponSwitchTests.SpawningEntities Entities, ScriptedEntityRegistry Registry);

    private static World Live(RecordingEngine? sharedEngine = null, ScriptedEntityRegistry? sharedRegistry = null,
                              WeaponSwitchTests.SpawningEntities? sharedEntities = null,
                              ViewmodelModel? viewmodelModel = null)
    {
        var engine = sharedEngine ?? Mock().Returns("Entities.IsValid", true).Returns("Entities.GetIndex", 1)
            .Returns("Entities.GetClassName", EntityNames.Player)
            .Returns("Entities.GetOrigin", new Vector(0, 0, 64))
            .Returns("Players.IsAlive", true)
            .Returns("Clock.Now", 10f).Ignores("EntityRender.LookupSequenceByActivity");

        var registry = sharedRegistry;
        if (registry is null)
        {
            registry = new ScriptedEntityRegistry(TestEngines.Server());
            registry.RegisterAll(typeof(SsWeapon).Assembly);
            registry.Services = Services(out _);
            registry.KeyValue(Player, EntityNames.Player, "targetname", "fixture_player");
        }

        var entities = sharedEntities ?? new WeaponSwitchTests.SpawningEntities(engine, registry);
        var arsenal = new Arsenal(new RecordingLog(), entities, engine, engine, engine, engine, engine,
                                  engine, engine, registry, engine, new DamageHitGroups(),
                                  viewmodelModel: viewmodelModel);
        return new World(arsenal, engine, entities, registry);
    }

    private static ISaveCustom Saver(Arsenal arsenal) => Assert.IsAssignableFrom<ISaveCustom>(arsenal);

    /// <summary>The unload and the load: the old build's OnSave, a fresh Arsenal's OnRestore.</summary>
    private static World Reloaded(World before, ViewmodelModel? viewmodelModel = null)
    {
        var record = new ReloadRecord("SourceSharp.Server.Arsenal");
        Saver(before.Arsenal).OnSave(new SaveRecordAccess(record, record.Owner, new RecordingLog()));

        var after = Live(before.Engine, before.Registry, before.Entities, viewmodelModel);
        Saver(after.Arsenal).OnRestore(
            new SaveRecordAccess(record, record.Owner, new RecordingLog(),
                                 new SavedHandles(before.Engine, before.Entities)));
        return after;
    }

    private static World Armed()
    {
        var w = Live();
        Assert.True(w.Arsenal.GiveWeapon(Player, "weapon_crowbar"), "armed with a crowbar");
        Assert.True(w.Arsenal.GiveWeapon(Player, "weapon_smg1"), "and an smg");
        Assert.True(w.Arsenal.GiveWeapon(Player, "weapon_pistol"), "and a pistol");
        Assert.True(w.Arsenal.GiveAmmo(Player, 45, "SMG1") > 0, "with smg ammunition");
        return w;
    }

    [Fact]
    public void ACarryRoundTripsUnchangedThroughSaveAndRestore()
    {
        var before = Armed();
        Assert.True(before.Arsenal.Switch(Player, "weapon_smg1") == SwitchOutcome.Switched, "the smg in the hands");
        var holdings = before.Arsenal.Holdings(Player).ToArray();
        var pools = before.Arsenal.Pools(Player).OrderBy(p => p.Key).ToArray();
        var pair = before.Arsenal.CarriedPair(Player);

        var after = Reloaded(before);

        Assert.True(after.Arsenal.Holdings(Player).SequenceEqual(holdings),
            $"the owned weapons, their clips and the active one come back: {string.Join(", ", after.Arsenal.Holdings(Player))} " +
            $"(was {string.Join(", ", holdings)})");
        Assert.True(after.Arsenal.Pools(Player).OrderBy(p => p.Key).SequenceEqual(pools), "and the ammo pools");
        Assert.True(after.Arsenal.CarriedPair(Player) == pair && pair.Weapon != EntityHandle.None,
            $"and the carried ss_weapon/predicted_viewmodel handles ({after.Arsenal.CarriedPair(Player)}, was {pair})");
        Assert.True(after.Arsenal.SwitchLast(Player) == SwitchOutcome.Switched,
            "and the last weapon, so lastinv still has somewhere to go");
    }

    [Fact]
    public void AfterARestoreTouchingAnOwnedWeaponBuildsNoNewWeaponEntity()
    {
        var before = Armed();
        int weapons = before.Entities.WeaponHandles.Count, viewModels = before.Entities.ViewModelHandles.Count;

        var after = Reloaded(before);
        after.Arsenal.GiveWeapon(Player, "weapon_crowbar");

        Assert.True(after.Entities.WeaponHandles.Count == weapons && after.Entities.ViewModelHandles.Count == viewModels,
            $"a crowbar the player already owns is a duplicate after the reload too: {after.Entities.WeaponHandles.Count - weapons} " +
            $"new ss_weapon(s), {after.Entities.ViewModelHandles.Count - viewModels} new predicted_viewmodel(s)");
    }

    [Fact]
    public void ADepartingPlayersCarriedPairIsRemoved()
    {
        var w = Armed();
        var pair = w.Arsenal.CarriedPair(Player);

        Assert.IsAssignableFrom<IClientLifecycle>(w.Arsenal).OnClientDisconnected(Player.EntryIndex);

        bool Removed(EntityHandle h) => w.Engine.Calls.Any(c => c.Member == "Entities.Remove" && c.ArgAs<EntityHandle>(0) == h);
        Assert.True(Removed(pair.Weapon) && Removed(pair.ViewModel),
            "stock's CMultiplayRules::ClientDisconnected: RemoveAllItems and DestroyViewModels -- the pair goes");
        Assert.True(w.Arsenal.Holdings(Player).Count == 0, "and the carry with it");
    }

    //-------------------------------------------------------------------------
    // The rest of the carry (2026-12-06, TF2 live): the attachment riding the
    // hands, the attached models, the holster window, the RPG's pair, the told
    // reload, and each holstered weapon's meter, refire and special clock.
    //-------------------------------------------------------------------------

    private sealed class HandsRule : IViewmodelModelRule
    {
        public string? Model(int playerIndex, WeaponType type, string? chosen)
            => "models/weapons/c_models/c_soldier_arms.mdl";
    }

    private sealed class OneRule(IViewmodelModelRule rule) : IHooks<IViewmodelModelRule>
    {
        public IReadOnlyList<IViewmodelModelRule> All => [rule];
        public void Each(string what, Action<IViewmodelModelRule> call) => call(rule);
    }

    private static ViewmodelModel Hands() => new(new OneRule(new HandsRule()));

    [Fact]
    public void TheAttachmentRidingTheHandsIsCarriedSoTheNextDeployBuildsNoSecond()
    {
        var before = Live(viewmodelModel: Hands());
        Assert.True(before.Arsenal.GiveWeapon(Player, "weapon_crowbar"), "armed with a crowbar");
        Assert.True(before.Arsenal.GiveWeapon(Player, "weapon_smg1"), "and an smg");
        var held = before.Arsenal.Switch(Player, "weapon_smg1");
        Assert.True(held is SwitchOutcome.Switched or SwitchOutcome.AlreadyHeld, $"the smg in the hands ({held})");
        int attachments = before.Entities.AttachmentHandles.Count;
        Assert.True(attachments == 1, $"the hands carry one attachment before the reload, not {attachments}");

        var after = Reloaded(before, Hands());
        var outcome = after.Arsenal.Switch(Player, "weapon_crowbar");
        Assert.True(outcome == SwitchOutcome.Switched, $"the crowbar comes out ({outcome})");

        Assert.True(after.Entities.AttachmentHandles.Count == attachments,
            $"the deploy after the reload dresses the carried attachment: " +
            $"{after.Entities.AttachmentHandles.Count - attachments} new ss_viewmodel_attachment(s)");
    }

    [Fact]
    public void TheAttachedModelsAreCarriedInTheirPlaces()
    {
        var before = Armed();
        var carried = before.Arsenal.CarryFor(Player);
        var first = new EntityHandle(0x0002_0101u);
        var third = new EntityHandle(0x0002_0103u);
        carried.AttachedModels.AddRange([first, EntityHandle.None, third]);

        var after = Reloaded(before);

        Assert.Equal([first, EntityHandle.None, third], after.Arsenal.CarryFor(Player).AttachedModels);
    }

    [Fact]
    public void TheCarrysClocksAndHandlesComeBack()
    {
        var before = Armed();
        var carried = before.Arsenal.CarryFor(Player);
        carried.HolsterUntil = 12.5f;
        carried.Missile = new EntityHandle(0x0002_0201u);
        carried.LaserDot = new EntityHandle(0x0002_0202u);
        carried.ToldReloadType = carried.Weapons[1].TypeIndex;
        carried.ToldReloadClip = 7;

        var after = Reloaded(before).Arsenal.CarryFor(Player);

        Assert.Equal(12.5f, after.HolsterUntil);
        Assert.Equal(carried.Missile, after.Missile);
        Assert.Equal(carried.LaserDot, after.LaserDot);
        Assert.Equal(carried.ToldReloadType, after.ToldReloadType);
        Assert.Equal(7, after.ToldReloadClip);
    }

    [Fact]
    public void AnUntoldReloadStaysUntold()
    {
        var before = Armed();
        Assert.Equal(-1, before.Arsenal.CarryFor(Player).ToldReloadType);

        Assert.Equal(-1, Reloaded(before).Arsenal.CarryFor(Player).ToldReloadType);
    }

    [Fact]
    public void EachHolsteredWeaponsMeterRefireAndSpecialClockComeBack()
    {
        var before = Armed();
        var owned = before.Arsenal.CarryFor(Player).Weapons[0];
        owned.Meter = 0.375f;
        owned.MeterTime = 8.25f;
        owned.Refire = 9.5f;
        owned.SpecialTime = 11.75f;

        var after = Reloaded(before).Arsenal.CarryFor(Player).Weapons[0];

        Assert.Equal((0.375f, 8.25f, 9.5f, 11.75f), (after.Meter, after.MeterTime, after.Refire, after.SpecialTime));
    }
}
