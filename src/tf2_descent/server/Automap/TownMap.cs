using System.Globalization;

using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Descent.Rules.Town;
using TF2.Descent.Server.Hero;
using TF2.Descent.Server.Portal;
using TF2.Descent.Server.Town;
using TF2.Descent.Shared;

using AutomapRoomWire = TF2.Descent.Shared.AutomapRoom;

namespace TF2.Descent.Server.Automap;

/// <summary>
/// THE TOWN'S MAP (the user, 2026-12-06: "can town also have a map showing the vendors and way
/// down?"). The town is generated, so its plan is known (<see cref="TownLayout"/>, the rules' plan
/// the map generator builds it from): its whole map goes to each hero as he spawns there, on the
/// depth automap's own wire (<see cref="AutomapSync"/>, then one <see cref="AutomapRoomWire"/> a
/// place), so the corner minimap, the Tab overlay and the map window draw it with the same parts.
/// <list type="bullet">
/// <item>the valley's ground (with the portal pads' mark), and the street, unnamed;</item>
/// <item>each building, named for the stall at its door (the stall's own name token), holding the
/// mark of each stall that stands at it, of its kind (<see cref="KindOf"/>) where it stands;</item>
/// <item>the mine head, its stairs mark at the shaft: the way down.</item>
/// </list>
/// The stalls' marks are where the town stood them this level (<see cref="TownService.Placed"/>);
/// the hero's place and facing are his client's own, as on a depth level.
/// </summary>
[HotReload(HotReload.Rebuilt, "the town's map sent again on a resync")]
[SideService(Side.Server)]
public sealed class TownMap(TownService town, ITownWorld world, Heroes heroes, IUserMessageSender sender, ILog log)
    : IPlayerSpawnHook, IGameLifecycle, IOrderedHook, TF2.Descent.Server.Reload.IClientResync
{
    /// <summary>In TF2 Descent's automap block, after the depth automap (1210).</summary>
    public const int Order = ModStages.First + 1211;

    /// <summary>After the town stands its stalls (<see cref="TownService.Order"/>).</summary>
    public const int ReadyOrder = TownService.Order + 3;

    /// <summary>The mine's name token on the map.</summary>
    public const string MineToken = "#Descent_Map_Mine";

    /// <summary>The rooms' ids: the valley, the street, the six buildings from <see cref="FirstBuilding"/>, the mine head.</summary>
    public const int Valley = 0, Street = 1, FirstBuilding = 2;

    public int HookOrder => Order;

    public int LifecycleOrder => ReadyOrder;

    /// <summary>Town maps sent since the server started (the facts and the dev print).</summary>
    public long Sent { get; private set; }

    public void OnSpawning(EntityHandle player, float now) { }

    /// <summary>A hero who spawns in town is sent the town's map.</summary>
    /// <summary>A hot reload (plan_descent_logic L35): what his spawn sends, sent again.</summary>
    public void Resync(int playerIndex)
    {
        if (heroes.Of(playerIndex) is { } hero && hero.Player != EntityHandle.None)
            OnSpawned(hero.Player, 0f);
    }

    public void OnSpawned(EntityHandle player, float now)
    {
        if (heroes.All.FirstOrDefault(h => h.Player == player) is { PlayerIndex: > 0 } hero)
            Send(hero.PlayerIndex);
    }

    /// <summary>The town stood its stalls: a hero who spawned before it is sent the map with them.</summary>
    public void OnLevelReady(string mapName)
    {
        foreach (var hero in heroes.All)
            if (hero.PlayerIndex > 0 && hero.Player != EntityHandle.None)
                Send(hero.PlayerIndex);
    }

    /// <summary>The town's map to the hero in <paramref name="playerIndex"/>, behind a sync that has his client forget the map it held; false off the town.</summary>
    public bool Send(int playerIndex)
    {
        if (!town.InTown)
            return false;
        var rooms = Rooms([.. town.Placed.Select(p => (p.Stall, p.At))], world.Marker(TownPadLayout.MarkerName));
        sender.Send(new AutomapSync { Rooms = (byte)rooms.Count }, playerIndex);
        foreach (var room in rooms)
            sender.Send(room, playerIndex);
        Sent++;
        log.Msg(string.Create(CultureInfo.InvariantCulture,
            $"[TF2Descent/Automap] player {playerIndex}: the town's map, {rooms.Count} places, {rooms.Sum(r => r.MarkKind.Length)} marks\n"));
        return true;
    }

    /// <summary>The mark a stall gets: what it does (its window and the face it wears).</summary>
    public static AutomapMarkKind KindOf(TownStall stall) => (stall.Screen, stall.Stance) switch
    {
        (TownScreen.Stash, _) => AutomapMarkKind.Stash,
        (TownScreen.Craft, _) => AutomapMarkKind.Bench,
        (TownScreen.Crate, _) => AutomapMarkKind.Gambler,
        (_, TownStance.Identify) => AutomapMarkKind.Identify,
        (_, TownStance.Healing) => AutomapMarkKind.Healer,
        (_, TownStance.Repair) => AutomapMarkKind.Repair,
        (_, TownStance.Armour) => AutomapMarkKind.Armourer,
        _ => AutomapMarkKind.Shop,
    };

    /// <summary>
    /// The town's places on the wire, by id: the valley (the portal pads' mark at
    /// <paramref name="portal"/>, when the town has them), the street, each building of
    /// <see cref="TownLayout.Shops"/> named for the stall whose marker is its own
    /// (<c>shop_&lt;name&gt;</c>) with every placed stall's mark nearest it, and the shaft with
    /// the way down. <paramref name="placed"/> is each stall's index in
    /// <see cref="TownStalls.All"/> and where it stands.
    /// </summary>
    public static IReadOnlyList<AutomapRoomWire> Rooms(IReadOnlyList<(int Stall, Vector At)> placed, Vector? portal)
    {
        var stalls = TownStalls.All;
        var shops = TownLayout.Shops;

        // Each stall to the building it stands at: the one whose middle is nearest.
        var marks = new List<(AutomapMarkKind Kind, float X, float Y)>[shops.Count];
        for (int i = 0; i < shops.Count; i++)
            marks[i] = [];
        foreach (var (stall, at) in placed)
        {
            if (stall < 0 || stall >= stalls.Count)
                continue;
            int nearest = 0;
            float best = float.MaxValue;
            for (int i = 0; i < shops.Count; i++)
            {
                var f = shops[i].Footprint;
                float dx = at.X - (f.MinX + f.MaxX) / 2, dy = at.Y - (f.MinY + f.MaxY) / 2, d = dx * dx + dy * dy;
                if (d < best)
                {
                    best = d;
                    nearest = i;
                }
            }
            if (marks[nearest].Count < AutomapRoomWire.MaxMarks)
                marks[nearest].Add((KindOf(stalls[stall]), at.X, at.Y));
        }

        var rooms = new List<AutomapRoomWire>
        {
            Room(Valley, TownLayout.Valley, "", portal is { } p ? [(AutomapMarkKind.Portal, p.X, p.Y)] : []),
            Room(Street, TownLayout.Street, "", []),
        };
        for (int i = 0; i < shops.Count; i++)
        {
            string marker = TownStalls.MarkerPrefix + shops[i].Name;
            string name = stalls.FirstOrDefault(s => s.Marker == marker)?.NameToken ?? "";
            rooms.Add(Room(FirstBuilding + i, shops[i].Footprint, name, marks[i]));
        }
        rooms.Add(Room(FirstBuilding + shops.Count, TownLayout.MineHead, MineToken, [(AutomapMarkKind.Stairs, TownLayout.ShaftX, 0f)]));
        return rooms;
    }

    private static AutomapRoomWire Room(int id, TownRect at, string label, IReadOnlyList<(AutomapMarkKind Kind, float X, float Y)> marks) => new()
    {
        Room = (byte)id,
        Storey = 0,
        MinX = AutomapRoomWire.Short(at.MinX),
        MinY = AutomapRoomWire.Short(at.MinY),
        MaxX = AutomapRoomWire.Short(at.MaxX),
        MaxY = AutomapRoomWire.Short(at.MaxY),
        Label = label.Length > AutomapRoomWire.MaxLabel ? label[..AutomapRoomWire.MaxLabel] : label,
        DoorX = [],
        DoorY = [],
        DoorWidth = [],
        DoorAlongY = [],
        MarkKind = [.. marks.Select(m => (byte)m.Kind)],
        MarkX = [.. marks.Select(m => AutomapRoomWire.Short(m.X))],
        MarkY = [.. marks.Select(m => AutomapRoomWire.Short(m.Y))],
    };
}
