using SourceSharp.Abi;
using SourceSharp.Host.Contracts;
using SourceSharp.Host.Sdk;
using TF2.Descent.Rules;
using TF2.Descent.Rules.Hero;
using TF2.Descent.Rules.Inventory;
using TF2.Descent.Rules.Items;
using TF2.Descent.Shared;

namespace TF2.Descent.Server.Items;

/// <summary>
/// The ledger over the hosting service (docs/sdk-integration.md §7). The rules decide first,
/// over the hero as the host last told it, so a refusal is the rules' own and nothing is sent;
/// a transition they allow goes to the host under the hero's lease, and only what the host did
/// is committed: a host refusal or failure changes nothing here and says why
/// (<see cref="LedgerRefusals.HostPrefix"/>). The host names items by string; this ledger names
/// each by a long (the rules' <see cref="Held.Id"/>) and keeps the map.
///
/// <para>A kill's drop is the hot path: the hero's reserve answers with no I/O, the item is on
/// the floor at once, and the reveal goes out after it. An empty tier falls back to
/// <c>MintDrops</c>. Operations the host has no call for are refused with
/// <see cref="LedgerRefusals.HostUnsupported"/>, after the rules have had their say.</para>
/// </summary>
[HotReload(HotReload.Carried, "the hosted ledger in play", By = typeof(TF2.Descent.Server.Items.ItemLedger))]
[SideService(Side.Server)]
public sealed class HostedItemLedger(IGameRules rules, IHooks<IItemLedgerHook> hooks, IHostItems host, ILog log)
    : ItemLedgerBase(rules as TF2DescentRules ?? throw new ArgumentException("the hosted ledger needs TF2.Descent's own rules", nameof(rules)), hooks)
{
    private readonly Dictionary<string, long> _ids = new(StringComparer.Ordinal);
    private readonly Dictionary<long, string> _hostIds = new();
    private readonly Dictionary<long, string> _soldTo = new();

    public override LedgerKind Kind => LedgerKind.Hosted;

    /// <summary>A hot reload (plan_descent_logic L35): which host item each id names, and who each sold item went from.</summary>
    protected override void SaveMore(ISaveWriter writer)
    {
        foreach (var (hostId, id) in _ids)
            writer.AddRow().Set("kind", "hostId").Set("host", hostId).Set("id", ItemRows.Text(id));
        foreach (var (id, hero) in _soldTo)
            writer.AddRow().Set("kind", "soldTo").Set("id", ItemRows.Text(id)).Set("hero", hero);
    }

    protected override void LoadMore(ISaveReader reader)
    {
        _ids.Clear();
        _hostIds.Clear();
        _soldTo.Clear();
        foreach (var row in reader.Rows)
        {
            string kind = row.GetString("kind");
            if (kind == "hostId")
            {
                long id = ItemRows.Long(row.GetString("id"));
                _ids[row.GetString("host")] = id;
                _hostIds[id] = row.GetString("host");
            }
            else if (kind == "soldTo")
            {
                _soldTo[ItemRows.Long(row.GetString("id"))] = row.GetString("hero");
            }
        }
    }

    /// <summary>The ledger's id for a host item, made the first time it is seen.</summary>
    public long IdOf(string hostId)
    {
        if (_ids.TryGetValue(hostId, out long id))
            return id;
        id = NextId();
        _ids[hostId] = id;
        _hostIds[id] = hostId;
        return id;
    }

    /// <summary>The host's id for a ledger id; null for one the host never named.</summary>
    public string? HostIdOf(long id) => _hostIds.GetValueOrDefault(id);

    /// <summary>The host rolls every item itself, with seeds of its own.</summary>
    protected override ulong RollSeed(string what) => 0;

    private ItemInstance? Decode(HostItem item)
    {
        try
        {
            var rolled = Rules.Items.Decode(item.Instance.Data, (int)item.Instance.SchemaVersion);
            return rolled.SchemaVersion == ItemCodec.Schema ? Rules.ItemRules.Codec.Instance(rolled) : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>A host refusal as the ledger says it: a full backpack is the rules' word for it.</summary>
    internal static string Refusal(HostRefusal r, string full = InventoryRefusals.BackpackFull) => r.Reason switch
    {
        "no_capacity" => full,
        "wrong_owner" => LedgerRefusals.WrongOwner,
        "no_australium" => LedgerRefusals.NoAustralium,
        "not_in_party" => LedgerRefusals.NotInParty,
        "already_broken" => LedgerRefusals.AlreadyBroken,
        _ => $"{LedgerRefusals.HostPrefix}{r.Error}:{r.Reason}",
    };

    /// <summary>Whether this instance is the hub, where the account's stash is loaded with a hero (the facade asks <see cref="HostService.Boot"/>).</summary>
    public Func<bool> InHub { get; set; } = () => false;

    //-------------------------------------------------------------------------
    // Loading
    //-------------------------------------------------------------------------

    protected override async Task<LedgerHero?> LoadHero(string hero)
    {
        var answer = await host.Inventory(hero, InHub());
        if (!answer.Ok)
        {
            log.Warning($"[TF2Descent] the item ledger could not load {hero}: {Refusal(answer.Refusal!)}\n");
            return null;
        }
        var character = answer.Value.Character;
        var sheet = SheetOf(character);
        var inventory = Carried(new HeroInventory { Australium = character.Australium }, answer.Value.Backpack, out int skipped);
        var stash = Slots(answer.Value.Stash, out int skippedStash);
        if (skipped + skippedStash > 0)
            log.Warning($"[TF2Descent] {hero}: {skipped + skippedStash} items of an older schema, or in no slot of ours, are not shown\n");
        return new LedgerHero(hero, sheet, inventory, new StashState { Slots = stash });
    }

    /// <summary>
    /// <paramref name="inventory"/> with what the hero carries on the host in its three containers
    /// (SDK 2.7): backpack cells, the equipment slots (the host's slot is the index in the rules'
    /// <c>EquipSlots</c>) and the belt. An item of an older schema, or in a slot the rules do not
    /// have, is skipped and counted.
    /// </summary>
    private HeroInventory Carried(HeroInventory inventory, IEnumerable<HostItem> carried, out int skipped)
    {
        var all = carried.ToList();
        var backpack = Slots(all.Where(i => i.Container == HostContainer.Backpack), out skipped);
        var belt = Slots(all.Where(i => i.Container == HostContainer.Belt && i.Slot < Rules.Inventory.BeltSlots), out int skippedBelt);
        skipped += skippedBelt + all.Count(i => i.Container == HostContainer.Belt && i.Slot >= Rules.Inventory.BeltSlots);
        var equipped = System.Collections.Immutable.ImmutableSortedDictionary<string, Held>.Empty.WithComparers(StringComparer.Ordinal);
        var names = Rules.EquipSlots;
        foreach (var item in all.Where(i => i.Container == HostContainer.Equipped))
        {
            if (item.Slot < 0 || item.Slot >= names.Count || equipped.ContainsKey(names[item.Slot]) || Decode(item) is not { } instance)
            {
                skipped++;
                continue;
            }
            equipped = equipped.Add(names[item.Slot], new Held(IdOf(item.Id), instance));
        }
        return inventory with { Backpack = backpack, Equipped = equipped, Belt = belt };
    }

    private System.Collections.Immutable.ImmutableSortedDictionary<int, Held> Slots(IEnumerable<HostItem> items, out int skipped)
    {
        var slots = System.Collections.Immutable.ImmutableSortedDictionary<int, Held>.Empty;
        skipped = 0;
        foreach (var item in items)
        {
            if (Decode(item) is not { } instance || slots.ContainsKey(item.Slot))
            {
                skipped++;
                continue;
            }
            slots = slots.Add(item.Slot, new Held(IdOf(item.Id), instance));
        }
        return slots;
    }

    private HeroSheet SheetOf(HostCharacter c)
    {
        try
        {
            if (c.Sheet.Data.Length > 0)
                return Rules.SheetCodec.Read(new CharacterSheet(c.Sheet.Data, (int)c.Sheet.SchemaVersion));
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or KeyNotFoundException)
        {
            log.Warning($"[TF2Descent] {c.Id}'s sheet does not decode ({e.Message}); a new {c.ClassName} sheet stands in\n");
        }
        return Rules.Heroes.New(c.ClassName, c.Name);
    }

    /// <summary>
    /// What the hero carries again, as the host holds it, over <paramref name="basis"/>: after an
    /// operation whose outputs the host does not all answer. The host puts a new item in its first
    /// free slot, which may lie under another item's cells: the backpack is re-packed and what moved
    /// is moved on the host (<see cref="RepackOnHost"/>).
    /// </summary>
    private async Task<Confirmed> Reloaded(LedgerHero basis, IReadOnlyList<long>? gone)
    {
        var answer = await host.Inventory(basis.Hero, false);
        if (!answer.Ok)
            return Confirmed.No(Refusal(answer.Refusal!));
        var read = basis with { Inventory = Carried(basis.Inventory, answer.Value.Backpack, out _) };
        return new Confirmed(await RepackOnHost(read, Repack(read) with { Stash = read.Stash }), null, gone);
    }

    /// <summary>A loaded hero re-packed (decision 5 of 2026-12-06), the moves made on the host too.</summary>
    protected override async Task<LedgerHero> Repacked(LedgerHero loaded) => await RepackOnHost(loaded, Repack(loaded));

    /// <summary>
    /// <paramref name="packed"/> (the rules' re-pack of <paramref name="read"/>) written to the host:
    /// each backpack item whose key changed is moved there (SDK 2.7 <c>Move</c>), in the re-pack's
    /// order, so no move lands on a key the host still holds; a stash item, which the host moves
    /// only between the stash and the backpack, goes out to the backpack and back in at its new key
    /// (<c>StashMove</c> twice). A move the host refuses is logged and what the hero carries is the
    /// host's again (read back), overlaps and all, until the next load.
    /// </summary>
    private async Task<LedgerHero> RepackOnHost(LedgerHero read, LedgerHero packed)
    {
        if (ReferenceEquals(read.Inventory.Backpack, packed.Inventory.Backpack) && ReferenceEquals(read.Stash.Slots, packed.Stash.Slots))
            return packed;
        string hero = read.Hero;
        var was = read.Inventory.Backpack.ToDictionary(p => p.Value.Id, p => p.Key);
        foreach (var (key, held) in packed.Inventory.Backpack.OrderBy(p => p.Key))
        {
            if (was.GetValueOrDefault(held.Id, key) == key)
                continue;
            if (await MoveOnHost(hero, held.Id, HostContainer.Backpack, key) is { } why)
                return await Unpacked(read, why);
        }
        var stashWas = read.Stash.Slots.ToDictionary(p => p.Value.Id, p => p.Key);
        foreach (var (key, held) in packed.Stash.Slots.OrderBy(p => p.Key))
        {
            if (stashWas.GetValueOrDefault(held.Id, key) == key)
                continue;
            var r = await host.StashMove(hero, HostId(held.Id), false, -1);
            if (r.Ok)
                r = await host.StashMove(hero, HostId(held.Id), true, key);
            if (!r.Ok)
                return await Unpacked(read, Refusal(r.Refusal!));
        }
        log.Msg($"[TF2Descent] {hero}: the backpack and stash were re-packed by item size\n");
        return packed;
    }

    /// <summary>A re-pack the host refused part of: what the hero carries as the host holds it now, not re-packed.</summary>
    private async Task<LedgerHero> Unpacked(LedgerHero read, string why)
    {
        log.Warning($"[TF2Descent] {read.Hero}: a re-pack by item size was refused ({why}); the host's places stand\n");
        var answer = await host.Inventory(read.Hero, InHub());
        if (!answer.Ok)
            return read;
        return read with
        {
            Inventory = Carried(read.Inventory, answer.Value.Backpack, out _),
            Stash = InHub() ? new StashState { Slots = Slots(answer.Value.Stash, out _) } : read.Stash,
        };
    }

    /// <summary>
    /// A later step of an operation the host carried out in parts was refused (<paramref name="refusal"/>):
    /// what the hero carries is read back from the host and committed, so the ledger holds what the
    /// host does, and the operation is refused with the host's reason.
    /// </summary>
    private async Task<Confirmed> Resynced(LedgerHero before, string refusal)
    {
        if (await Reloaded(before, []) is { After: { } after })
            Commit("resync", before, after, []);
        return Confirmed.No(refusal);
    }

    private string HostId(long id) => HostIdOf(id) ?? "";

    /// <summary>Moves one item into a slot of a container on the host; the refusal as the ledger says it, or null.</summary>
    private async Task<string?> MoveOnHost(string hero, long id, HostContainer container, int slot)
    {
        var r = await host.Move(hero, HostId(id), container, slot);
        return r.Ok ? null : Refusal(r.Refusal!);
    }

    /// <summary>The backpack slot <paramref name="id"/> sits in after <paramref name="predicted"/>.</summary>
    private static int BackpackSlotOf(LedgerHero predicted, long id) => predicted.Inventory.Backpack.First(p => p.Value.Id == id).Key;

    /// <summary><paramref name="predicted"/> with the item <paramref name="id"/> as the host answered it, where it is (worn, carried, belted).</summary>
    private LedgerHero WithAnswered(LedgerHero predicted, long id, HostItem answered)
    {
        if (Decode(answered) is not { } item)
            return predicted;
        var inv = predicted.Inventory;
        foreach (var p in inv.Equipped.Where(p => p.Value.Id == id))
            return predicted with { Inventory = inv with { Equipped = inv.Equipped.SetItem(p.Key, p.Value with { Item = item }) } };
        foreach (var p in inv.Backpack.Where(p => p.Value.Id == id))
            return predicted with { Inventory = inv with { Backpack = inv.Backpack.SetItem(p.Key, p.Value with { Item = item }) } };
        foreach (var p in inv.Belt.Where(p => p.Value.Id == id))
            return predicted with { Inventory = inv with { Belt = inv.Belt.SetItem(p.Key, p.Value with { Item = item }) } };
        return predicted;
    }

    //-------------------------------------------------------------------------
    // Placing what the host answered
    //-------------------------------------------------------------------------

    /// <summary><paramref name="predicted"/> with the item <paramref name="id"/> in the backpack slot the host put it in.</summary>
    private static LedgerHero InBackpack(LedgerHero predicted, long id, int slot, ItemInstance? changed = null)
    {
        var inventory = predicted.Inventory;
        var at = inventory.Backpack.FirstOrDefault(p => p.Value.Id == id);
        if (at.Value is null)
            return predicted;
        var held = changed is null ? at.Value : at.Value with { Item = changed };
        var backpack = inventory.Backpack.Remove(at.Key);
        if (backpack.ContainsKey(slot))
            return predicted;   // the host's slot is one the rules would not have: keep the rules' (a reload sets it right)
        return predicted with { Inventory = inventory with { Backpack = backpack.Add(slot, held) } };
    }

    /// <summary>
    /// The item <paramref name="id"/> the host put in backpack slot <paramref name="hostSlot"/> (its
    /// first free one, a pickup's, a buy's, a withdrawal's), moved on to the cell the rules chose
    /// (the first fit, <paramref name="predicted"/>'s) when they differ: the host keys by slot and
    /// knows no sizes. A refused move resyncs from the host.
    /// </summary>
    private async Task<Confirmed> Placed(LedgerHero before, LedgerHero predicted, long id, int hostSlot)
    {
        int at = predicted.Inventory.Backpack.FirstOrDefault(p => p.Value.Id == id, new(-1, null!)).Key;
        if (at < 0 || at == hostSlot)
            return new Confirmed(predicted, null);
        if (await MoveOnHost(before.Hero, id, HostContainer.Backpack, at) is { } why)
            return await Resynced(before, why);
        return new Confirmed(predicted, null);
    }

    private static LedgerHero InStash(LedgerHero predicted, long id, int slot)
    {
        var at = predicted.Stash.Slots.FirstOrDefault(p => p.Value.Id == id);
        if (at.Value is null || (at.Key != slot && predicted.Stash.Slots.ContainsKey(slot)))
            return predicted;
        return predicted with { Stash = new StashState { Slots = predicted.Stash.Slots.Remove(at.Key).Add(slot, at.Value) } };
    }

    private static Confirmed Unsupported => Confirmed.No(LedgerRefusals.HostUnsupported);

    protected override async Task<Confirmed> Confirm(Op op, LedgerHero before, LedgerHero predicted)
    {
        string hero = before.Hero;
        switch (op.Name)
        {
            case "claim":
            {
                var r = await host.Claim(hero, HostIdOf(op.Id) ?? "");
                return r.Ok ? await Placed(before, predicted, op.Id, r.Value.Slot) : Confirmed.No(Refusal(r.Refusal!));
            }
            case "drop":
            {
                var r = await host.Drop(hero, HostIdOf(op.Id) ?? "", op.Position);
                return r.Ok ? new Confirmed(predicted, null) : Confirmed.No(Refusal(r.Refusal!));
            }
            case "move":
                return await MoveInBackpack(op, before, predicted);
            case "stack":
                // A backpack stack into another: SDK 2.8's Merge, the rules' own arithmetic.
                return await MergeOnHost(hero, before.Inventory.Backpack[op.Slot].Id, before.Inventory.Backpack[op.To].Id, predicted);
            case "deposit":
            {
                // The stash cell the rules chose (the first fit), named: the host keys by slot and knows no sizes.
                long id = before.Inventory.Backpack[op.Slot].Id;
                int at = predicted.Stash.Slots.FirstOrDefault(p => p.Value.Id == id, new(-1, null!)).Key;
                var r = await host.StashMove(hero, HostIdOf(id) ?? "", true, at);
                return r.Ok ? new Confirmed(InStash(predicted, id, r.Value.Slot), null) : Confirmed.No(Refusal(r.Refusal!, InventoryRefusals.StashFull));
            }
            case "withdraw":
            {
                long id = before.Stash.Slots[op.Slot].Id;
                var r = await host.StashMove(hero, HostIdOf(id) ?? "", false, -1);
                return r.Ok ? await Placed(before, predicted, id, r.Value.Slot) : Confirmed.No(Refusal(r.Refusal!));
            }
            case "buy":
            {
                var r = await host.Buy(hero, HostIdOf(op.Id) ?? "", op.Text!);
                return r.Ok ? await Placed(before, predicted, op.Id, r.Value.Slot) : Confirmed.No(Refusal(r.Refusal!));
            }
            case "sell":
            {
                long id = before.Inventory.Backpack[op.Slot].Id;
                var r = await host.Sell(hero, HostIdOf(id) ?? "", op.Text!);
                if (!r.Ok)
                    return Confirmed.No(Refusal(r.Refusal!));
                _soldTo[id] = op.Text!;
                return new Confirmed(predicted with { Inventory = predicted.Inventory with { Australium = r.Value } }, null);
            }
            case "buy_back":
            {
                long id = before.Inventory.BuyBack[op.Slot].Id;
                // The host keeps buy-back per vendor: ask the one the item was sold to.
                var r = await host.BuyBack(hero, HostIdOf(id) ?? "", _soldTo.GetValueOrDefault(id, op.Text!));
                if (!r.Ok)
                    return Confirmed.No(Refusal(r.Refusal!));
                _soldTo.Remove(id);
                return await Placed(before, predicted, id, r.Value.Slot);
            }
            case "identify" or "repair":
            {
                var r = op.Name == "identify" ? await host.Identify(hero, HostIdOf(op.Id) ?? "") : await host.Repair(hero, HostIdOf(op.Id) ?? "");
                if (!r.Ok)
                    return Confirmed.No(Refusal(r.Refusal!));
                return new Confirmed(InBackpack(predicted, op.Id, r.Value.Slot, Decode(r.Value)), null);
            }
            case "craft" or "salvage" or "crate":
            {
                if (op.Name == "craft")
                {
                    var r = await host.Craft(hero, op.Text!, [.. op.Slots!.Select(s => HostIdOf(before.Inventory.Backpack[s].Id) ?? "")]);
                    if (!r.Ok)
                        return Confirmed.No(Refusal(r.Refusal!));
                }
                else
                {
                    string id = HostIdOf(before.Inventory.Backpack[op.Slot].Id) ?? "";
                    var refusal = op.Name == "salvage"
                        ? (await host.Salvage(hero, id)).Refusal
                        : (await host.OpenCrate(hero, id)).Refusal;
                    if (refusal is not null)
                        return Confirmed.No(Refusal(refusal));
                }
                // The host answers one output of a recipe or a crate; the backpack as it holds it says all.
                return await Reloaded(predicted, null);
            }
            case "equip":
                return await Equip(op, before, predicted);
            case "unequip":
            {
                long id = before.Inventory.Equipped[op.Text!].Id;
                return await MoveOnHost(hero, id, HostContainer.Backpack, BackpackSlotOf(predicted, id)) is { } why
                    ? Confirmed.No(why) : new Confirmed(predicted, null);
            }
            case "to_belt":
            {
                // Onto a belt slot holding the same potion the rules merge the stacks: SDK 2.8's Merge.
                long id = before.Inventory.Backpack[op.Slot].Id;
                if (before.Inventory.Belt.TryGetValue(op.To, out var there))
                    return await MergeOnHost(hero, id, there.Id, predicted);
                return await MoveOnHost(hero, id, HostContainer.Belt, op.To) is { } why
                    ? Confirmed.No(why) : new Confirmed(predicted, null);
            }
            case "from_belt":
            {
                long id = before.Inventory.Belt[op.Slot].Id;
                return await MoveOnHost(hero, id, HostContainer.Backpack, BackpackSlotOf(predicted, id)) is { } why
                    ? Confirmed.No(why) : new Confirmed(predicted, null);
            }
            case "drink":
                return await Drink(op, before, predicted);
            case "consume":
            {
                long id = before.Inventory.Backpack[op.Slot].Id;
                var r = await host.Consume(hero, HostId(id), 1);
                return r.Ok ? new Confirmed(Used(predicted, id, r.Value), null) : Confirmed.No(Refusal(r.Refusal!));
            }
            case "wear":
                return await Wear(op, before, predicted);
            case "repair_worn":
            {
                // The Engineer's repair is the host's town repair (hub only, priced by the rules over the hero's sheet,
                // contract 1.2). The dev command's waiver has no call: only a hero whose perks waive the price (the
                // rules' town_free, which the host reads from his sheet) repairs free on the host.
                if (op.To == (int)WornRepair.TownUncharged && !Rules.TownFree(before.Sheet))
                    return Unsupported;
                var r = await host.Repair(hero, HostId(op.Id), HostRepairKind.Town, null);
                return r.Ok ? new Confirmed(WithAnswered(predicted, op.Id, r.Value), null) : Confirmed.No(Refusal(r.Refusal!));
            }
            case "field_repair_worn":
            {
                // The kit the rules chose (op.Slot) is used up by the host in the same write.
                var r = await host.Repair(hero, HostId(op.Id), HostRepairKind.Field, HostId(before.Inventory.Backpack[op.Slot].Id));
                return r.Ok ? new Confirmed(WithAnswered(predicted, op.Id, r.Value), null) : Confirmed.No(Refusal(r.Refusal!));
            }
            default:
                // give, australium and set_durability: no host call carries them.
                return Unsupported;
        }
    }

    /// <summary>
    /// A move within the backpack (decision 4 of 2026-12-06), as the rules made it: onto free cells,
    /// one <c>Move</c>; onto one item keyed at the target, SDK 2.8's <c>Swap</c> (one write: each
    /// takes the other's key); onto one item keyed elsewhere under the target, the moved item first
    /// and the displaced one into the cell it left (two writes, the host checking keys only; a
    /// refusal of the second resyncs from the host).
    /// </summary>
    private async Task<Confirmed> MoveInBackpack(Op op, LedgerHero before, LedgerHero predicted)
    {
        string hero = before.Hero;
        long id = before.Inventory.Backpack[op.Slot].Id;
        var displaced = before.Inventory.Backpack
            .Where(p => p.Value.Id != id && predicted.Inventory.Backpack.TryGetValue(op.Slot, out var now) && now.Id == p.Value.Id)
            .Select(p => (KeyValuePair<int, Held>?)p).FirstOrDefault();
        if (displaced is not { } other)
            return await MoveOnHost(hero, id, HostContainer.Backpack, op.To) is { } why ? Confirmed.No(why) : new Confirmed(predicted, null);
        if (other.Key == op.To)
            return await SwapOnHost(hero, id, other.Value.Id) is { } refused ? Confirmed.No(refused) : new Confirmed(predicted, null);
        if (await MoveOnHost(hero, id, HostContainer.Backpack, op.To) is { } first)
            return Confirmed.No(first);
        if (await MoveOnHost(hero, other.Value.Id, HostContainer.Backpack, op.Slot) is { } second)
            return await Resynced(before, second);
        return new Confirmed(predicted, null);
    }

    /// <summary>Two carried items exchange their container and slot on the host (SDK 2.8 <c>Swap</c>); the refusal as the ledger says it, or null.</summary>
    private async Task<string?> SwapOnHost(string hero, long a, long b)
    {
        var r = await host.Swap(hero, HostId(a), HostId(b));
        return r.Ok ? null : Refusal(r.Refusal!);
    }

    /// <summary>
    /// <paramref name="from"/>'s stack into <paramref name="into"/>'s on the host (SDK 2.8 <c>Merge</c>,
    /// the rules' <c>Merge</c>): <paramref name="predicted"/> is the rules' own merge, with the two
    /// stacks as the host answered them (what is left of the source, or nothing when it was used up).
    /// </summary>
    private async Task<Confirmed> MergeOnHost(string hero, long from, long into, LedgerHero predicted)
    {
        var r = await host.Merge(hero, HostId(from), HostId(into));
        if (!r.Ok)
            return Confirmed.No(Refusal(r.Refusal!));
        var after = predicted;
        if (r.Value is [{ } intoAfter, { } fromAfter])
        {
            after = WithAnswered(after, into, intoAfter);
            if (fromAfter.State != HostItemState.Consumed)
                after = WithAnswered(after, from, fromAfter);
        }
        return new Confirmed(after, null);
    }

    /// <summary>
    /// An equip on the host (SDK 2.7 <c>Move</c> into the slot's index): the item from its backpack
    /// cell into the equipment slot. An item worn there is swapped out (SDK 2.8 <c>Swap</c>, one
    /// write: the worn item takes the new one's cell, so a full backpack is no obstacle); when the
    /// rules put it elsewhere (the new one came from a withdraw-only cell) it moves on there, a
    /// refusal of that second call resyncing from the host.
    /// </summary>
    private async Task<Confirmed> Equip(Op op, LedgerHero before, LedgerHero predicted)
    {
        string hero = before.Hero, slot = op.Text!;
        int index = Rules.EquipSlots.ToList().IndexOf(slot);
        long id = before.Inventory.Backpack[op.Slot].Id;
        if (!before.Inventory.Equipped.TryGetValue(slot, out var old))
            return await MoveOnHost(hero, id, HostContainer.Equipped, index) is { } why ? Confirmed.No(why) : new Confirmed(predicted, null);

        if (await SwapOnHost(hero, id, old.Id) is { } refused)
            return Confirmed.No(refused);
        int to = BackpackSlotOf(predicted, old.Id);
        if (to != op.Slot && await MoveOnHost(hero, old.Id, HostContainer.Backpack, to) is { } back)
            return await Resynced(before, back);
        return new Confirmed(predicted, null);
    }

    /// <summary><paramref name="predicted"/> with the item <paramref name="id"/> as the host left it after a use: gone, or its count lowered.</summary>
    private LedgerHero Used(LedgerHero predicted, long id, HostItem after) =>
        after.State == HostItemState.Consumed ? predicted : WithAnswered(predicted, id, after);

    /// <summary>
    /// A potion drunk from the belt (SDK 2.7 <c>Consume</c>); when the rules refill the emptied belt
    /// slot from the backpack, the refill is moved onto the belt too.
    /// </summary>
    private async Task<Confirmed> Drink(Op op, LedgerHero before, LedgerHero predicted)
    {
        string hero = before.Hero;
        long id = before.Inventory.Belt[op.Slot].Id;
        var r = await host.Consume(hero, HostId(id), 1);
        if (!r.Ok)
            return Confirmed.No(Refusal(r.Refusal!));
        if (predicted.Inventory.Belt.TryGetValue(op.Slot, out var refill) && refill.Id != id
            && await MoveOnHost(hero, refill.Id, HostContainer.Belt, op.Slot) is { } why)
            return await Resynced(before, why);
        return new Confirmed(Used(predicted, id, r.Value), null);
    }

    /// <summary>The most items one wear write carries (the host's limit).</summary>
    public const int WearBatch = 64;

    /// <summary>
    /// Wear (SDK 2.7 <c>Wear</c>): each item the hero still wears or carries, its events summed into
    /// the one amount that wears it (a weapon's uses, armour's hits: <c>Durability.Amount</c>), in
    /// writes of at most <see cref="WearBatch"/>; an item no event wears is not sent. The items come
    /// back as the host left them.
    /// </summary>
    private async Task<Confirmed> Wear(Op op, LedgerHero before, LedgerHero predicted)
    {
        var carried = before.Inventory.Equipped.Values.Concat(before.Inventory.Backpack.Values).ToDictionary(h => h.Id);
        var amounts = new Dictionary<long, int>();
        foreach (var e in op.Wear ?? [])
            if (carried.TryGetValue(e.ItemId, out var held))
                amounts[e.ItemId] = amounts.GetValueOrDefault(e.ItemId) + Rules.ItemRules.Durability.Amount(held.Item, e.Uses, e.Hits);
        var entries = amounts.Where(p => p.Value > 0).Select(p => new HostWear(HostId(p.Key), p.Value)).ToList();
        var after = predicted;
        foreach (var batch in entries.Chunk(WearBatch))
        {
            var r = await host.Wear(before.Hero, batch);
            if (!r.Ok)
                return Confirmed.No(Refusal(r.Refusal!));
            foreach (var answered in r.Value)
                after = WithAnswered(after, IdOf(answered.Id), answered);
        }
        return new Confirmed(after, null);
    }

    /// <summary>The host prices with no stat of the buyer's: his price stats move nothing here.</summary>
    protected override bool BuyerPricing => false;

    /// <summary>The host's stock is asked each time (it restocks by its own rules).</summary>
    protected override bool KeepsStock => false;

    /// <summary>
    /// A potion gained stays in the backpack cell the host put it in: the host lands every pickup
    /// and buy in the backpack (SDK 2.7), a stow onto the belt is a move of its own
    /// (<see cref="IItemLedger.ToBelt"/>), and a merge into a belt stack has no host call.
    /// </summary>
    protected override bool StowsPotions => false;

    protected override async Task<VendorAnswer> RollStock(LedgerHero hero, string vendor, long restock)
    {
        var r = await host.VendorStock(vendor);
        if (!r.Ok)
            return new VendorAnswer(false, Refusal(r.Refusal!), []);
        var items = new List<VendorItem>();
        foreach (var item in r.Value)
            if (Decode(item) is { } instance)
                items.Add(new VendorItem(IdOf(item.Id), instance, Rules.Pricing.Price(instance, PriceKind.Buy)));
        return new VendorAnswer(true, null, items);
    }

    //-------------------------------------------------------------------------
    // Drops
    //-------------------------------------------------------------------------

    private FloorItem? OnFloor(HostItem item, string fallbackHero, Vector position) =>
        Decode(item) is { } instance
            ? Place(new FloorItem(IdOf(item.Id), instance, string.IsNullOrEmpty(item.ForCharacter) ? fallbackHero : item.ForCharacter, position))
            : null;

    public override async Task<DropResult> KillDrop(KillDrop kill)
    {
        if (kill.Tier < 0)
            return DropResult.Nothing;
        var party = kill.Party ?? [];
        if (await host.TakeReserved(kill.Hero, kill.Tier) is { } reserved)
        {
            if (OnFloor(reserved, kill.Hero, kill.Position) is not { } placed)
                return DropResult.Refused(LedgerRefusals.HostPrefix + "undecodable");
            _ = Reveal(kill, reserved, placed, party);
            return new DropResult(true, null, [placed]);
        }
        var minted = await host.MintDrops(kill.Hero, kill.KillSeq, kill.Robot, kill.Tier, party, kill.Position);
        if (!minted.Ok)
            return DropResult.Refused(Refusal(minted.Refusal!));
        return new DropResult(true, null, [.. minted.Value.Select(i => OnFloor(i, kill.Hero, kill.Position)).OfType<FloorItem>()]);
    }

    /// <summary>The reveal, after the item is on the floor; a reveal the host refuses (a forged one, destroyed there) takes it off the floor.</summary>
    private async Task Reveal(KillDrop kill, HostItem item, FloorItem placed, IReadOnlyList<string> party)
    {
        try
        {
            var r = await host.Reveal(kill.Hero, item, kill.KillSeq, kill.Robot, party, kill.Position);
            if (!r.Ok)
            {
                Unplace(placed.Id);
                log.Warning($"[TF2Descent] reveal of kill {kill.KillSeq} for {kill.Hero} refused: {Refusal(r.Refusal!)}\n");
                return;
            }
            // SDK 2.8's Reveal credits nothing (the SDK sets australium_pile): a kill's Australium is its pile's
            // (KillAustralium), paid to the party when one of them picks it up (ClaimAustralium).
            if (r.Value.AustraliumBooked != 0)
                log.Warning($"[TF2Descent] reveal of kill {kill.KillSeq} for {kill.Hero} booked {r.Value.AustraliumBooked} Australium: a 2.8 reveal books none\n");
        }
        catch (Exception e)
        {
            log.Warning($"[TF2Descent] reveal of kill {kill.KillSeq} for {kill.Hero} failed: {e.Message}\n");
        }
    }

    /// <summary>
    /// The host's floor items for <paramref name="hero"/> (his, or nobody's) that are not on this
    /// floor, put on it at <paramref name="position"/> (plan X6: <c>Items.ListWorldItems</c> after a
    /// restart on the same instance). Piles stay with the host: a pile's killer is not listed. A
    /// list the host refuses is logged and recovers nothing.
    /// </summary>
    public override async Task<IReadOnlyList<FloorItem>> RecoverFloor(string hero, Vector position)
    {
        var listed = await host.ListWorldItems();
        if (!listed.Ok)
        {
            log.Warning($"[TF2Descent] the floor's items for {hero} could not be listed: {Refusal(listed.Refusal!)}\n");
            return [];
        }
        var onFloor = Floor.Select(f => f.Id).ToHashSet();
        var recovered = new List<FloorItem>();
        foreach (var item in listed.Value)
        {
            if (item.IsAustraliumPile || item.State is not (HostItemState.Live or HostItemState.Unspecified)
                || (item.ForCharacter.Length > 0 && item.ForCharacter != hero) || onFloor.Contains(IdOf(item.Id)))
                continue;
            if (OnFloor(item, hero, position) is { } placed)
                recovered.Add(placed);
        }
        if (recovered.Count > 0)
            log.Msg($"[TF2Descent] recovered {recovered.Count} of the host's floor items for {hero}\n");
        return recovered;
    }

    /// <summary>
    /// A kill's potion (SDK 2.10.1 <c>MintDrops</c> at <see cref="KillTiers.Potion"/> under the hero's lease): the host
    /// replays the seat's roll (the rules' <c>KillPotion</c>) and mints the potion it gave, which is put on this floor
    /// for him as a fallback item is. The game's potion is not sent: the host's answer is the potion.
    /// </summary>
    public override async Task<DropResult> PotionDrop(PotionDrop drop)
    {
        var minted = await host.MintDrops(drop.Hero, drop.KillSeq, drop.Robot, KillTiers.Potion, drop.Party ?? [], drop.Position);
        if (!minted.Ok)
            return DropResult.Refused(Refusal(minted.Refusal!));
        return new DropResult(true, null, [.. minted.Value.Select(i => OnFloor(i, drop.Hero, drop.Position)).OfType<FloorItem>()]);
    }

    /// <summary>
    /// A container opened by its hero (SDK 2.7 <c>OpenContainer</c>, numbered <see cref="ContainerDrop.Seq"/>):
    /// the host replays the rules' roll (<c>ContainerDrops</c>) and mints it to this floor for him,
    /// once per container and hero (a second open is refused <c>already_opened</c>); what it minted
    /// is placed here for him to claim. The game's own roll is not sent: the host rolls. A drop with
    /// no number (a breakable's, whose roll is keyed by its marker, which the host does not know) is
    /// refused, nothing asked.
    /// </summary>
    public override async Task<DropResult> ContainerDrop(ContainerDrop drop)
    {
        if (drop.Seq is not { } seq)
            return DropResult.Refused(LedgerRefusals.HostUnsupported);
        var opened = await host.OpenContainer(drop.Hero, seq);
        if (!opened.Ok)
            return DropResult.Refused(Refusal(opened.Refusal!));
        return new DropResult(true, null, [.. opened.Value.Select(i => OnFloor(i, drop.Hero, drop.Position)).OfType<FloorItem>()]);
    }

    /// <summary>
    /// A kill's pile (SDK 2.8 <c>KillAustralium</c> under the killer's lease): the host replays the
    /// kill's roll and its pile, the roll's Australium, is put on this floor under a ledger id. The
    /// game's own roll is not sent: the host's answer is the pile.
    /// </summary>
    public override async Task<PileAnswer> KillAustralium(KillPile kill)
    {
        var r = await host.KillAustralium(kill.Killer, kill.KillSeq, kill.Robot, kill.PartySize, kill.Position);
        if (!r.Ok)
            return new PileAnswer(false, Refusal(r.Refusal!), null);
        return new PileAnswer(true, null, PlacePile(new AustraliumPile(IdOf(r.Value.Id), r.Value.Count, kill.Killer)));
    }

    /// <summary>
    /// The pile picked up (SDK 2.8 <c>ClaimAustralium</c> under the claimer's lease): the host pays
    /// every member of the killer's party leased on this level his share at once (its parties and
    /// leases decide who; <paramref name="members"/> is not sent), and each credit is put in that
    /// hero's purse here when he is in memory (else his next load reads it).
    /// </summary>
    public override async Task<PileTake> ClaimAustralium(string hero, long pileId, IReadOnlyList<string> members)
    {
        if (PileOf(pileId) is null)
            return PileTake.Refused(LedgerRefusals.NotOnFloor);
        var r = await host.ClaimAustralium(hero, HostId(pileId));
        if (!r.Ok)
            return PileTake.Refused(Refusal(r.Refusal!));
        UnplacePile(pileId);
        var credits = new List<PileCredit>();
        foreach (var c in r.Value)
        {
            credits.Add(new PileCredit(c.CharacterId, c.Amount));
            if (c.Amount > 0)
                await Credit(c.CharacterId, c.Amount, "australium_pile", load: false);
        }
        return new PileTake(true, null, credits);
    }

    /// <summary>
    /// A numbered breakable broken by one hero (SDK 2.8 <c>Break</c> under his lease): the host replays
    /// the rules' roll for him and credits its Australium (put in his purse here too); its items are
    /// placed on this floor for him. <c>already_broken</c> the second time.
    /// </summary>
    public override async Task<BreakAnswer> Break(BreakDrop drop)
    {
        var r = await host.Break(drop.Hero, drop.Seq);
        if (!r.Ok)
            return BreakAnswer.Refused(Refusal(r.Refusal!));
        if (r.Value.Australium > 0)
            await Credit(drop.Hero, r.Value.Australium, "breakable_australium", load: false);
        return new BreakAnswer(true, null, r.Value.Australium, [.. r.Value.Items.Select(i => OnFloor(i, drop.Hero, drop.Position)).OfType<FloorItem>()]);
    }

    public override async Task<DropResult> BossDrop(BossDrop boss)
    {
        if (boss.Heroes.Count == 0)
            return DropResult.Nothing;
        var minted = await host.MintDrops(boss.Heroes[0], boss.KillSeq, boss.Robot, -1, [.. boss.Heroes.Skip(1)], boss.Position);
        if (!minted.Ok)
            return DropResult.Refused(Refusal(minted.Refusal!));
        return new DropResult(true, null, [.. minted.Value.Select(i => OnFloor(i, boss.Heroes[0], boss.Position)).OfType<FloorItem>()]);
    }

    //-------------------------------------------------------------------------
    // Death
    //-------------------------------------------------------------------------

    /// <summary>
    /// <c>IHostItems.RecordDeath</c> (the host link's). SDK 2.9 (plan L26): taken, everything the
    /// hero carried is the corpse's, his Australium stays his, and the host minted the class's
    /// starting kit to him in the same write (a hardcore hero none). What he holds now is read back
    /// from the host's backpack, so the ledger holds the host's kit and the game gives no second.
    /// A read that fails leaves him holding nothing until the next read (his purse kept).
    /// </summary>
    public override Task<bool> RecordDeath(string hero, Vector position) => Serial(hero, async () =>
    {
        bool taken = await host.RecordDeath(hero, position);
        if (taken && Find(hero) is { } h)
        {
            var after = await Reloaded(h, []) is { After: { } read }
                ? read
                : h with
                {
                    Inventory = h.Inventory with
                    {
                        Backpack = h.Inventory.Backpack.Clear(),
                        Equipped = h.Inventory.Equipped.Clear(),
                        Belt = h.Inventory.Belt.Clear(),
                    },
                };
            Commit("death", h, after, []);
        }
        return taken;
    });

    /// <summary><c>IHostItems.LootCorpse</c> (the host link's); what came back is read from the host's backpack.</summary>
    public override Task<LootAnswer> LootCorpse(string hero) => Serial(hero, async () =>
    {
        var answer = await host.LootCorpse(hero);
        if (answer.Ok && Find(hero) is { } h && await Reloaded(h, []) is { After: { } after })
            Commit("loot_corpse", h, after, []);
        return answer;
    });
}
