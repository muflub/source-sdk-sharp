using System.Collections.Immutable;
using System.Globalization;
using System.Text;

using SourceSharp.Abi;
using SourceSharp.Shared;

using SourceSharp.Host.Contracts;
using TF2.Descent.Rules.Inventory;
using TF2.Descent.Rules.Items;
using TF2.Descent.Server.Items;
using TF2.Descent.Server.Save;
using TF2.Descent.Shared;
using TF2.Descent.Tests.Hero;

using Xunit;

namespace TF2.Descent.Tests.Save;

/// <summary>
/// Unhosted play keeps the hero (the user's ruling, 2026-12-06): what one process saved, the next
/// one loads, through the sheets and the in-memory ledger; a save that cannot be read is kept
/// aside and said; a fresh start retires the save; each checkout's game dir has its own.
/// </summary>
public sealed class UnhostedSaveFacts : IDisposable
{
    private readonly SaveRig _rig = new();

    public void Dispose() => _rig.Dispose();

    /// <summary>Every item a hero has, by place, as the codec writes it (ids are a process's own, so they are left out), and his Australium.</summary>
    private static List<string> Held(LedgerHero h) =>
    [
        .. h.Inventory.Backpack.Select(p => $"backpack {p.Key}: {Json(p.Value.Item)}"),
        .. h.Inventory.Equipped.Select(p => $"equipped {p.Key}: {Json(p.Value.Item)}"),
        .. h.Inventory.Belt.Select(p => $"belt {p.Key}: {Json(p.Value.Item)}"),
        .. h.Stash.Slots.Select(p => $"stash {p.Key}: {Json(p.Value.Item)}"),
        .. h.Inventory.BuyBack.Select((b, i) => $"buy-back {i}: {Json(b.Item)}"),
        $"australium {h.Inventory.Australium}",
    ];

    private static string Json(ItemInstance item) => Encoding.UTF8.GetString(ItemCodec.Encode(item));

    private static string Sheet(TF2.Descent.Rules.Hero.HeroSheet sheet) =>
        Encoding.UTF8.GetString(TF2.Descent.Rules.Sheets.SheetCodec.Encode(sheet));

    private static int SlotOf(LedgerHero h, string baseId) => h.Inventory.Backpack.First(p => p.Value.Item.BaseId == baseId).Key;

    /// <summary>A hero who has played: levelled with a depth reached, an item picked up, his launcher equipped, his shotgun stashed, his shovel sold, Australium earned.</summary>
    private async Task<SaveRig.Session> Played()
    {
        var s = _rig.Start();
        await s.Join();
        var rules = _rig.Hero.Rules;
        Assert.True(s.Sheets.Apply(HeroRig.Index, sheet => _rig.Hero.AtLevel(sheet, 5) with { ReachedDepth = 3 }).Ok);
        Assert.True((await s.Ledger.Give(s.Key, "black_box", 1, 12)).Ok);
        Assert.True((await s.Ledger.Equip(s.Key, SlotOf(s.Hero, "rocket_launcher"), "primary")).Ok);
        Assert.True((await s.Ledger.Deposit(s.Key, SlotOf(s.Hero, "shotgun"))).Ok);
        Assert.True((await s.Ledger.Sell(s.Key, "saxton", SlotOf(s.Hero, "shovel"))).Ok);
        Assert.True((await s.Ledger.CollectAustralium(s.Key, 500)).Ok);
        Assert.Equal(5, s.Sheets.Of(HeroRig.Index)!.Level);
        Assert.NotEqual(0, rules.Heroes.XpAtLevel(5));
        return s;
    }

    /// <summary>The ledger's carry as the reload's participant writes it (ItemLedger.OnSave).</summary>
    private sealed class LedgerCarrier(ItemLedgerBase ledger) : ISaveCustom
    {
        public void OnSave(ISaveWriter writer) => ledger.SaveImage(writer);
        public void OnRestore(ISaveReader reader) => ledger.LoadImage(reader);
    }

