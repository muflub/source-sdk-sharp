using System.Reflection;
using SourceSharp.Ai.Hl2mp;
using SourceSharp.Tests;
using Xunit;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.Server.Senses;

namespace SourceSharp.Ai.Tests.Boundary;

/// <summary>
/// Who in the HL2MP binding may read another actor (plan_hl2mp_ai §4.4): an IL
/// census over SourceSharp.Ai.Hl2mp of every call that reads where a player
/// or entity is, what it holds, or its health, clip or reserve. Only
/// <see cref="VisionPass"/> and <see cref="SnapshotBuilder"/> read other
/// actors; the other callers are named with what they read (the bot itself,
/// a door, a debug command's target), so a new reader is red until it is
/// argued for here. And <see cref="SnapshotBuilder"/> never calls a read of
/// health, armour, clip or reserve: a bot's view of another player cannot
/// carry them.
/// </summary>
public sealed class PerceptionCensusTests
{
    /// <summary>The binding: the generic server half (plan_bots_teams_tf2 C.2) and HL2MP's over it.</summary>
    private static readonly Assembly[] Binding = [typeof(VisionPass).Assembly, typeof(Hl2mpBotGame).Assembly];

    /// <summary>The reads of an actor's state the census watches, by declaring type and member.</summary>
    private static readonly string[] Reads =
    [
        "IEngineEntities::GetOrigin", "IEngineEntities::GetEyePosition", "IEngineEntities::GetVelocity", "IEngineEntities::GetEyeAngles",
        "IEngineEntities::GetWorldSpaceCenter", "IEngineEntities::GetHealth", "IEngineEntities::GetArmor", "IEngineEntities::GetAngles",
        "IEnginePlayers::GetActiveWeapon", "IEnginePlayers::GetActiveWeaponEntity", "IEnginePlayers::GetWeaponEntity", "IEnginePlayers::GetShootOrigin",
        "IPlayerStances::Ducked", "IPlayerStances::OnGround", "IPlayerStances::InWater",
        "Arsenal::Holdings", "Arsenal::CarriedClipOf", "Arsenal::PoolOf", "Arsenal::Pools", "Arsenal::MaxCarryOf",
    ];

    /// <summary>The binding's readers, each with what it reads.</summary>
    private static readonly string[] Readers =
    [
        // The two perception types (§4.4), and the things' sight beside the vision pass (plan_bots_teams_tf2 C.3):
        // the bot's own view, the things' places only as the game drew them.
        typeof(VisionPass).FullName!, typeof(SnapshotBuilder).FullName!, typeof(ThingSight).FullName!,
        // The bot itself: its own origin, eye, view and holdings (§2.4), its own HUD (§4.3).
        typeof(EngineBotSelf).FullName!, typeof(ArsenalBotInventory).FullName!, typeof(EngineBotHud).FullName!,
        // The bot's own body, for its HUD: on the ground, ducked (plan_bots_teams_tf2 P6).
        typeof(BotBodyFlags).FullName!,
        // Doors and props the nav blocks, never a player (§6.3).
        "SourceSharp.Ai.Server.Nav.EngineObstacleEyes",
        // The solid entities' cells (ruling 2026-11-02), never a player, a weapon or an item: the
        // field reads the truth and gives a bot only what was in its PVS (NavObstacleField).
        "SourceSharp.Ai.Server.Nav.EngineObstacleWorld",
        // ai_bot_goto: the debug command's target, an item by class or a point.
        "SourceSharp.Ai.Server.AiBotGotoCommand",
        // The inspector's perception part (§7.1): the bot's own view, for the web UI only.
        typeof(AiBotRoutes).FullName!,
        // The recording's hit: the weapon in the attacker's hands, written to the file, never to a brain (§3.4.4).
        typeof(ShotTap).FullName!,
        // The bot's own hit as its client showed it (lane r3hit): the place its number or blood is drawn over a body, only
        // when a brush-only line from that body's middle to the bot's eye is clear and the place is in its field of view
        // (stock's tf_hud_account.cpp:622-625, :1122); a building's middle, for the same line.
        typeof(HitSense).FullName!,
        // The 3D view's route (§7.1): the bot's own view too, for the web UI only; held below.
        typeof(AiWorldRoutes).FullName!,
        // The experience feed (plan_bots_teams_tf2 Part G, G.3; Q-G1 as ruled 2026-11-10: the store learns from every
        // player's state, as watching a demo): where each player stands and looks, handed to the feed's worker as samples
        // with no identity. A brain gets none of it live: what reaches one is the store's snapshot of counts by place,
        // replaced at a round's start (ExperienceServiceTests.WhatTheFeedReadsGoesOnlyToItsWorker holds the hand-off).
        typeof(SourceSharp.Ai.Server.Experience.ExperienceService).FullName!,
    ];

