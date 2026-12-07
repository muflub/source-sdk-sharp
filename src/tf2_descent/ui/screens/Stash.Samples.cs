using System.Collections.Generic;
using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;
using TF2.Descent.Client.Ui.Parts;

namespace TF2.Descent.Client.Ui.Screens;

// The stash from fakes (the ui-screen loop's sample step). Item names are
// ui.Data (game copy, case kept); every #Descent_Stash_* token lives in
// game/mod_tf2_descent/resource/tf2_descent_english.txt.

public static class StashSamples
{
    /// <summary>A view built like the server's 2i projection; names read as game copy.</summary>
    public static DescentItemView Item(string name, DescentRarity rarity = DescentRarity.Stock,
                                       int level = 0, bool identified = true, int dur = 0, int durMax = 0,
                                       bool broken = false)
        => new(name, rarity, level, identified, dur, durMax, identified ? 2 : 0, false, broken, false, false, SampleArt.Of(name));

    public static UiScreen Build(UiSampleServices s, IDescentItemGridSource backpack, IDescentStash stash,
                                 FakeStashActions actions, MemoryWindowStore? store = null,
                                 IDescentItemHover? hover = null)
    {
        if (!s.Has<IUiWindowStore>())
            s.Add<IUiWindowStore>(store ?? new MemoryWindowStore());
        s.Add(backpack);
        s.Add(stash);
        s.Add<IDescentItemActions>(actions);
        // The tooltip's subject: the container builds the shared ItemTooltip
        // part from it (the Inventory's pattern). The resting samples leave
        // it inactive — an inactive tooltip draws nothing, which is the
        // pointer-less state.
        s.Add<IDescentItemHover>(hover ??= new FakeInvHover());
        SampleArt.Seed(s);
        return s.Create<Stash>();
    }

    /// <summary>UI4: a deposit done, on the window's own status line.</summary>
    [UiSample("stored, on the status line")]
    private static UiScreen Stored(UiSampleServices s)
    {
        s.Add<IDescentTownStatus>(new FakeTownStatus("#Descent_Town_Done_stash_in", "Rocket Launcher", false));
        return Build(s, new FakeStashBag(), new FakeStashLocker(), new FakeStashActions());
    }

    [UiSample("two grids populated")]
    private static UiScreen Both(UiSampleServices s)
        => Build(s, new FakeStashBag(), new FakeStashLocker(), new FakeStashActions());

    /// <summary>The pointer on a locker cell: the ItemTooltip hangs at the
    /// stash grid (the fake forces it; a real pointer reports through
    /// <see cref="IDescentItemActions.Hover"/> with the owner-screen keying).
    /// Hovering a stash cell — the screen's own side — anchors the popup
    /// there.</summary>
    [UiSample("cell-hovered")]
    private static UiScreen CellHovered(UiSampleServices s)
        => Build(s, new FakeStashBag(), new FakeStashLocker(), new FakeStashActions(),
                 hover: new FakeInvHover
                 {
                     Hovering = true,
                     Item = Item("The Shortstop", DescentRarity.Unusual, 41, dur: 18, durMax: 22),
                     Family = "shotgun",
                 });

    /// <summary>Big items at the locker's edges: a 2x4 down the right edge, a 2x3 in the bottom-left
    /// corner, a 1x3 down the last column of the bottom rows, a 1x1 in the top-right cell.</summary>
    [UiSample("big-at-edges")]
    private static UiScreen BigAtEdges(UiSampleServices s)
        => Build(s, new FakeStashBag(),
                 new FakeStashLocker
                 {
                     Items =
                     [
                         Item("Rocket Launcher", DescentRarity.Vintage, 8),
                         Item("Plate Carrier", DescentRarity.Strange, 14),
                         Item("Kukri", DescentRarity.Stock, 3),
                         Item("Lucky Coin", DescentRarity.Unusual, 11),
                     ],
                     Sizes = [(2, 4), (2, 3), (1, 3), (1, 1)],
                     Keys = [18, 90, 89, 9],
                 },
                 new FakeStashActions());