    /// <summary>A hot reload of <paramref name="before"/>: a new process's services, the sheets and the ledger carried into them (plan_descent_logic L35).</summary>
    private SaveRig.Session Reloaded(SaveRig.Session before)
    {
        var after = _rig.Start();
        TF2.Descent.Tests.Reload.CarryRig.Carry(before.Sheets, after.Sheets);
        TF2.Descent.Tests.Reload.CarryRig.Carry(new LedgerCarrier(before.Ledger), new LedgerCarrier(after.Ledger));
        return after;
    }

    [Fact]
    public async Task A_change_after_a_hot_reload_is_saved_for_the_carried_player()
    {
        var first = await Played();
        first.Saving.SaveAll("a fact");
        var second = Reloaded(first);

        second.Saving.OnClientCarried(HeroRig.Index);
        Assert.True((await second.Ledger.CollectAustralium(second.Key, 77)).Ok);
        second.Saving.OnThink(UnhostedSaving.Debounce + 0.1f);

        Assert.Equal(1, second.Saving.Writes);
        var third = _rig.Start();
        Assert.Equal(Held(second.Hero), Held(await third.Join()));
        Assert.Equal(first.Hero.Inventory.Australium + 77, third.Hero.Inventory.Australium);
    }

    [Fact]
    public async Task A_change_after_a_hot_reload_with_no_carried_player_is_not_saved()
    {
        // The negative control: the reload before the carry, which held nobody for the save.
        var first = await Played();
        first.Saving.SaveAll("a fact");
        var second = Reloaded(first);

        Assert.True((await second.Ledger.CollectAustralium(second.Key, 77)).Ok);
        second.Saving.OnThink(UnhostedSaving.Debounce + 0.1f);

        Assert.Equal(0, second.Saving.Writes);
    }

    [Fact]
    public async Task A_hot_reload_leaves_the_save_as_it_was()
    {
        // What the reloaded build writes at its shutdown holds what the build before saved: the
        // same sheet and every item where it was (a reload that read the hero again from his save
        // would hold the same; one that made a new hero would not).
        var first = await Played();
        first.Saving.SaveAll("a fact");
        var held = Held(first.Hero);
        string sheet = Sheet(first.Sheets.Of(HeroRig.Index)!);
        var second = Reloaded(first);
        second.Saving.OnClientCarried(HeroRig.Index);

        second.Saving.SaveAll("shutdown");

        var third = _rig.Start();
        Assert.Equal(held, Held(await third.Join()));
        Assert.Equal(sheet, Sheet(third.Sheets.Of(HeroRig.Index)!));
    }

    [Fact]
    public async Task A_restart_loads_the_sheet_and_every_item_where_it_was()
    {
        var first = await Played();
        first.Saving.SaveAll("a fact");
        var before = Held(first.Hero);
        string sheetBefore = Sheet(first.Sheets.Of(HeroRig.Index)!);
        long? buyBackBefore = first.Ledger.BuyBackPrice(first.Key, 0);

        var second = _rig.Start();
        var loaded = await second.Join();

        Assert.Equal(before, Held(loaded));
        Assert.Equal(sheetBefore, Sheet(second.Sheets.Of(HeroRig.Index)!));
        Assert.Equal(sheetBefore, Sheet(loaded.Sheet));
        Assert.NotNull(buyBackBefore);
        Assert.Equal(buyBackBefore, second.Ledger.BuyBackPrice(second.Key, 0));
        // Every place held something, so the comparison covered each of them.
        Assert.Contains(before, l => l.StartsWith("backpack", StringComparison.Ordinal) && l.Contains("black_box", StringComparison.Ordinal));
        Assert.Contains(before, l => l.StartsWith("equipped primary", StringComparison.Ordinal));
        Assert.Contains(before, l => l.StartsWith("belt", StringComparison.Ordinal));
        Assert.Contains(before, l => l.StartsWith("stash", StringComparison.Ordinal));
        Assert.Contains(before, l => l.StartsWith("buy-back", StringComparison.Ordinal));
        Assert.Contains("australium 500", before);
    }

