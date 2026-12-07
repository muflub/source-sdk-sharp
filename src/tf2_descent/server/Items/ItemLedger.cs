using SourceSharp.Abi;
using TF2.Descent.Rules.Economy;
using TF2.Descent.Rules.Hero;
using TF2.Descent.Rules.Items;

namespace TF2.Descent.Server.Items;

/// <summary>
/// The <see cref="IItemLedger"/> game code is given: the hosted ledger when this server runs
/// against a hosting service, the in-memory one when it runs <c>-unhosted</c> (E8), chosen by
/// <see cref="HostService.Mode"/> once the server is up and said in the log. It also keeps the
/// floor per level, loads an unhosted hero when their client becomes active, and drops a
/// hosted hero from the cache when they leave (the host is the record between instances).
/// </summary>
[SideService(Side.Server, As = [typeof(IItemLedger)])]
public sealed class ItemLedger(
    HostService host,
    InMemoryItemLedger memory,
    HostedItemLedger hosted,
    HeroKeys keys,
    ILog log,
    Level.LevelMemory levels) : IItemLedger, IGameLifecycle, IClientLifecycle, IHeroJoinHook, IOrderedHook, ISaveCustom
{
    /// <summary>
    /// A hot reload (plan_descent_logic L35) carries the ledger in play, every item with its id
    /// (<see cref="ItemLedgerBase.SaveImage"/>): the reloaded build's heroes hold what they held,
    /// and the floor's drops, the corpses and the HUD still name items the ledger holds.
    /// </summary>
    void ISaveCustom.OnSave(ISaveWriter writer)
    {
        writer.Write("hosted", host.Mode == HostingMode.Hosted);
        Current.SaveImage(writer);
    }

    void ISaveCustom.OnRestore(ISaveReader reader)
    {
        if (!reader.Has("hosted"))
            return;
        (reader.ReadBool("hosted") ? (ItemLedgerBase)hosted : memory).LoadImage(reader);
    }

    /// <summary>The join hook's place (the ledger is its one member today).</summary>
    public int HookOrder => ModStages.First + 7;

    /// <summary>
    /// Hosted, a hero is loaded as his join answers (SDK 2.7: his kit is worn on the host from his
    /// creation), so the load's change settles his TF kit and stats at once, not at whatever
    /// first touches the ledger.
    /// </summary>
    public void OnHeroJoined(int entIndex, string steamId)
    {
        if (host.Mode == HostingMode.Hosted)
            _ = hosted.Load(steamId);
    }

    /// <summary>After HostService (First + 10), which decides the mode at PostInit.</summary>
    public int LifecycleOrder => ModStages.First + 73;

    /// <summary>Before PlayerService (First + 10) forgets who a leaving client was.</summary>
    public int ClientLifecycleOrder => ModStages.First + 7;

    private ItemLedgerBase Current => host.Mode == HostingMode.Hosted ? hosted : memory;

    public void OnPostInit()
    {
        hosted.InHub = () => host.Boot?.InstanceKind == "hub";
        log.Msg(Current.Kind == LedgerKind.Hosted
            ? "[TF2Descent] item ledger: hosted (the hosting service's)\n"
            : $"[TF2Descent] item ledger: in-memory (unhosted), session seed 0x{memory.SessionSeed:X}\n");
    }

    /// <summary>
    /// A new level: the last level's floor and offers are gone; heroes stay. Unhosted, a level left
    /// before gets its floor back as it was left (L27).
    /// </summary>
    public void OnLevelInit(string mapName)
    {
        memory.NewLevel();
        hosted.NewLevel();
        if (host.Mode != HostingMode.Hosted && levels.Kept(mapName)?.LedgerFloor is { } floor)
            memory.RestoreFloor(floor);
    }

    /// <summary>Unhosted, a level left keeps its floor for re-entry (L27): what the ledger holds of it.</summary>
    public void OnLevelShutdown()
    {
        if (host.Mode != HostingMode.Hosted && levels.Leaving() is { } kept)
            kept.LedgerFloor = memory.KeepFloor();
    }

    /// <summary>Unhosted, a hero is loaded (made, with the starting kit, the first time) as their client becomes active.</summary>
    public void OnClientActive(int entIndex)
    {
        if (host.Mode == HostingMode.Hosted || keys.Of(entIndex) is not { } hero)
            return;
        _ = memory.Load(hero);
    }

    public void OnClientDisconnected(int entIndex)
    {
        if (keys.Of(entIndex) is { } hero)
            Current.Forget(hero);
    }

    public LedgerKind Kind => Current.Kind;
    public IReadOnlyCollection<FloorItem> Floor => Current.Floor;
    public Task<LedgerResult> Load(string hero) => Current.Load(hero);
    public LedgerHero? Find(string hero) => Current.Find(hero);
    public void SetSheet(string hero, HeroSheet sheet) => Current.SetSheet(hero, sheet);
    public void SetPrices(string hero, BuyerPrices prices) => Current.SetPrices(hero, prices);
    public long? Price(string hero, LedgerPrice what, ItemInstance item) => Current.Price(hero, what, item);
    public long? BuyBackPrice(string hero, int index) => Current.BuyBackPrice(hero, index);
    public Task<DropResult> KillDrop(KillDrop kill) => Current.KillDrop(kill);
    public Task<DropResult> BossDrop(BossDrop boss) => Current.BossDrop(boss);
    public Task<DropResult> PotionDrop(PotionDrop drop) => Current.PotionDrop(drop);
    public Task<DropResult> ContainerDrop(ContainerDrop drop) => Current.ContainerDrop(drop);
    public Task<LedgerResult> Claim(string hero, long floorId) => Current.Claim(hero, floorId);
    public Task<LedgerResult> CollectAustralium(string hero, long amount) => Current.CollectAustralium(hero, amount);
    public Task<PileAnswer> KillAustralium(KillPile kill) => Current.KillAustralium(kill);
    public Task<PileTake> ClaimAustralium(string hero, long pileId, IReadOnlyList<string> members) => Current.ClaimAustralium(hero, pileId, members);
    public Task<BreakAnswer> Break(BreakDrop drop) => Current.Break(drop);
    public IReadOnlyCollection<AustraliumPile> Piles => Current.Piles;
    public Task<LedgerResult> Drop(string hero, int slot, Vector position) => Current.Drop(hero, slot, position);
    public Task<LedgerResult> Move(string hero, int from, int to) => Current.Move(hero, from, to);
    public Task<LedgerResult> Stack(string hero, int from, int to) => Current.Stack(hero, from, to);
    public Task<LedgerResult> Equip(string hero, int from, string slot) => Current.Equip(hero, from, slot);
    public Task<LedgerResult> Unequip(string hero, string slot) => Current.Unequip(hero, slot);
    public Task<LedgerResult> ToBelt(string hero, int from, int index) => Current.ToBelt(hero, from, index);
    public Task<LedgerResult> FromBelt(string hero, int index) => Current.FromBelt(hero, index);
    public Task<LedgerResult> Drink(string hero, int index) => Current.Drink(hero, index);
    public Task<LedgerResult> Deposit(string hero, int from) => Current.Deposit(hero, from);
    public Task<LedgerResult> Withdraw(string hero, int stashSlot) => Current.Withdraw(hero, stashSlot);
    public Task<VendorAnswer> Stock(string hero, string vendor, long restock = 0) => Current.Stock(hero, vendor, restock);
    public Task<LedgerResult> Buy(string hero, string vendor, long stockId, int at = -1) => Current.Buy(hero, vendor, stockId, at);
    public Task<LedgerResult> Sell(string hero, string vendor, int slot) => Current.Sell(hero, vendor, slot);
    public Task<LedgerResult> BuyBack(string hero, string vendor, int index) => Current.BuyBack(hero, vendor, index);
    public Task<LedgerResult> Identify(string hero, int slot) => Current.Identify(hero, slot);
    public Task<LedgerResult> Repair(string hero, int slot) => Current.Repair(hero, slot);
    public Task<LedgerResult> Craft(string hero, string recipe, IReadOnlyList<int> slots) => Current.Craft(hero, recipe, slots);
    public Task<LedgerResult> Salvage(string hero, int slot) => Current.Salvage(hero, slot);
    public Task<LedgerResult> OpenCrate(string hero, int slot) => Current.OpenCrate(hero, slot);
    public Task<LedgerResult> Give(string hero, string baseId, int rarity, int itemLevel) => Current.Give(hero, baseId, rarity, itemLevel);
    public Task<bool> RecordDeath(string hero, Vector position) => Current.RecordDeath(hero, position);
    public Task<LootAnswer> LootCorpse(string hero) => Current.LootCorpse(hero);
    public Task<IReadOnlyList<FloorItem>> RecoverFloor(string hero, Vector position) => Current.RecoverFloor(hero, position);
    public LedgerCorpse? Corpse(string hero) => Current.Corpse(hero);
    public IReadOnlyList<string> CorpsesLost() => Current.CorpsesLost();
    public IReadOnlyList<string> CorpsesLost(Func<string, bool> which) => Current.CorpsesLost(which);
    public LedgerCorpse? LostAndFound(string hero) => Current.LostAndFound(hero);
    public long? ReclaimFee(string hero) => Current.ReclaimFee(hero);
    public Task<LedgerResult> Reclaim(string hero) => Current.Reclaim(hero);
    public Task<LedgerResult> Consume(string hero, int slot) => Current.Consume(hero, slot);
    public Task<LedgerResult> Wear(string hero, IReadOnlyList<WearEvents> events) => Current.Wear(hero, events);
    public Task<LedgerResult> RepairWorn(string hero, string equipSlot, WornRepair how) => Current.RepairWorn(hero, equipSlot, how);
    public Task<LedgerResult> SetDurability(string hero, string equipSlot, int durability, int maxDurability) =>
        Current.SetDurability(hero, equipSlot, durability, maxDurability);
    public void Forget(string hero) => Current.Forget(hero);
}