    /// <summary>A locker filled to the brim with weapons and armour of every size (D4).</summary>
    [UiSample("full stash")]
    private static UiScreen FullStash(UiSampleServices s)
    {
        var items = new DescentItemView?[24];
        var sizes = new (int W, int H)[24];
        for (int i = 0; i < items.Length; i++)
        {
            items[i] = Item(i % 3 == 0 ? "Rocket Launcher" : i % 3 == 1 ? "Riveted Vest" : "War Helm", (DescentRarity)(i % 4), 5 + i);
            sizes[i] = i % 3 == 0 ? (2, 4) : i % 3 == 1 ? (2, 3) : (2, 2);
        }
        return Build(s, new FakeStashBag(), new FakeStashLocker { Items = items, Sizes = sizes }, new FakeStashActions());
    }

    [UiSample("empty stash")]
    private static UiScreen EmptyStash(UiSampleServices s)
        => Build(s, new FakeStashBag(),
                 new FakeStashLocker { Items = [], Capacity = 120 },
                 new FakeStashActions());
}

/// <summary>The backpack (2d): filled past its rolled grid of 40 cells; what fits nowhere is withdraw-only.</summary>
public sealed class FakeStashBag : FakeItemGrid
{
    public FakeStashBag()
    {
        Capacity = 40;
        Items =
        [
            StashSamples.Item("Force-A-Nature", DescentRarity.Vintage, 1, dur: 47, durMax: 100),
            StashSamples.Item("The Soul Catcher", DescentRarity.Strange, 2),
            StashSamples.Item("Chargin' Tee", DescentRarity.Stock),
            StashSamples.Item("Deadhead", DescentRarity.Vintage, 3, dur: 0, durMax: 120, broken: true),
            StashSamples.Item("Scottish Resistance", DescentRarity.Stock),
            StashSamples.Item("Consifer Concocter", DescentRarity.Vintage, 1),
            StashSamples.Item("Clad Killer", DescentRarity.Strange, 2),
            StashSamples.Item("Winger", DescentRarity.Stock, dur: 88, durMax: 120),
            StashSamples.Item("Blast Cannon", DescentRarity.Unusual, 3),
            StashSamples.Item("Splendid Screen", DescentRarity.Vintage, 1),
            StashSamples.Item("Reserve Shooter", DescentRarity.Stock),
            // Past the rolled grid (2d): these may only leave towards the game.
            StashSamples.Item("Sapper's Spyball", DescentRarity.Vintage, 2),
            StashSamples.Item("Crossing Guard", DescentRarity.Strange, 3),
        ];
        Sizes = [(2, 3), (2, 2), (1, 1), (2, 2), (2, 3), (1, 1), (1, 3), (2, 2), (2, 4), (2, 3), (2, 3), (2, 3), (2, 2)];
    }
}

/// <summary>The account's shared locker (D4): sparse, capacity = the highest Storage Plan rank.</summary>
public sealed class FakeStashLocker : FakeItemGrid, IDescentStash
{
    public FakeStashLocker()
    {
        Capacity = 120;
        Items =
        [
            StashSamples.Item("Golden Frying Pan", DescentRarity.Australium, 5),
            StashSamples.Item("A Fun Times", DescentRarity.Unusual, 3),
            StashSamples.Item("Third Degree", DescentRarity.Vintage, 2),
            StashSamples.Item("The Apoco Fists", DescentRarity.Strange, 1),
            StashSamples.Item("Targardite", DescentRarity.Stock),
            StashSamples.Item("Bolted Blasters", DescentRarity.Vintage, 1, identified: false),
        ];
        Sizes = [(1, 3), (2, 2), (2, 3), (2, 3), (1, 1), (2, 2)];
    }

    public int StoragePlanRankShown { get; init; } = 3;
}

/// <summary>Records the moves the screen asks for; hover/use belong to the inventory's clicks.</summary>
public sealed class FakeStashActions : IDescentItemActions
{
    public List<(int From, int To)> Moves { get; } = [];
    public void Hover(int slotOrCell) { }
    public void Use(int slotOrCell) { }
    public void Move(int fromCell, int toCell) => Moves.Add((fromCell, toCell));
    public void ToBelt(int cell, int beltSlot) { }
    public void OffBelt(int beltSlot, int cell) { }
}