    /// <summary>
    /// A save written before the grids (E16-E22) keyed one item a slot: 0, 1, 2. Its keys are
    /// stored as they were, and the load re-packs them by the rules (E20), so the hero's big items
    /// no longer share cells, and every one of them is still his.
    /// </summary>
    [Fact]
    public async Task A_save_of_one_item_a_slot_from_before_the_grids_loads_re_packed()
    {
        var rules = _rig.Hero.Rules;
        ItemInstance Item(string baseId, ulong seed) => rules.ItemRules.Roller.Roll(
            new ItemRollContext("soldier", 5, 1, 5, 0, rules.Content.ItemSettings.ForcedBasePrefix + baseId, "a fact"), seed);
        string[] bases = ["rocket_launcher", "shotgun", "shovel"];
        var first = _rig.Start();
        string key = first.Key;
        var sheet = first.Sheets.Of(HeroRig.Index)!;
        var old = new SavedHero(key, sheet)
        {
            Backpack = bases.Select((b, i) => (i, Item(b, (ulong)i + 1))).ToImmutableSortedDictionary(p => p.i, p => p.Item2),
            Stash = bases.Select((b, i) => (i, Item(b, (ulong)i + 10))).ToImmutableSortedDictionary(p => p.i, p => p.Item2),
        };
        Assert.Equal(SaveWrite.Written, first.Files.Write(old));
        // The stimulus: under sizes, the one-a-slot keys overlap.
        var grid = InventoryGrid.Of(10, 120, [], _ => ItemSize.One);
        bool Overlap(IEnumerable<(int Key, string Base)> items) =>
            items.SelectMany(i => grid.Footprint(i.Key, rules.Inventory.SizeOf(i.Base))).GroupBy(c => c).Any(g => g.Count() > 1);
        Assert.True(Overlap(bases.Select((b, i) => (i, b))));

        var loaded = await _rig.Start().Join();

        Assert.Equal(bases.Order(), loaded.Inventory.Backpack.Values.Select(h => h.Item.BaseId).Order());
        Assert.Equal(bases.Order(), loaded.Stash.Slots.Values.Select(h => h.Item.BaseId).Order());
        Assert.False(Overlap(loaded.Inventory.Backpack.Select(p => (p.Key, p.Value.Item.BaseId))));
        Assert.False(Overlap(loaded.Stash.Slots.Select(p => (p.Key, p.Value.Item.BaseId))));
        Assert.NotEqual([0, 1, 2], loaded.Inventory.Backpack.Keys);
    }

    [Fact]
    public async Task With_no_save_the_hero_is_new_with_the_starting_kit()
    {
        var s = _rig.Start();
        var h = await s.Join();

        Assert.Equal(1, s.Sheets.Of(HeroRig.Index)!.Level);
        Assert.Equal(["rocket_launcher", "shotgun", "shovel"], h.Inventory.Backpack.Values.Select(v => v.Item.BaseId));
        Assert.Empty(_rig.SaveFiles());
    }

