using SourceSharp.Abi;
using SourceSharp.Ai.Server.Nav;
using SourceSharp.Ai.TF2.Jump;
using SourceSharp.Ai.TF2.Nav;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Server.Player;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// A Soldier's route budgets its links with its own tree's jump floor (round 2's S13 for the archetype; the round 1 review's
/// C6): a roamer's tree begins a jump down to 70, so its route plans with 70, not the stock 90.
/// </summary>
public sealed class TFSoldierRouteFloorTests
{
    private static readonly EntityHandle Bot = new(0x0001_0004u);

    private sealed class Facts : ITFActorFacts
    {
        public bool TryRead(int playerIndex, out TFActorFacts facts)
        {
            facts = new TFActorFacts(TFClass.Soldier, TFTeam.Red, TFClass.Civilian, TFTeam.Unassigned, 0, 0f, 0, false, false, false, false, false, false);
            return true;
        }
    }

    private static readonly NavLinkCosts Costs = new() { RunSpeed = 240f };

    /// <summary>A gap in a floor, crossed by one link whose blast costs 30.</summary>
    private static (NavGraph G, int[,] Ids, JumpLinkSet Set) Gap()
    {
        var (g, ids) = SourceSharp.Ai.Tests.Nav.Grids.Parse("..... .....");
        var recipe = new JumpRecipe(new Vector(144f, 16f, 0f), new Vector(208f, 16f, 0f), 0f, 60f, 180f, 2, false);
        return (g, ids, JumpLinkSet.Of(g, [new JumpLink(ids[4, 0], ids[6, 0], recipe, JumpFamily.Up, 1f, 2f, 1.5f, 30f, null)], Costs));
    }

    private static NavLinkAllowance Allowance(JumpLinkSet set, int health, float? said)
    {
        IEngineEntities entities = SourceSharp.Ai.Tests.Senses.FakeEngine.Of<IEngineEntities>((m, _) => m.Name == nameof(IEngineEntities.GetHealth)
            ? health : throw SourceSharp.Ai.Tests.Senses.FakeEngine.Unasked(m));
        var published = new TFBlastLinks { Set = set };
        if (said is { } floor)
            published.Floors.Set(Bot.EntryIndex, floor);
        return new TFNavProfile(new Facts(), null!, entities, published).LinksFor(Bot);
    }

    /// <summary>Whether a search over the gap crosses it with the allowance the profile gives at <paramref name="health"/> and the floor <paramref name="said"/>.</summary>
    private static bool Crosses(int health, float? said)
    {
        var (g, ids, set) = Gap();
        NavLinkAllowance a = Allowance(set, health, said);
        var state = new NavObstacleState(g.ObstacleCount) { Reach = JumpReach.Blast, Links = a.Links, LinkHealth = a.Health, LinksShut = a.Shut, LinkSpends = a.Spends };
        var field = new FlowField();
        field.Build(g, new CellId(ids[10, 0]), ClearanceClass.Stand, state);
        return float.IsFinite(field.CostAt(ids[0, 0]));
    }

    /// <summary>A bot whose tree said a floor of 70 may spend its health over 70 on a link; one that said none, its health over the stock 90.</summary>
    [Fact]
    public void ARouteSpendsOverTheFloorItsTreeSaid()
    {
        JumpLinkSet set = Gap().Set;
        Assert.Equal(110f - TFDecider.RocketJumpHealthFloor, Allowance(set, 110, null).Health);
        Assert.Equal(110f - TFDecider.RoamerJumpFloor, Allowance(set, 110, TFDecider.RoamerJumpFloor).Health);
    }

    /// <summary>At 110 health a 30 link is over a stock Soldier's budget (20) and within a roamer's (40); with health enough both cross.</summary>
    [Fact]
    public void ARoamersRouteTakesALinkTheStockFloorRefuses()
    {
        Assert.Equal((true, false), (Crosses(110, TFDecider.RoamerJumpFloor), Crosses(110, null)));
        Assert.Equal((true, true), (Crosses(200, TFDecider.RoamerJumpFloor), Crosses(200, null)));
    }

    /// <summary>The advisor the decider writes its floor through.</summary>
    private sealed class FloorSpy : IJumpAdvisor
    {
        public float Said { get; private set; } = -1f;

        public JumpPlan? Advise(in JumpStretchAsk ask) => null;

        public void Floor(ActorId bot, float floor) => Said = floor;
    }

    /// <summary>A seed whose draw is <paramref name="archetype"/>.</summary>
    private static ulong SeedOf(string archetype)
        => (ulong)Enumerable.Range(1, 5000).First(s => TFSoldierClass.Archetypes().Draw((ulong)s)!.Name == archetype);

    private static float FloorSaid(string archetype)
    {
        var spy = new FloorSpy();
        TFKitItem Item(TFLoadoutSlot slot, int defindex, string itemClass, int kind) => new(slot, defindex, itemClass, kind, []);
        var f = new TFField(seed: SeedOf(archetype), jumps: spy, tune: p => p with { GlanceRate = 0f })
        {
            Hud = new TFHud([Item(TFLoadoutSlot.Primary, 18, "tf_weapon_rocketlauncher", TFField.Launcher), Item(TFLoadoutSlot.Melee, 6, "tf_weapon_shovel", TFField.Shovel)], [], []),
        };
        f.Step(TFField.Self(new AiVector(300f, 256f, 0f)), TFField.Ctf());
        return spy.Said;
    }

    /// <summary>A roamer's decider says its floor of 70 for its route; a stock Soldier's says 90.</summary>
    [Fact]
    public void ASoldiersTreeSaysItsOwnFloor()
        => Assert.Equal((TFDecider.RoamerJumpFloor, TFDecider.RocketJumpHealthFloor), (FloorSaid(TFSoldierClass.Roamer), FloorSaid(TFSoldierClass.Stock)));
}