    /// <summary>
    /// Chat's one read of an actor (§3.6, user request 2026-11-03), through the vision pass's own
    /// reads rather than the entity calls above: <see cref="SourceSharp.Ai.Hl2mp.Chat.ChatAskerEyes"/>, whether a bot
    /// sees the one who asked it and where they stand. No other chat type reads a sense, and a
    /// marker's place comes from the map's item list, not from here.
    /// </summary>
    [Fact]
    public void ChatsOneReaderOfASenseIsTheAskersEyes()
    {
        string[] callers = [.. IlCallCensus.Callers(m => m.DeclaringType == typeof(VisionPass) || m.DeclaringType == typeof(SightTracker), Binding)
                                           .Where(c => c.StartsWith("SourceSharp.Ai.Hl2mp.Chat.", StringComparison.Ordinal))];
        Assert.Equal(["SourceSharp.Ai.Hl2mp.Chat.ChatAskerEyes"], callers);
    }

    private static bool IsRead(MethodBase m) => Reads.Contains($"{m.DeclaringType?.Name}::{m.Name}");

    private static bool IsEntityDirectory(MethodBase m) => m.DeclaringType?.Name == "IEntityDirectory";

    [Fact]
    public void OnlyTheNamedTypesReadAnActorsState()
    {
        string[] callers = IlCallCensus.Callers(IsRead, Binding);
        Assert.True(Readers.Order(StringComparer.Ordinal).SequenceEqual(callers), "the readers: " + string.Join(", ", callers));
    }

    /// <summary>
    /// A route is outside the bots' view (§7.1): the 3D view's truth reaches
    /// nothing but the route provider, and its heard log, which only the tap
    /// fills, nothing but the route.
    /// </summary>
    [Fact]
    public void NoBrainReadsTheWorldRouteOrTheHeardLog()
    {
        string route = typeof(AiWorldRoutes).FullName!;
        string[] routeCallers = [.. IlCallCensus.Callers(m => m.DeclaringType == typeof(AiWorldRoutes), Binding).Where(c => c != route)];
        Assert.Equal(["SourceSharp.Ai.Server.Nav.AiDebugRoutes"], routeCallers);
        string[] logCallers = [.. IlCallCensus.Callers(m => m.DeclaringType == typeof(HeardLog), Binding).Where(c => c != typeof(HeardLog).FullName)];
        Assert.Equal(new[] { route, typeof(SoundTap).FullName! }.Order(StringComparer.Ordinal), logCallers);
    }

    /// <summary>
    /// The obstacle field reads the world's truth so a bot need not (ruling 2026-11-02): only
    /// it asks the world's seam, and what a bot routes by reaches it through
    /// <see cref="SourceSharp.Ai.Server.Nav.IObstacleSight"/>, the PVS a client would be sent an entity by.
    /// </summary>
    [Fact]
    public void OnlyTheObstacleFieldAsksTheObstacleWorld()
    {
        string[] callers = IlCallCensus.Callers(m => m.DeclaringType == typeof(SourceSharp.Ai.Server.Nav.IObstacleWorld), Binding);
        Assert.Equal(["SourceSharp.Ai.Server.Nav.NavObstacleField"], callers);
        Assert.Equal(["SourceSharp.Ai.Server.Nav.NavObstacleField"], IlCallCensus.Callers(m => m.DeclaringType == typeof(SourceSharp.Ai.Server.Nav.IObstacleSight), Binding));
    }

    /// <summary>A player, a weapon or an item stops nobody by our collision rules, and is not a thing the field may read.</summary>
    [Fact]
    public void TheObstacleWorldsRostersNameNoPlayerWeaponOrItem()
    {
        var world = new SourceSharp.Ai.Server.Nav.EngineObstacleWorld(null!);
        string[] classes = [.. Enumerable.Range(0, world.RosterCount).Select(SourceSharp.Ai.Server.Nav.EngineObstacleWorld.RosterClass)];
        Assert.Equal(world.RosterCount, classes.Distinct().Count());
        Assert.Contains("prop_physics", classes);
        Assert.Contains("func_brush", classes);
        Assert.DoesNotContain(classes, c => c == "player" || c.StartsWith("weapon_", StringComparison.Ordinal) || c.StartsWith("item_", StringComparison.Ordinal));
    }

    [Fact]
    public void NothingInTheBindingCallsTheEntityDirectory()
        => Assert.Empty(IlCallCensus.Callers(IsEntityDirectory, Binding));

    [Fact]
    public void TheSnapshotBuilderNeverReadsHealthArmourClipOrReserve()
    {
        string[] calls = [.. IlCallCensus.Calls(m => m.DeclaringType?.Assembly is not { } a || !Binding.Contains(a), Binding)
                                         .Where(c => c.Caller == typeof(SnapshotBuilder).FullName).Select(c => c.Callee).Distinct()];
        Assert.True(calls.Contains("GetActiveWeapon"), "the control: the census sees the builder's calls");
        string[] truth = ["GetHealth", "GetArmor", "Holdings", "CarriedClipOf", "PoolOf", "Pools", "MaxCarryOf", "GetWeaponEntity"];
        Assert.Empty(calls.Intersect(truth));
    }
}