    [Fact]
    public async Task Loaded_items_take_fresh_ids_that_do_not_meet_the_new_sessions_own()
    {
        var first = await Played();
        first.Saving.SaveAll("a fact");

        var second = _rig.Start();
        var loaded = await second.Join();
        var give = await second.Ledger.Give(second.Key, "shovel", 0, 1);

        var ids = give.Hero!.Items.Select(i => i.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(loaded.Items.Count() + 1, ids.Count);
    }

    [Fact]
    public async Task A_corpse_left_at_the_restart_waits_in_the_lost_and_found()
    {
        var first = await Played();
        Assert.True(await first.Ledger.RecordDeath(first.Key, default));
        int onCorpse = first.Ledger.Corpse(first.Key)!.Items.Count;
        first.Saving.SaveAll("a fact");

        var second = _rig.Start();
        await second.Join();

        Assert.True(onCorpse > 0);
        Assert.Equal(onCorpse, second.Ledger.LostAndFound(second.Key)!.Items.Count);
        Assert.NotNull(second.Ledger.ReclaimFee(second.Key));
        Assert.True((await second.Ledger.Reclaim(second.Key)).Ok);
        Assert.Null(second.Ledger.LostAndFound(second.Key));
    }

    [Fact]
    public async Task A_change_is_saved_once_it_is_a_debounce_old()
    {
        var s = _rig.Start();
        await s.Join();
        s.Saving.SaveAll(null);
        string path = s.Files.PathOf(s.Key);
        string before = File.ReadAllText(path);

        Assert.True((await s.Ledger.CollectAustralium(s.Key, 77)).Ok);
        Assert.True(s.Saving.Due);
        s.Saving.OnThink(UnhostedSaving.Debounce / 2);
        string halfway = File.ReadAllText(path);
        s.Saving.OnThink(UnhostedSaving.Debounce / 2 + 0.01f);

        Assert.Equal(before, halfway);
        Assert.False(s.Saving.Due);
        Assert.Equal(77, s.Files.Read(path, s.Key).Australium);
    }

    [Fact]
    public async Task A_sheet_change_is_saved_too()
    {
        var s = _rig.Start();
        await s.Join();
        s.Saving.OnThink(UnhostedSaving.Debounce + 0.01f);
        int writes = s.Saving.Writes;

        Assert.True(s.Sheets.Apply(HeroRig.Index, sheet => _rig.Hero.AtLevel(sheet, 3)).Ok);
        s.Saving.OnThink(0.01f);
        s.Saving.OnThink(UnhostedSaving.Debounce);

        Assert.Equal(writes + 1, s.Saving.Writes);
        Assert.Equal(3, s.Files.Read(s.Files.PathOf(s.Key), s.Key).Sheet.Level);
    }

    [Fact]
    public async Task A_disconnect_saves_the_leaver_at_once()
    {
        var s = _rig.Start();
        await s.Join();
        Assert.True((await s.Ledger.CollectAustralium(s.Key, 12)).Ok);

        s.Saving.OnClientDisconnected(HeroRig.Index);

        Assert.Equal(12, s.Files.Read(s.Files.PathOf(s.Key), s.Key).Australium);
    }

    [Fact]
    public async Task A_levels_end_saves_everyone()
    {
        var s = _rig.Start();
        await s.Join();
        Assert.True((await s.Ledger.CollectAustralium(s.Key, 13)).Ok);

        s.Saving.OnLevelShutdown();

        Assert.Equal(13, s.Files.Read(s.Files.PathOf(s.Key), s.Key).Australium);
    }

    /// <summary>
    /// A change made in the frame the level ends (a give and a changelevel on one line, live) is
    /// written by the level's end, though the engine has let the clients go by then: the first live
    /// run lost it, the key asked of the gone client being none.
    /// </summary>
    [Fact]
    public async Task A_change_in_the_levels_last_frame_is_saved_at_its_end_after_the_clients_are_gone()
    {
        var s = _rig.Start();
        await s.Join();
        s.Saving.SaveAll(null);
        Assert.True((await s.Ledger.CollectAustralium(s.Key, 21)).Ok);
        Assert.True(s.Sheets.Apply(HeroRig.Index, sheet => _rig.Hero.AtLevel(sheet, 4)).Ok);
        s.Saving.OnThink(0.01f);

        s.Clients.Gone = true;
        s.Saving.OnLevelShutdown();

        var saved = s.Files.Read(s.Files.PathOf(s.Key), s.Key);
        Assert.Equal(21, saved.Australium);
        Assert.Equal(4, saved.Sheet.Level);
    }

    [Fact]
    public async Task The_shutdown_saves_after_the_clients_are_gone()
    {
        var s = _rig.Start();
        await s.Join();
        Assert.True((await s.Ledger.CollectAustralium(s.Key, 22)).Ok);

        s.Clients.Gone = true;
        s.Saving.OnShutdown();

        Assert.Equal(22, s.Files.Read(s.Files.PathOf(s.Key), s.Key).Australium);
    }

    [Fact]
    public async Task A_write_replaces_the_save_whole_and_keeps_the_one_before_as_the_backup()
    {
        var s = _rig.Start();
        await s.Join();
        s.Saving.SaveAll(null);
        byte[] first = File.ReadAllBytes(s.Files.PathOf(s.Key));
        Assert.True((await s.Ledger.CollectAustralium(s.Key, 5)).Ok);
        s.Saving.SaveAll(null);

        Assert.Equal(first, File.ReadAllBytes(s.Files.BackupOf(s.Key)));
        Assert.Equal(5, s.Files.Read(s.Files.PathOf(s.Key), s.Key).Australium);
        Assert.DoesNotContain(_rig.SaveFiles(), f => f.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_unchanged_hero_is_not_written_again()
    {
        var s = _rig.Start();
        await s.Join();
        s.Saving.SaveAll(null);
        int writes = s.Saving.Writes;

        s.Saving.SaveAll("level end");

        Assert.Equal(1, writes);
        Assert.Equal(writes, s.Saving.Writes);
        Assert.False(File.Exists(s.Files.BackupOf(s.Key)));
    }

    [Fact]
    public async Task A_torn_save_is_kept_aside_the_hero_is_new_and_the_player_is_told()
    {
        var first = await Played();
        first.Saving.SaveAll("a fact");
        string path = first.Files.PathOf(first.Key);
        byte[] torn = File.ReadAllBytes(path)[..100];
        File.WriteAllBytes(path, torn);

        var second = _rig.Start();
        var h = await second.Join();
        second.Saving.SaveAll(null);
        second.Saving.OnThink(UnhostedSaving.NoticeDelay + 0.1f);

        Assert.Equal(1, h.Sheet.Level);
        string aside = Assert.Single(_rig.SaveFiles(), f => f.Contains(".unreadable-", StringComparison.Ordinal));
        Assert.Equal(torn, File.ReadAllBytes(Path.Combine(_rig.SaveDir, aside)));
        Assert.Contains(_rig.Hero.Log.Lines, l => l.Warning && l.Text.Contains("cannot be read", StringComparison.Ordinal));
        Assert.Equal([(HeroSaveFiles.UnreadableToken, aside[(second.Key.Length + 1)..^".json".Length])], Notices());
        Assert.StartsWith("unreadable-", Notices()[0].Arg, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_torn_save_with_a_good_backup_loads_the_backup()
    {
        var s = _rig.Start();
        await s.Join();
        Assert.True((await s.Ledger.CollectAustralium(s.Key, 40)).Ok);
        s.Saving.SaveAll(null);
        Assert.True((await s.Ledger.CollectAustralium(s.Key, 2)).Ok);
        s.Saving.SaveAll(null);
        File.WriteAllText(s.Files.PathOf(s.Key), "{ not json");

        var second = _rig.Start();
        var h = await second.Join();
        second.Saving.OnClientActive(HeroRig.Index);
        second.Saving.OnThink(UnhostedSaving.NoticeDelay + 0.1f);

        Assert.Equal(40, h.Inventory.Australium);
        Assert.Equal(HeroSaveFiles.BackupToken, Assert.Single(Notices()).Text);
    }

    [Fact]
    public async Task The_fresh_flag_retires_the_save_and_starts_a_new_hero()
    {
        var first = await Played();
        first.Saving.SaveAll("a fact");

        var second = _rig.Start(HeroSaveFiles.FreshFlag);
        var h = await second.Join();

        Assert.Equal(1, second.Sheets.Of(HeroRig.Index)!.Level);
        Assert.Equal(0, h.Inventory.Australium);
        Assert.False(File.Exists(second.Files.PathOf(second.Key)));
        Assert.Single(_rig.SaveFiles(), f => f.Contains(".retired-", StringComparison.Ordinal) && !f.Contains("backup", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_fresh_command_retires_the_save_and_writes_no_more_of_the_hero()
    {
        var s = await Played();
        s.Saving.SaveAll("a fact");

        Assert.True(s.Files.Retire(s.Key));
        Assert.True((await s.Ledger.CollectAustralium(s.Key, 1)).Ok);
        s.Saving.SaveAll("level end");

        Assert.False(File.Exists(s.Files.PathOf(s.Key)));
        var next = await _rig.Start().Join();
        Assert.Equal(1, next.Sheet.Level);
    }

    [Fact]
    public async Task A_tools_game_keeps_no_save_unless_it_asks()
    {
        var tool = await Played();
        tool.Saving.SaveAll("a fact");
        Assert.True(Directory.Exists(_rig.SaveDir));
        Directory.Delete(_rig.SaveDir, recursive: true);

        var toolGame = _rig.Start(HeroSaveFiles.ToolGameFlag);
        await toolGame.Join();
        Assert.True((await toolGame.Ledger.CollectAustralium(toolGame.Key, 3)).Ok);
        toolGame.Saving.SaveAll("level end");
        Assert.Empty(_rig.SaveFiles());

        var asked = _rig.Start(HeroSaveFiles.ToolGameFlag, HeroSaveFiles.SaveFlag);
        await asked.Join();
        asked.Saving.SaveAll("level end");
        Assert.True(File.Exists(asked.Files.PathOf(asked.Key)));
    }

    [Fact]
    public async Task Hosted_nothing_is_saved()
    {
        var hosted = new HeroRig(TF2.Descent.Server.HostingMode.Hosted);
        var files = new HeroSaveFiles(new SaveRig.Mod(_rig.GameDir), new SaveRig.CommandLine(), new HeroSaveCodec(hosted.Rules), hosted.Log);
        var sheets = new TF2.Descent.Server.Hero.HeroSheets(hosted.Rules, hosted.Host, hosted.Players, hosted.Log, files);
        var ledger = new InMemoryItemLedger(hosted.Rules, new HeroRig.ListHooks<IItemLedgerHook>([]), new StartingKit(hosted.Rules), files);
        var saving = new UnhostedSaving(hosted.Host, files, sheets, ledger, hosted.Players, hosted.Engine, null!, new TF2.Descent.Server.ClientMessages(hosted.Engine), hosted.Log);
        await ledger.Load(HeroKeys.Unhosted(hosted.Players, HeroRig.Index)!);

        saving.OnPostInit();
        saving.OnItemsChanged(new ItemsChanged("x", "load", [], [], [], [], 0, 0));
        saving.OnThink(UnhostedSaving.Debounce * 2);
        saving.OnLevelShutdown();

        Assert.False(saving.Due);
        Assert.Empty(_rig.SaveFiles());
    }

    [Fact]
    public async Task A_listen_servers_player_without_steam_is_saved_by_his_slot()
    {
        _rig.Hero.Players.Steam.Remove(HeroRig.Index);
        var s = _rig.Start();
        await s.Join();
        s.Saving.SaveAll(null);

        Assert.Equal("slot" + HeroRig.Index.ToString(CultureInfo.InvariantCulture), s.Key);
        Assert.Equal([$"slot{HeroRig.Index}.json"], _rig.SaveFiles());
    }

    [Fact]
    public void The_save_dir_is_the_checkouts_mod_dir_behind_a_runs_links()
    {
        using var other = new SaveRig();
        string run = Path.Combine(_rig.Root, "tools", ".run", "1", "mod");
        string otherRun = Path.Combine(other.Root, "tools", ".run", "1", "mod");
        foreach (var (dir, game) in new[] { (run, _rig.GameDir), (otherRun, other.GameDir) })
        {
            Directory.CreateDirectory(dir);
            File.CreateSymbolicLink(Path.Combine(dir, "gameinfo.txt"), Path.Combine(game, "gameinfo.txt"));
        }

        string ours = new HeroSaveFiles(new SaveRig.Mod(run), new SaveRig.CommandLine(), new HeroSaveCodec(_rig.Hero.Rules), _rig.Hero.Log).Directory;
        string theirs = new HeroSaveFiles(new SaveRig.Mod(otherRun), new SaveRig.CommandLine(), new HeroSaveCodec(_rig.Hero.Rules), _rig.Hero.Log).Directory;

        Assert.Equal(_rig.SaveDir, ours);
        Assert.Equal(other.SaveDir, theirs);
        Assert.NotEqual(ours, theirs);
        Assert.Equal(_rig.GameDir, HeroSaveFiles.ModDirOf(_rig.GameDir));
    }

    /// <summary>
    /// An -instance game (a private dir of links to the tree's mod dir) saves into the tree's mod
    /// dir, and never follows the mod dir's own gameinfo.txt link on into the checkout's source,
    /// game/mod_tf2_descent (the first live run saved there).
    /// </summary>
    [Fact]
    public async Task An_instances_save_goes_to_the_trees_mod_dir_and_never_into_the_source()
    {
        string instance = Path.Combine(_rig.Root, "ssi", "4242", "tf2_descent");
        Directory.CreateDirectory(instance);
        File.CreateSymbolicLink(Path.Combine(instance, "gameinfo.txt"), Path.Combine(_rig.GameDir, "gameinfo.txt"));
        var session = new SaveRig.Session(_rig, instance, []);
        await session.Join();

        session.Saving.SaveAll("a fact");

        Assert.Equal(_rig.SaveDir, session.Files.Directory);
        Assert.True(File.Exists(Path.Combine(_rig.SaveDir, session.Key + ".json")));
        Assert.Equal(["gameinfo.txt"], Directory.GetFileSystemEntries(_rig.SourceDir).Select(Path.GetFileName));
        Assert.False(Directory.Exists(Path.Combine(instance, HeroSaveFiles.DirectoryName)));
    }

    /// <summary>
    /// The save files as the mod's registration makes them: the one instance under its own type
    /// and as <see cref="IHeroSaves"/> (the first live boot refused <c>HeroSaveFiles is registered
    /// twice</c>: its <c>As</c> named the type itself, which is registered already).
    /// </summary>
    [Fact]
    public void The_registered_save_files_are_the_saves_the_sheets_and_the_ledger_read()
    {
        var services = new ServiceContainer();
        services.AddInstance<IModInfo>(new SaveRig.Mod(_rig.GameDir));
        services.AddInstance<ILocalCommandLine>(new SaveRig.CommandLine());
        services.AddInstance<ILog>(_rig.Hero.Log);
        services.AddInstance(_rig.Hero.Rules);
        SideServices.Register(services, Side.Server, [typeof(HeroSaveFiles), typeof(HeroSaveCodec)]);

        Assert.Same(services.Resolve(typeof(HeroSaveFiles)), services.Resolve(typeof(IHeroSaves)));
    }

    /// <summary>The notices sent to the player, as the client reads them.</summary>
    private List<(string Text, string Arg)> Notices() =>
        _rig.Hero.Engine.Calls.Where(c => c.Member == "UserMessages.Send" && (string?)c.Arg(0) == "TF2.Descent:notice")
            .Select(c =>
            {
                var reader = new UserMessageReader((byte[])c.Arg(4)!);
                var notice = Notice.Read(ref reader);
                return (notice.Text, notice.Arg);
            })
            .ToList();
}
